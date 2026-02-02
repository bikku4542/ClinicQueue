using ClinicQueue.Data;
using ClinicQueue.Shared.Models;
using ClinicQueue.Shared.DTOs;
using ClinicQueue.Hubs;
using Microsoft.AspNetCore.SignalR;
using Dapper;

namespace ClinicQueue.Services
{
    public interface IQueueService
    {
        Task AddToQueueAsync(string appointmentId);
        Task RemoveFromQueueAsync(string appointmentId);
        Task<List<QueueEntry>> GetCurrentQueueAsync();
        Task<List<object>> GetCurrentQueueWithPatientsAsync();
        Task<QueuePositionDto> GetPositionAsync(string appointmentId);
        Task ReorderQueueAsync();
    }

    public class QueueService : IQueueService
    {
        private readonly DatabaseService _db;
        private readonly IMetaWhatsAppService _whatsapp;
        private readonly IPatientService _patientService;
        private readonly IHubContext<DashboardHub> _hubContext;

        public QueueService(
            DatabaseService db, 
            IMetaWhatsAppService whatsapp,
            IPatientService patientService,
            IHubContext<DashboardHub> hubContext)
        {
            _db = db;
            _whatsapp = whatsapp;
            _patientService = patientService;
            _hubContext = hubContext;
        }

        public async Task AddToQueueAsync(string appointmentId)
        {
            using var connection = _db.GetConnection();
            
            // Get appointment details
            var appointment = await connection.QueryFirstOrDefaultAsync<Appointment>(
                "SELECT * FROM appointments WHERE id = @Id",
                new { Id = appointmentId }
            );

            if (appointment == null) return;

            // Calculate priority score (FIFO based on arrival)
            var priorityScore = CalculatePriority(appointment.SlotTime);

            // Add to queue (explicitly set all fields for Dapper)
            var now = DateTime.UtcNow;
            var queueEntry = new QueueEntry
            {
                Id = Guid.NewGuid().ToString(),
                AppointmentId = appointmentId,
                PriorityScore = priorityScore,
                Status = "IN_QUEUE",
                Position = 0, // Will be set by ReorderQueue
                CreatedAt = now,
                UpdatedAt = now
            };

            await connection.ExecuteAsync(@"
                INSERT OR IGNORE INTO queue (id, appointment_id, priority_score, status, position, created_at, updated_at)
                VALUES (@Id, @AppointmentId, @PriorityScore, @Status, @Position, @CreatedAt, @UpdatedAt)",
                queueEntry
            );

            // Update appointment status
            await connection.ExecuteAsync(@"
                UPDATE appointments SET status = 'IN_QUEUE' WHERE id = @Id",
                new { Id = appointmentId }
            );

            // Reorder queue and notify
            await ReorderQueueAsync();
            
            // Get new position after reordering
            var entry = await connection.QueryFirstOrDefaultAsync<QueueEntry>(
                "SELECT * FROM queue WHERE appointment_id = @Id",
                new { Id = appointmentId }
            );
            
            if (entry != null)
            {
                // Send arrival confirmation (Notification 1)
                var patient = await _patientService.GetByIdAsync(appointment.PatientId);
                if (patient != null)
                {
                    var patientName = appointment.PatientName ?? patient.Name;
                    var message = _whatsapp.GetArrivalConfirmation(patientName, entry.Position);
                    await _whatsapp.SendTextMessageAsync(patient.PhoneNumber, message);
                    
                    // Track this notification
                    await connection.ExecuteAsync(@"
                        INSERT OR REPLACE INTO queue_position_history (appointment_id, last_notified_position, last_notification_time)
                        VALUES (@AppointmentId, @Position, @Time)",
                        new { AppointmentId = appointmentId, Position = entry.Position, Time = DateTime.UtcNow }
                    );
                }
            }
            
            // Broadcast real-time update to dashboard
            await _hubContext.Clients.All.SendAsync("QueueUpdated");
        }

        public async Task RemoveFromQueueAsync(string appointmentId)
        {
            using var connection = _db.GetConnection();
            await connection.ExecuteAsync(
                "DELETE FROM queue WHERE appointment_id = @AppointmentId",
                new { AppointmentId = appointmentId }
            );

            // Reorder remaining queue
            await ReorderQueueAsync();
            
            // Broadcast real-time update to dashboard
            await _hubContext.Clients.All.SendAsync("QueueUpdated");
        }

        public async Task<List<QueueEntry>> GetCurrentQueueAsync()
        {
            using var connection = _db.GetConnection();
            var entries = await connection.QueryAsync<QueueEntry>(@"
                SELECT * FROM queue 
                WHERE status = 'IN_QUEUE' 
                ORDER BY priority_score ASC"
            );
            return entries.ToList();
        }

