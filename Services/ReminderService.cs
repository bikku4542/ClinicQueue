using Hangfire;
using Dapper;
using ClinicQueue.Data;
using ClinicQueue.Shared.DTOs;

namespace ClinicQueue.Services
{
    public interface IReminderService
    {
        Task SendAppointmentReminderAsync(string appointmentId);
        Task ScheduleReminderAsync(string appointmentId, DateTime slotTime);
        Task CancelReminderAsync(string appointmentId);
        Task HandleReminderYesAsync(string appointmentId, string phoneNumber);
        Task HandleReminderNoAsync(string appointmentId, string phoneNumber);
    }

    public class ReminderService : IReminderService
    {
        private readonly IMetaWhatsAppService _metaService;
        private readonly DatabaseService _db;
        private readonly ILogger<ReminderService> _logger;

        public ReminderService(
            IMetaWhatsAppService metaService,
            DatabaseService db,
            ILogger<ReminderService> logger)
        {
            _metaService = metaService;
            _db = db;
            _logger = logger;
        }

        public Task ScheduleReminderAsync(string appointmentId, DateTime slotTime)
        {
            var reminderTime = slotTime.AddMinutes(-20);
            
            // Only schedule if in the future
            if (reminderTime > DateTime.Now)
            {
                BackgroundJob.Schedule<IReminderService>(
                    x => x.SendAppointmentReminderAsync(appointmentId),
                    reminderTime
                );
                
                _logger.LogInformation($"Scheduled reminder for appointment {appointmentId} at {reminderTime}");
            }
            else
            {
                _logger.LogWarning($"Cannot schedule reminder for {appointmentId} - time has passed");
            }
            
            return Task.CompletedTask;
        }

        public Task CancelReminderAsync(string appointmentId)
        {
            // Hangfire doesn't provide easy way to cancel specific scheduled job
            // Instead, the SendAppointmentReminderAsync will check status and skip if not BOOKED
            _logger.LogInformation($"Reminder cancellation requested for {appointmentId}");
            return Task.CompletedTask;
        }

        [AutomaticRetry(Attempts = 0)] // Don't retry reminders
        public async Task SendAppointmentReminderAsync(string appointmentId)
        {
            try
            {
                _logger.LogInformation($"Processing reminder for appointment {appointmentId}");
                
                using var connection = _db.GetConnection();
                
                // Get appointment with patient info
                var appointment = await connection.QueryFirstOrDefaultAsync<dynamic>(@"
                    SELECT 
                        a.id,
                        a.status,
                        a.slot_time as SlotTime,
                        a.patient_name as PatientName,
                        a.reminder_sent as ReminderSent,
                        p.phone_number as PhoneNumber
                    FROM appointments a
                    JOIN patients p ON a.patient_id = p.id
                    WHERE a.id = @AppointmentId
                ", new { AppointmentId = appointmentId });

                if (appointment == null)
                {
                    _logger.LogWarning($"Appointment {appointmentId} not found");
                    return;
                }

                // Only send if still BOOKED and not already sent
                if (appointment.status != "BOOKED")
                {
                    _logger.LogInformation($"Skipping reminder for {appointmentId} - status is {appointment.status}");
                    return;
                }

                if (appointment.ReminderSent == 1)
                {
                    _logger.LogInformation($"Skipping reminder for {appointmentId} - already sent");
                    return;
                }

                // Format the time
                DateTime slotTime = appointment.SlotTime;
                string dateDisplay = slotTime.ToString("dddd, MMM dd, yyyy");
                string timeDisplay = slotTime.ToString("h:mm tt");

                // Build reminder message
                string message = $"⏰ *Appointment Reminder*\n\n" +
                               $"Hi {appointment.PatientName},\n" +
                               $"Your appointment is in *20 minutes*.\n\n" +
                               $"📅 {dateDisplay}\n" +
                               $"⏰ {timeDisplay}\n" +
                               $"👨‍⚕️ Dr. Sharma's Clinic\n\n" +
                               $"Are you on your way?";

                // Send with YES/NO buttons
                await _metaService.SendButtonMessageAsync(
                    appointment.PhoneNumber,
                    message,
                    new List<ButtonDto>
                    {
                        new ButtonDto { Id = $"reminder_yes_{appointmentId}", Title = "✅ Yes, I'm coming" },
                        new ButtonDto { Id = $"reminder_no_{appointmentId}", Title = "❌ No, I can't come" }
                    }
                );

                // Mark as sent
                await connection.ExecuteAsync(@"
                    UPDATE appointments 
                    SET reminder_sent = 1 
                    WHERE id = @AppointmentId
                ", new { AppointmentId = appointmentId });

                _logger.LogInformation($"Reminder sent successfully to {appointment.PhoneNumber} for appointment {appointmentId}");
            }
            catch (Exception ex)
            {
                _logger.LogError($"Error sending reminder for {appointmentId}: {ex.Message}");
                throw; // Let Hangfire log the failure
            }
        }

        public async Task HandleReminderYesAsync(string appointmentId, string phoneNumber)
        {
            using var connection = _db.GetConnection();
            
            // Mark as expected to arrive
            await connection.ExecuteAsync(@"
                UPDATE appointments 
                SET expected_to_arrive = 1 
                WHERE id = @AppointmentId
            ", new { AppointmentId = appointmentId });

            await _metaService.SendTextMessageAsync(phoneNumber,
                "👍 *Great!*\n\n" +
                "Please proceed to the clinic.\n" +
                "We'll update your queue position once you arrive.\n\n" +
                "_ClinicQueue_");

            _logger.LogInformation($"Appointment {appointmentId} marked as expected to arrive");
        }

        public async Task HandleReminderNoAsync(string appointmentId, string phoneNumber)
        {
            using var connection = _db.GetConnection();
            
            // Mark as NO_SHOW directly
            await connection.ExecuteAsync(@"
                UPDATE appointments 
                SET status = 'NO_SHOW', updated_at = CURRENT_TIMESTAMP 
                WHERE id = @AppointmentId
            ", new { AppointmentId = appointmentId });

            await _metaService.SendTextMessageAsync(phoneNumber,
                "❌ *Appointment Cancelled*\n\n" +
                "Thanks for letting us know.\n" +
                "You can book again anytime by sending *BOOK*.\n\n" +
                "_ClinicQueue_");

            _logger.LogInformation($"Appointment {appointmentId} marked as NO_SHOW due to reminder response");
        }
    }
}
