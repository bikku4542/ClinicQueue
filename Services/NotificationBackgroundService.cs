using ClinicQueue.Data;
using ClinicQueue.Services;
using Dapper;

namespace ClinicQueue.Services
{
    public class NotificationBackgroundService
    {
        private readonly DatabaseService _db;
        private readonly IQueueService _queueService;
        private readonly IAppointmentService _appointmentService;
        private readonly IPatientService _patientService;
        private readonly IMetaWhatsAppService _whatsapp;
        private readonly ILogger<NotificationBackgroundService> _logger;

        public NotificationBackgroundService(
            DatabaseService db,
            IQueueService queueService,
            IAppointmentService appointmentService,
            IPatientService patientService,
            IMetaWhatsAppService whatsapp,
            ILogger<NotificationBackgroundService> logger)
        {
            _db = db;
            _queueService = queueService;
            _appointmentService = appointmentService;
            _patientService = patientService;
            _whatsapp = whatsapp;
            _logger = logger;
        }

        /// <summary>
        /// Notify patients when they reach position #2 in queue (next to be called)
        /// Runs every 1 minute
        /// </summary>
        public async Task NotifyNextInQueue()
        {
            try
            {
                _logger.LogInformation("Running NotifyNextInQueue job");

                using var connection = _db.GetConnection();

                // Get all patients at position #2
                var nextPatients = await connection.QueryAsync<dynamic>(@"
                    SELECT 
                        q.appointment_id as AppointmentId,
                        q.position as Position,
                        p.name as PatientName,
                        p.phone_number as PhoneNumber,
                        qph.next_in_queue_notified as AlreadyNotified
                    FROM queue q
                    JOIN appointments a ON q.appointment_id = a.id
                    JOIN patients p ON a.patient_id = p.id
                    LEFT JOIN queue_position_history qph ON qph.appointment_id = q.appointment_id
                    WHERE q.status = 'IN_QUEUE' 
                    AND q.position = 2
                ");

                foreach (var patient in nextPatients)
                {
                    // Skip if already notified
                    if (patient.AlreadyNotified == 1)
                    {
                        _logger.LogInformation($"Patient {patient.PatientName} already notified for position 2");
                        continue;
                    }

                    // Send "You're Next" notification
                    await _whatsapp.SendYouAreNextNotificationAsync(
                        patient.PhoneNumber,
                        patient.PatientName,
                        2,
                        10 // Estimated 10 minutes wait
                    );

                    // Mark as notified
                    await connection.ExecuteAsync(@"
                        INSERT INTO queue_position_history (appointment_id, last_notified_position, last_notification_time, next_in_queue_notified)
                        VALUES (@AppointmentId, 2, @Now, 1)
                        ON CONFLICT(appointment_id) DO UPDATE SET
                            next_in_queue_notified = 1,
                            last_notification_time = @Now
                    ", new { AppointmentId = patient.AppointmentId, Now = DateTime.UtcNow });

                    _logger.LogInformation($"Sent 'You're Next' notification to {patient.PatientName}");
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in NotifyNextInQueue job");
            }
        }

        /// <summary>
        /// Send arrival reminders to patients 20 minutes before appointment if not arrived
        /// Runs every 5 minutes
        /// </summary>
        public async Task SendArrivalReminders()
        {
            try
            {
                _logger.LogInformation("Running SendArrivalReminders job");

                using var connection = _db.GetConnection();
                var now = DateTime.UtcNow;
                var reminderTime = now.AddMinutes(20);

                // Get appointments in 15-25 minute window that haven't arrived
                var upcomingAppointments = await connection.QueryAsync<dynamic>(@"
                    SELECT 
                        a.id as AppointmentId,
                        a.slot_time as SlotTime,
                        a.status as Status,
                        p.name as PatientName,
                        p.phone_number as PhoneNumber,
                        qph.arrival_reminder_sent as ReminderSent
                    FROM appointments a
                    JOIN patients p ON a.patient_id = p.id
                    LEFT JOIN queue_position_history qph ON qph.appointment_id = a.id
                    WHERE date(a.slot_time) = date(@Now)
                    AND a.slot_time BETWEEN @StartWindow AND @EndWindow
                    AND a.status = 'BOOKED'
                    AND (qph.arrival_reminder_sent IS NULL OR qph.arrival_reminder_sent = 0)
                ", new { 
                    Now = now,
                    StartWindow = now.AddMinutes(15),
                    EndWindow = now.AddMinutes(25)
                });

                foreach (var appointment in upcomingAppointments)
                {
                    // Send reminder
                    await _whatsapp.SendArrivalReminderAsync(
                        appointment.PhoneNumber,
                        appointment.PatientName,
                        DateTime.Parse(appointment.SlotTime.ToString())
                    );

                    // Mark reminder as sent
                    await connection.ExecuteAsync(@"
                        INSERT INTO queue_position_history (appointment_id, last_notified_position, last_notification_time, arrival_reminder_sent)
                        VALUES (@AppointmentId, 0, @Now, 1)
                        ON CONFLICT(appointment_id) DO UPDATE SET
                            arrival_reminder_sent = 1,
                            last_notification_time = @Now
                    ", new { AppointmentId = appointment.AppointmentId, Now = DateTime.UtcNow });

                    _logger.LogInformation($"Sent arrival reminder to {appointment.PatientName} for {appointment.SlotTime}");
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error in SendArrivalReminders job");
            }
        }
    }
}
