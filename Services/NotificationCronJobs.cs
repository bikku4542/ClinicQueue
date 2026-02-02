using ClinicQueue.Data;
using ClinicQueue.Shared.Models;
using Dapper;

namespace ClinicQueue.Services
{
    public class NotificationCronJobs
    {
        private readonly DatabaseService _db;
        private readonly IMetaWhatsAppService _whatsapp;
        private readonly IPatientService _patientService;

        public NotificationCronJobs(
            DatabaseService db,
            IMetaWhatsAppService whatsapp,
            IPatientService patientService)
        {
            _db = db;
            _whatsapp = whatsapp;
            _patientService = patientService;
        }

        public async Task SendAppointmentReminders()
        {
            using var connection = _db.GetConnection();
            
            // Get appointments in next 1 hour that haven't been reminded
            var upcomingAppointments = await connection.QueryAsync<dynamic>(@"
                SELECT a.*, COALESCE(a.patient_name, p.name) as PatientName, p.phone_number as PhoneNumber
                FROM appointments a
                JOIN patients p ON a.patient_id = p.id
                WHERE a.status = 'BOOKED'
                AND datetime(a.slot_time) BETWEEN datetime('now') AND datetime('now', '+1 hour')
                AND a.id NOT IN (
                    SELECT appointment_id FROM notification_log 
                    WHERE template = 'REMINDER' 
                    AND datetime(sent_at) > datetime('now', '-2 hours')
                )
            ");

            foreach (dynamic apt in upcomingAppointments)
            {
                try
                {
                    var message = _whatsapp.GetArrivalReminder(
                        apt.PatientName, 
                        (DateTime)apt.slot_time
                    );
                    
                    await _whatsapp.SendTextMessageAsync(apt.PhoneNumber, message);
                    
                    // Log reminder sent
                    await connection.ExecuteAsync(@"
                        INSERT INTO notification_log (id, appointment_id, phone, message, template, status)
                        VALUES (@Id, @AppointmentId, @Phone, @Message, 'REMINDER', 'sent')",
                        new {
                            Id = Guid.NewGuid().ToString(),
                            AppointmentId = apt.id,
                            Phone = apt.PhoneNumber,
                            Message = message
                        }
                    );
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Error sending reminder: {ex.Message}");
                }
            }
        }
    }
}
