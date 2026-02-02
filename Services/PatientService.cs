using ClinicQueue.Data;
using ClinicQueue.Shared.Models;
using Dapper;

namespace ClinicQueue.Services
{
    public interface IPatientService
    {
        Task<Patient?> GetByIdAsync(string id);
        Task<Patient?> GetByPhoneAsync(string phoneNumber);
        Task<Patient> GetOrCreateByPhoneAsync(string name, string phoneNumber);
        Task<List<Appointment>> GetHistoryAsync(string patientId);
    }

    public class PatientService : IPatientService
    {
        private readonly DatabaseService _db;

        public PatientService(DatabaseService db)
        {
            _db = db;
        }

        public async Task<Patient?> GetByIdAsync(string id)
        {
            using var connection = _db.GetConnection();
            return await connection.QueryFirstOrDefaultAsync<Patient>(
                "SELECT * FROM patients WHERE id = @Id",
                new { Id = id }
            );
        }

        public async Task<Patient?> GetByPhoneAsync(string phoneNumber)
        {
            using var connection = _db.GetConnection();
            return await connection.QueryFirstOrDefaultAsync<Patient>(
                "SELECT * FROM patients WHERE phone_number = @Phone",
                new { Phone = phoneNumber }
            );
        }

        public async Task<Patient> GetOrCreateByPhoneAsync(string name, string phoneNumber)
        {
            var existing = await GetByPhoneAsync(phoneNumber);
            if (existing != null) return existing;

            var patient = new Patient
            {
                Name = name,
                PhoneNumber = phoneNumber
            };

            using var connection = _db.GetConnection();
            await connection.ExecuteAsync(@"
                INSERT INTO patients (id, name, phone_number, created_at)
                VALUES (@Id, @Name, @PhoneNumber, @CreatedAt)",
                patient
            );

            return patient;
        }

        public async Task<List<Appointment>> GetHistoryAsync(string patientId)
        {
            using var connection = _db.GetConnection();
            var appointments = await connection.QueryAsync<Appointment>(@"
                SELECT * FROM appointments 
                WHERE patient_id = @PatientId 
                ORDER BY slot_time DESC 
                LIMIT 10",
                new { PatientId = patientId }
            );
            return appointments.ToList();
        }
    }
}
