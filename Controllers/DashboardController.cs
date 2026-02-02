using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using ClinicQueue.Services;

namespace ClinicQueue.Controllers
{
    [ApiController]
    [Route("api/dashboard")]
    [Authorize]
    public class DashboardController : ControllerBase
    {
        private readonly IAppointmentService _appointmentService;
        private readonly IQueueService _queueService;

        public DashboardController(
            IAppointmentService appointmentService,
            IQueueService queueService)
        {
            _appointmentService = appointmentService;
            _queueService = queueService;
        }

        [HttpGet("appointments/today")]
        public async Task<IActionResult> GetTodayAppointments([FromQuery] DateTime? date)
        {
            // Note: This endpoint might need to be renamed or generalized if it's used for any day.
            // For now, let's keep it but make it work with the passed date.
            var targetDate = date ?? DateTime.Today;
            var allAppointments = await _appointmentService.GetTodayAppointmentsAsync();
            var appointments = allAppointments.Where(a => a.SlotTime.Date == targetDate.Date).ToList();
            return Ok(appointments);
        }

        [HttpPatch("appointments/{id}/arrive")]
        public async Task<IActionResult> MarkArrived(string id)
        {
            try
            {
                await _appointmentService.UpdateStatusAsync(id, "ARRIVED");
                await _queueService.AddToQueueAsync(id);
                return Ok(new { success = true, message = "Patient marked as arrived and added to queue" });
            }
            catch (Exception ex)
            {
                return Ok(new { success = false, message = $"Failed to mark patient as arrived: {ex.Message}" });
            }
        }

        [HttpPatch("appointments/{id}/no-show")]
        public async Task<IActionResult> MarkNoShow(string id)
        {
            try
            {
                await _appointmentService.UpdateStatusAsync(id, "NO_SHOW");
                await _queueService.RemoveFromQueueAsync(id);
                return Ok(new { success = true, message = "Patient marked as no-show" });
            }
            catch (Exception ex)
            {
                return Ok(new { success = false, message = $"Failed to mark patient as no-show: {ex.Message}" });
            }
        }

        [HttpPatch("appointments/{id}/start-consultation")]
        public async Task<IActionResult> StartConsultation(string id)
        {
            try
            {
                // Check if another patient is already IN_CONSULTATION
                var allAppointments = await _appointmentService.GetTodayAppointmentsAsync();
                var inConsultation = allAppointments.FirstOrDefault(a => a.Status == "IN_CONSULTATION");
                
                if (inConsultation != null && inConsultation.Id != id)
                {
                    return Ok(new { success = false, message = $"Another patient ({inConsultation.PatientName}) is already in consultation. Please complete their appointment first." });
                }
                
                await _appointmentService.UpdateStatusAsync(id, "IN_CONSULTATION");
                await _queueService.RemoveFromQueueAsync(id);
                return Ok(new { success = true, message = "Consultation started" });
            }
            catch (Exception ex)
            {
                return Ok(new { success = false, message = $"Failed to start consultation: {ex.Message}" });
            }
        }

        [HttpPatch("appointments/{id}/complete")]
        public async Task<IActionResult> CompleteAppointment(string id)
        {
            try
            {
                await _appointmentService.UpdateStatusAsync(id, "COMPLETED");
                
                // Auto-move next patient to NOW SERVING
                var queue = await _queueService.GetCurrentQueueAsync();
                if (queue.Any())
                {
                    var nextPatient = queue.OrderBy(q => q.Position).First();
                    await _appointmentService.UpdateStatusAsync(nextPatient.AppointmentId, "IN_CONSULTATION");
                    await _queueService.RemoveFromQueueAsync(nextPatient.AppointmentId);
                }
                
                return Ok(new { success = true, message = "Appointment completed and next patient moved to NOW SERVING" });
            }
            catch (Exception ex)
            {
                return Ok(new { success = false, message = $"Failed to complete appointment: {ex.Message}" });
            }
        }

        [HttpGet("slots")]
        public async Task<IActionResult> GetDashboardSlots([FromQuery] DateTime? date)
        {
            var slots = await _appointmentService.GetDashboardSlotsAsync(date);
            return Ok(slots);
        }

        [HttpGet("queue/live")]
        public async Task<IActionResult> GetLiveQueue()
        {
            var queue = await _queueService.GetCurrentQueueWithPatientsAsync();
            return Ok(queue);
        }
    }
}
