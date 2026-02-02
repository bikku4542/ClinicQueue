using ClinicQueue.Data;
using ClinicQueue.Services;
using ClinicQueue.Hubs;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.IdentityModel.Tokens;
using System.Text;
using Hangfire;
using Hangfire.Storage.SQLite;

var builder = WebApplication.CreateBuilder(args);

// Configuration
var jwtSecret = builder.Configuration["Jwt:Secret"] ?? "YourSuperSecretKey32CharactersLong!";
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection") 
    ?? "Data Source=clinic_queue.db";

// Add CORS
builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowReactApp", policy =>
    {
        policy.WithOrigins("http://localhost:3000", "http://localhost:5173")
              .AllowAnyHeader()
              .AllowAnyMethod()
              .AllowCredentials();
    });
});

// Add Services
builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();
builder.Services.AddSignalR();

// Database
builder.Services.AddSingleton(new DatabaseService(connectionString));

// Meta WhatsApp Service
builder.Services.AddHttpClient(); // Required for Meta API calls
builder.Services.AddSingleton<IMetaWhatsAppService>(sp =>
{
    var config = builder.Configuration.GetSection("Meta:WhatsApp");
    var db = sp.GetRequiredService<DatabaseService>();
    var httpClientFactory = sp.GetRequiredService<IHttpClientFactory>();
    var httpClient = httpClientFactory.CreateClient();
    var logger = sp.GetRequiredService<ILogger<MetaWhatsAppService>>();
    
    return new MetaWhatsAppService(
        phoneNumberId: config["PhoneNumberId"] ?? "YOUR_PHONE_NUMBER_ID",
        accessToken: config["AccessToken"] ?? "",
        apiVersion: config["ApiVersion"] ?? "v21.0",
        db: db,
        httpClient: httpClient,
        logger: logger
    );
});

// Application Services
builder.Services.AddScoped<IPatientService, PatientService>();
builder.Services.AddScoped<IAppointmentService, AppointmentService>();
builder.Services.AddScoped<IQueueService, QueueService>();
builder.Services.AddScoped<IReminderService, ReminderService>();
builder.Services.AddScoped<WhatsAppBotService>();
builder.Services.AddScoped<NotificationCronJobs>();
builder.Services.AddScoped<NotificationBackgroundService>();

// JWT Authentication
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = "ClinicQueueSystem",
            ValidAudience = "ClinicDashboard",
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtSecret))
        };
    });

// Hangfire for Cron Jobs
builder.Services.AddHangfire(config =>
    config.UseSQLiteStorage(connectionString));
builder.Services.AddHangfireServer();

var app = builder.Build();

// Configure Pipeline
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseCors("AllowReactApp");
app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.MapHub<DashboardHub>("/hubs/dashboard");

// Hangfire Dashboard
app.UseHangfireDashboard("/hangfire");

// Schedule Cron Jobs
RecurringJob.AddOrUpdate<NotificationCronJobs>(
    "send-reminders",
    job => job.SendAppointmentReminders(),
    "*/15 * * * *" // Every 15 minutes
);

// Automated Notifications
RecurringJob.AddOrUpdate<NotificationBackgroundService>(
    "queue-position-notifier",
    service => service.NotifyNextInQueue(),
    "*/1 * * * *" // Every 1 minute
);

RecurringJob.AddOrUpdate<NotificationBackgroundService>(
    "arrival-reminder-job",
    service => service.SendArrivalReminders(),
    "*/5 * * * *" // Every 5 minutes
);

app.Run();