        public async Task<List<object>> GetCurrentQueueWithPatientsAsync()
        {
            using var connection = _db.GetConnection();
            var entries = await connection.QueryAsync<dynamic>(@"
                SELECT 
                    q.id,
                    q.appointment_id as AppointmentId,
                    q.position as Position,
                    q.priority_score as PriorityScore,
                    COALESCE(a.patient_name, p.name) as PatientName,
                    p.phone_number as PhoneNumber,
                    a.slot_time as SlotTime
                FROM queue q
                JOIN appointments a ON q.appointment_id = a.id
                JOIN patients p ON a.patient_id = p.id
                WHERE q.status = 'IN_QUEUE'
                ORDER BY q.priority_score ASC"
            );
            
            return entries.Select(e => new
            {
                Id = e.id,
                AppointmentId = e.AppointmentId,
                Position = e.Position,
                PriorityScore = e.PriorityScore,
                PatientName = e.PatientName,
                PhoneNumber = e.PhoneNumber,
                SlotTime = e.SlotTime,
                EstimatedWait = ((int)e.Position - 1) * 10
            }).ToList<object>();
        }

        public async Task<QueuePositionDto> GetPositionAsync(string appointmentId)
        {
            using var connection = _db.GetConnection();
            var entry = await connection.QueryFirstOrDefaultAsync<QueueEntry>(
                "SELECT * FROM queue WHERE appointment_id = @AppointmentId",
                new { AppointmentId = appointmentId }
            );

            if (entry == null)
                return new QueuePositionDto { Position = 0, EstimatedWaitMinutes = 0 };

            return new QueuePositionDto
            {
                Position = entry.Position,
                EstimatedWaitMinutes = (entry.Position - 1) * 10 // 10 min per patient
            };
        }

        public async Task ReorderQueueAsync()
        {
            using var connection = _db.GetConnection();
            
            // Get all queue entries ordered by priority
            var entries = await connection.QueryAsync<QueueEntry>(@"
                SELECT * FROM queue 
                WHERE status = 'IN_QUEUE' 
                ORDER BY priority_score ASC"
            );

            int position = 1;
            foreach (var entry in entries)
            {
                var oldPosition = entry.Position;
                entry.Position = position;

                // Update position in database
                await connection.ExecuteAsync(@"
                    UPDATE queue 
                    SET position = @Position, updated_at = @UpdatedAt 
                    WHERE id = @Id",
                    new { Position = entry.Position, UpdatedAt = DateTime.UtcNow, Id = entry.Id }
                );

                // Update appointment
                await connection.ExecuteAsync(@"
                    UPDATE appointments 
                    SET queue_position = @Position 
                    WHERE id = @AppointmentId",
                    new { Position = entry.Position, AppointmentId = entry.AppointmentId }
                );

                // Smart position-aware notifications
                // Get last notified position
                var lastNotified = await connection.QueryFirstOrDefaultAsync<int?>(@"
                    SELECT last_notified_position FROM queue_position_history 
                    WHERE appointment_id = @AppointmentId",
                    new { AppointmentId = entry.AppointmentId }
                ) ?? 0;
                
                var appointment = await connection.QueryFirstOrDefaultAsync<Appointment>(
                    "SELECT * FROM appointments WHERE id = @Id",
                    new { Id = entry.AppointmentId }
                );
                var patient = await _patientService.GetByIdAsync(appointment!.PatientId);
                
                if (patient != null)
                {
                    string? message = null;
                    int newNotifiedPosition = lastNotified;
                    var patientName = appointment.PatientName ?? patient.Name;
                    
                    // Notification 2: Position changed to 2
                    if (position == 2 && lastNotified != 2)
                    {
                        message = _whatsapp.GetNextInLineNotification(patientName);
                        newNotifiedPosition = 2;
                    }
                    // Notification 3: Now serving (position 1)
                    else if (position == 1 && lastNotified != 1)
                    {
                        message = _whatsapp.GetNowServingNotification(patientName);
                        newNotifiedPosition = 1;
                    }
                    
                    if (message != null)
                    {
                        await _whatsapp.SendTextMessageAsync(patient.PhoneNumber, message);
                        
                        // Update notification tracking
                        await connection.ExecuteAsync(@"
                            INSERT OR REPLACE INTO queue_position_history (appointment_id, last_notified_position, last_notification_time)
                            VALUES (@AppointmentId, @Position, @Time)",
                            new { AppointmentId = entry.AppointmentId, Position = newNotifiedPosition, Time = DateTime.UtcNow }
                        );
                    }
                }

                position++;
            }
        }

        private long CalculatePriority(DateTime slotTime)
        {
            // Strict FIFO based on Arrival Time (When marked 'Arrive')
            // Using Ticks ensures nanosecond precision for order
            return DateTime.UtcNow.Ticks;
        }
    }
}
