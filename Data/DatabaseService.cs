using Microsoft.Data.Sqlite;
using Dapper;

namespace ClinicQueue.Data
{
    public class DatabaseService
    {
        private readonly string _connectionString;

        public DatabaseService(string connectionString)
        {
            _connectionString = connectionString;
            InitializeDatabase();
        }

        public SqliteConnection GetConnection()
        {
            var connection = new SqliteConnection(_connectionString);
            connection.Open();
            return connection;
        }

        private void InitializeDatabase()
        {
            using var connection = GetConnection();
            
            // Create Patients table
            connection.Execute(@"
                CREATE TABLE IF NOT EXISTS patients (
                    id TEXT PRIMARY KEY,
                    name TEXT NOT NULL,
                    phone_number TEXT UNIQUE NOT NULL,
                    created_at DATETIME DEFAULT CURRENT_TIMESTAMP,
                    last_visit DATETIME
                )
            ");

            // Create Appointments table
            connection.Execute(@"
                CREATE TABLE IF NOT EXISTS appointments (
                    id TEXT PRIMARY KEY,
                    patient_id TEXT NOT NULL,
                    slot_time DATETIME NOT NULL,
                    status TEXT NOT NULL DEFAULT 'BOOKED',
                    queue_position INTEGER,
                    created_at DATETIME DEFAULT CURRENT_TIMESTAMP,
                    updated_at DATETIME DEFAULT CURRENT_TIMESTAMP,
                    FOREIGN KEY (patient_id) REFERENCES patients(id)
                )
            ");

            connection.Execute(@"
                CREATE INDEX IF NOT EXISTS idx_appointments_slot ON appointments(slot_time)
            ");

            connection.Execute(@"
                CREATE INDEX IF NOT EXISTS idx_appointments_status ON appointments(status)
            ");

            // Create Queue table
            connection.Execute(@"
                CREATE TABLE IF NOT EXISTS queue (
                    id TEXT PRIMARY KEY,
                    appointment_id TEXT UNIQUE NOT NULL,
                    position INTEGER NOT NULL,
                    priority_score INTEGER NOT NULL,
                    status TEXT DEFAULT 'IN_QUEUE',
                    created_at DATETIME DEFAULT CURRENT_TIMESTAMP,
                    updated_at DATETIME DEFAULT CURRENT_TIMESTAMP,
                    FOREIGN KEY (appointment_id) REFERENCES appointments(id)
                )
            ");

            connection.Execute(@"
                CREATE INDEX IF NOT EXISTS idx_queue_priority ON queue(priority_score)
            ");

            // Create Notification Log table
            connection.Execute(@"
                CREATE TABLE IF NOT EXISTS notification_log (
                    id TEXT PRIMARY KEY,
                    appointment_id TEXT,
                    phone TEXT NOT NULL,
                    message TEXT NOT NULL,
                    template TEXT,
                    status TEXT DEFAULT 'pending',
                    sent_at DATETIME DEFAULT CURRENT_TIMESTAMP,
                    FOREIGN KEY (appointment_id) REFERENCES appointments(id)
                )
            ");

            // Create Queue Position History table (for notification tracking)
            connection.Execute(@"
                CREATE TABLE IF NOT EXISTS queue_position_history (
                    appointment_id TEXT PRIMARY KEY,
                    last_notified_position INTEGER NOT NULL,
                    last_notification_time DATETIME NOT NULL,
                    next_in_queue_notified INTEGER DEFAULT 0,
                    arrival_reminder_sent INTEGER DEFAULT 0,
                    FOREIGN KEY (appointment_id) REFERENCES appointments(id)
                )
            ");
            
            // Run migrations
            RunMigrations(connection);
        }
        
        private void RunMigrations(SqliteConnection connection)
        {
            // Migration 1: Add PatientName, ReminderSent, ExpectedToArrive, DoctorName to appointments
            AddColumnIfNotExists(connection, "appointments", "patient_name", "TEXT");
            AddColumnIfNotExists(connection, "appointments", "reminder_sent", "INTEGER DEFAULT 0");
            AddColumnIfNotExists(connection, "appointments", "expected_to_arrive", "INTEGER DEFAULT 0");
            AddColumnIfNotExists(connection, "appointments", "doctor_name", "TEXT");
            AddColumnIfNotExists(connection, "appointments", "specialty", "TEXT");
            
            // Create index for reminder queries
            connection.Execute(@"
                CREATE INDEX IF NOT EXISTS idx_appointments_reminder 
                ON appointments(slot_time, status, reminder_sent) 
                WHERE status = 'BOOKED' AND reminder_sent = 0
            ");
        }
        
        private void AddColumnIfNotExists(SqliteConnection connection, string table, string column, string type)
        {            // Check if column exists
            var columnExists = connection.QueryFirstOrDefault<int>(
                $"SELECT COUNT(*) FROM pragma_table_info('{table}') WHERE name='{column}'"
            ) > 0;
            
            if (!columnExists)
            {
                connection.Execute($"ALTER TABLE {table} ADD COLUMN {column} {type}");
            }
        }
    }
}
