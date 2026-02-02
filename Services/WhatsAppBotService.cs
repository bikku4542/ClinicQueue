using ClinicQueue.Shared.DTOs;
using ClinicQueue.Shared.Models;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;

namespace ClinicQueue.Services
{
    public class WhatsAppBotService
    {
        private readonly IAppointmentService _appointmentService;
        private readonly IPatientService _patientService;
        private readonly IQueueService _queueService;
        private readonly IMetaWhatsAppService _metaService;
        private readonly IReminderService _reminderService;

        // Session state management - Concurrent for thread safety
        private static readonly ConcurrentDictionary<string, (string State, BookingSession? Data)> _sessions = new();

        public WhatsAppBotService(
            IAppointmentService appointmentService,
            IPatientService patientService,
            IQueueService queueService,
            IMetaWhatsAppService metaService,
            IReminderService reminderService)
        {
            _appointmentService = appointmentService;
            _patientService = patientService;
            _queueService = queueService;
            _metaService = metaService;
            _reminderService = reminderService;
        }

        public class BookingSession
        {
            public string? PatientName { get; set; }
            public string? Specialty { get; set; }
            public string? DoctorName { get; set; }
            public DateTime? SelectedDate { get; set; }
            public SlotDto? SelectedSlot { get; set; }
            public List<SlotDto>? AvailableSlots { get; set; }
        }

        public async Task<string> HandleMessageAsync(string phoneNumber, string input)
        {
            var normalizedInput = input.Trim().ToUpper();
            
            // PRIORITY 1: Handle ID-based routing (Explicit IDs)
            if (normalizedInput.StartsWith("REMINDER_YES_"))
            {
                var appointmentId = input.Substring("reminder_yes_".Length);
                await _reminderService.HandleReminderYesAsync(appointmentId, phoneNumber);
                return "REMINDER_CONFIRMED";
            }

            if (normalizedInput.StartsWith("REMINDER_NO_"))
            {
                var appointmentId = input.Substring("reminder_no_".Length);
                await _reminderService.HandleReminderNoAsync(appointmentId, phoneNumber);
                return "REMINDER_CANCELLED";
            }

            switch (input)
            {
                case "btn_book":
                case "book": // Legacy support
                    _sessions.TryRemove(phoneNumber, out _);
                    return await StartBookingFlow(phoneNumber);

                case "btn_queue":
                case "queue": // Legacy support
                    var responseText = await ShowQueuePosition(phoneNumber);
                    await _metaService.SendTextMessageAsync(phoneNumber, responseText);
                    return responseText;
                
                case "btn_confirm_yes":
                    if (_sessions.TryGetValue(phoneNumber, out var sYes) && sYes.State == "AWAITING_CONFIRMATION")
                        return await CompleteBooking(phoneNumber, sYes.Data!);
                    break;
                
                case "btn_confirm_no":
                    _sessions.TryRemove(phoneNumber, out _);
                    await _metaService.SendTextMessageAsync(phoneNumber, "❌ *Booking Cancelled*\n\nYou can start again anytime by sending BOOK.");
                    return "CANCELLED";

                case "tomorrow":
                    return await HandleTomorrowCommand(phoneNumber);
            }

            // PRIORITY 2: Handle text-based commands (Restart flow)
            if (normalizedInput == "BOOK" || normalizedInput == "START" || normalizedInput == "HI" || normalizedInput == "HELLO")
            {
                _sessions.TryRemove(phoneNumber, out _);
                return await SendWelcomeMessage(phoneNumber);
            }

            if (normalizedInput == "TOMORROW")
            {
                _sessions.TryRemove(phoneNumber, out _);
                return await HandleTomorrowCommand(phoneNumber);
            }

            // PRIORITY 3: Handle active session state
            if (_sessions.TryGetValue(phoneNumber, out var session))
            {
                return await ProcessSessionInput(phoneNumber, input, session.State, session.Data);
            }

            // PRIORITY 4: Default Welcome
            return await SendWelcomeMessage(phoneNumber);
        }

        private async Task<string> SendWelcomeMessage(string phoneNumber)
        {
            const string welcomeText = "🏥 *Welcome to Dr. Sharma's Clinic*\n\nHow can we assist you today?";
            
            var buttons = new List<ButtonDto>
            {
                new ButtonDto { Id = "btn_book", Title = "📅 Book Appointment" },
                new ButtonDto { Id = "btn_queue", Title = "📍 My Queue Status" }
            };

            await _metaService.SendButtonMessageAsync(phoneNumber, welcomeText, buttons);
            return "WELCOME_SENT";
        }

        private async Task<string> StartBookingFlow(string phoneNumber)
        {
            var patient = await _patientService.GetByPhoneAsync(phoneNumber);
            var bookingData = new BookingSession();

            // Always ask for the name to support family bookings
            _sessions[phoneNumber] = ("AWAITING_NAME", bookingData);
            
            var prompt = "👤 *Who is the patient?*\n\n" +
                         "Please enter the *Full Name* of the person visiting the clinic.";
            
            if (patient != null)
            {
                prompt += $"\n\n(Type *{patient.Name}* if booking for yourself)";
            }

            await _metaService.SendTextMessageAsync(phoneNumber, prompt);
            return "AWAITING_NAME";
        }

        private async Task<string> ShowSpecialtySelection(string phoneNumber, BookingSession data)
        {
            var specialties = new List<ListRowDto>
            {
                new ListRowDto { Id = "General", Title = "General Physician", Description = "Routine checkups & fever" },
                new ListRowDto { Id = "Dermatology", Title = "Dermatologist", Description = "Skin, hair & nail issues" },
                new ListRowDto { Id = "Pediatrics", Title = "Pediatrician", Description = "Child health specialist" },
                new ListRowDto { Id = "Orthopedics", Title = "Orthopedic", Description = "Bone & joint specialist" },
                new ListRowDto { Id = "ENT", Title = "ENT Specialist", Description = "Ear, Nose & Throat" }
            };

            await _metaService.SendListMessageAsync(phoneNumber, 
                "🏥 *Select Specialty*\n\nWhich department would you like to visit?", 
                "Select Specialty",
                new List<ListSectionDto> { new ListSectionDto { Title = "Specialties", Rows = specialties.Take(10).ToList() } });

            _sessions[phoneNumber] = ("AWAITING_SPECIALTY", data);
            return "SPECIALTY_LIST_SENT";
        }

        private async Task<string> ShowDoctorSelection(string phoneNumber, BookingSession data)
        {
            // In a real app, this would be filtered by Specialty from a DB
            var allDoctors = new List<(string Name, string Specialty, string Descr)>
            {
                ("Dr. Sharma", "General", "Senior Physician"),
                ("Dr. Verma", "General", "General Practitioner"),
                ("Dr. Mehta", "Dermatology", "Cosmetologist"),
                ("Dr. Gupta", "Pediatrics", "Senior Pediatrician"),
                ("Dr. Rao", "Orthopedics", "Surgeon"),
                ("Dr. Singh", "ENT", "ENT Surgeon")
            };

            var filteredDoctors = allDoctors
                .Where(d => d.Specialty == data.Specialty)
                .Select(d => new ListRowDto { Id = d.Name, Title = d.Name, Description = d.Descr })
                .ToList();

            if (!filteredDoctors.Any())
            {
                await _metaService.SendTextMessageAsync(phoneNumber, $"❌ No doctors found for {data.Specialty}. Showing all available doctors.");
                filteredDoctors = allDoctors.Select(d => new ListRowDto { Id = d.Name, Title = d.Name, Description = d.Specialty }).ToList();
            }

            await _metaService.SendListMessageAsync(phoneNumber, 
                $"👨‍⚕️ *Choose Doctor*\n\nAvailable doctors in {data.Specialty}:", 
                "Select Doctor",
                new List<ListSectionDto> { new ListSectionDto { Title = "Available Doctors", Rows = filteredDoctors.Take(10).ToList() } });

            _sessions[phoneNumber] = ("AWAITING_DOCTOR", data);
            return "DOCTOR_LIST_SENT";
        }

        private async Task<string> ProcessSessionInput(string phoneNumber, string input, string state, BookingSession? data)
        {
            data ??= new BookingSession();

            switch (state)
            {
                case "AWAITING_NAME":
                    data.PatientName = input;
                    // Persist name safely (or get existing record)
                    var p = await _patientService.GetOrCreateByPhoneAsync(input, phoneNumber);
                    _sessions[phoneNumber] = ("AWAITING_SPECIALTY", data);
                    return await ShowSpecialtySelection(phoneNumber, data);

                case "AWAITING_SPECIALTY":
                    data.Specialty = input;
                    return await ShowDoctorSelection(phoneNumber, data);

                case "AWAITING_DOCTOR":
                    data.DoctorName = input;
                    return await ShowDateSelection(phoneNumber, data);

                case "AWAITING_DATE":
                    if (DateTime.TryParse(input, out var date))
                    {
                        data.SelectedDate = date;
                        return await ShowTimeSlotSelection(phoneNumber, data);
                    }
                    return "❌ Invalid date. Please use the menu.";

                case "AWAITING_SLOT":
                    var slot = data.AvailableSlots?.FirstOrDefault(s => s.Time.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) == input);
                    if (slot != null)
                    {
                        data.SelectedSlot = slot;
                        return await ShowConfirmation(phoneNumber, data);
                    }
                    return "❌ This slot is no longer available. Please pick another.";

                case "AWAITING_CONFIRMATION":
                    if (input == "btn_confirm_yes") return await CompleteBooking(phoneNumber, data);
                    if (input == "btn_confirm_no") 
                    {
                        _sessions.TryRemove(phoneNumber, out _);
                        await _metaService.SendTextMessageAsync(phoneNumber, "❌ *Booking Cancelled*\n\nYou can start again anytime by sending BOOK.");
                        return "CANCELLED";
                    }
                    return "Please use the buttons provided.";

                default:
                    return await SendWelcomeMessage(phoneNumber);
            }
        }

        private async Task<string> ShowDateSelection(string phoneNumber, BookingSession data)
        {
            var dates = new List<ListRowDto>();
            var now = DateTime.Now;
            
            for (int i = 0; i < 7; i++)
            {
                var d = now.AddDays(i);
                
                // UX Improvement: If after 5:30 PM, today is effectively closed for new bookings
                if (i == 0 && now.Hour >= 17 && now.Minute >= 30) continue;
                // If after 6:00 PM (18:00), today is definitely closed
                if (i == 0 && now.Hour >= 18) continue;

                var label = i switch { 0 => "Today", 1 => "Tomorrow", _ => d.ToString("ddd, dd MMM") };
                dates.Add(new ListRowDto { Id = d.ToString("yyyy-MM-dd"), Title = label, Description = d.ToString("dddd") });
            }

            await _metaService.SendListMessageAsync(phoneNumber,
                "📅 *Select Date*\n\nChoose your preferred date:",
                "Pick Date",
                new List<ListSectionDto> { new ListSectionDto { Title = "Available Dates", Rows = dates.Take(10).ToList() } });

            _sessions[phoneNumber] = ("AWAITING_DATE", data);
            return "DATE_LIST_SENT";
        }

        private async Task<string> ShowTimeSlotSelection(string phoneNumber, BookingSession data)
        {
            if (data.SelectedDate == null) return await ShowDateSelection(phoneNumber, data);

            var slots = await _appointmentService.GetAvailableSlotsAsync(data.SelectedDate.Value);
            var filteredSlots = slots.Where(s => s.Time.Date == data.SelectedDate?.Date && s.IsAvailable).ToList();
            
            if (!filteredSlots.Any())
            {
                await _metaService.SendTextMessageAsync(phoneNumber, "❌ No available slots for this date. Please try another day.");
                return await ShowDateSelection(phoneNumber, data);
            }

            var slotRows = filteredSlots.Select(s => new ListRowDto
            {
                Id = s.Time.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture),
                Title = $"{s.Time:hh:mm tt}",
                Description = $"{s.MaxBookingsPerBatch - s.BookingsInBatch} spots remaining"
            }).ToList();

            data.AvailableSlots = filteredSlots;

            await _metaService.SendListMessageAsync(phoneNumber,
                "⏰ *Available Time Slots*\n\nSlots are in 30-minute batches:",
                "Choose Time",
                new List<ListSectionDto> { new ListSectionDto { Title = "Time Slots", Rows = slotRows.Take(10).ToList() } });

            _sessions[phoneNumber] = ("AWAITING_SLOT", data);
            return "TIME_LIST_SENT";
        }

        private async Task<string> ShowConfirmation(string phoneNumber, BookingSession data)
        {
            var confirmText = $"✅ *Confirm Appointment Details*\n\n" +
                             $"👤 *Patient:* {data.PatientName}\n" +
                             $"🏥 *Specialty:* {data.Specialty}\n" +
                             $"👨‍⚕️ *Doctor:* {data.DoctorName}\n" +
                             $"📅 *Date:* {data.SelectedDate:dddd, dd MMM}\n" +
                             $"⏰ *Time:* {data.SelectedSlot?.Time:hh:mm tt}";

            var buttons = new List<ButtonDto>
            {
                new ButtonDto { Id = "btn_confirm_yes", Title = "✅ Confirm" },
                new ButtonDto { Id = "btn_confirm_no", Title = "❌ Cancel" }
            };

            await _metaService.SendButtonMessageAsync(phoneNumber, confirmText, buttons);
            _sessions[phoneNumber] = ("AWAITING_CONFIRMATION", data);
            return "CONFIRMATION_SENT";
        }

        private async Task<string> CompleteBooking(string phoneNumber, BookingSession data)
        {
            try
            {
                var patient = await _patientService.GetByPhoneAsync(phoneNumber);
                await _appointmentService.CreateAsync(new CreateAppointmentRequest
                {
                    PatientId = patient!.Id,
                    PhoneNumber = phoneNumber,
                    PatientName = patient.Name,
                    SlotTime = data.SelectedSlot!.Time,
                    DoctorName = data.DoctorName!,
                    Specialty = data.Specialty!
                });

                _sessions.TryRemove(phoneNumber, out _);

                var successMsg = $"🎉 *Appointment Confirmed!*\n\n" +
                               $"📅 {data.SelectedDate:dddd, dd MMM}\n" +
                               $"⏰ {data.SelectedSlot.Time:hh:mm tt}\n" +
                               $"👨‍⚕️ {data.DoctorName}\n\n" +
                               $"⏳ Please arrive 10 mins early.\n" +
                               $"We will notify you 20 mins before your slot.\n\n" +
                               $"_ClinicQueue_";

                await _metaService.SendTextMessageAsync(phoneNumber, successMsg);
                return "BOOKING_COMPLETE";
            }
            catch (Exception ex)
            {
                _sessions.TryRemove(phoneNumber, out _);
                await _metaService.SendTextMessageAsync(phoneNumber, $"❌ *Booking Failed*\n\nError: {ex.Message}\n\nPlease try again.");
                return "ERROR";
            }
        }

        private async Task<string> ShowQueuePosition(string phoneNumber)
        {
            var patient = await _patientService.GetByPhoneAsync(phoneNumber);
            if (patient == null) return "❌ No active appointments found.";

            var history = await _patientService.GetHistoryAsync(patient.Id);
            var activeApts = history.Where(a => a.Status != "COMPLETED" && a.Status != "CANCELLED" && a.Status != "NO_SHOW").ToList();

            if (!activeApts.Any()) return "❌ No active appointments.";

            var response = "📋 *Active Appointments*";
            foreach (var activeApt in activeApts)
            {
                var patientName = activeApt.PatientName ?? patient.Name;
                response += $"\n\n👤 *Patient: {patientName}*";
                response += $"\n👨‍⚕️ Doctor: {activeApt.DoctorName}";
                
                if (activeApt.Status == "BOOKED" || activeApt.Status == "ARRIVED")
                {
                    response += $"\n⏰ Time: {activeApt.SlotTime:hh:mm tt}";
                    response += $"\nStatus: {activeApt.Status}";
                }
                else // IN_QUEUE or IN_CONSULTATION
                {
                    var position = await _queueService.GetPositionAsync(activeApt.Id);
                    if (position.Position > 0)
                    {
                        response += $"\n📍 Position: #{position.Position}";
                        response += $"\n⏳ Est. Wait: ~{position.EstimatedWaitMinutes} mins";
                    }
                    else
                    {
                        response += $"\nStatus: {activeApt.Status}";
                    }
                }
            }

            return response;
        }

        private async Task<string> HandleTomorrowCommand(string phoneNumber)
        {
            var now = DateTime.Now;
            var cutoff = now.Date.AddHours(17).AddMinutes(30); // 5:30 PM

            if (now >= cutoff)
            {
                var msg = "✅ *You can book for tomorrow right now!*\n\n" +
                          "Just send *BOOK* and select *Tomorrow* to see available slots.";
                await _metaService.SendTextMessageAsync(phoneNumber, msg);
                return "TOMORROW_AVAILABLE";
            }
            else
            {
                var diff = cutoff - now;
                var timeStr = "";
                if (diff.Hours > 0) timeStr += $"{diff.Hours} hour{(diff.Hours > 1 ? "s" : "")} ";
                if (diff.Minutes > 0) timeStr += $"{diff.Minutes} minute{(diff.Minutes > 1 ? "s" : "")}";
                
                var msg = "📅 *Tomorrow's Booking*\n\n" +
                          "You can book for tomorrow after *5:30 PM* today.\n\n" +
                          $"⏰ That's in *{timeStr.Trim()}*.\n\n" +
                          "Send *BOOK* after 5:30 PM to see tomorrow's slots.";
                await _metaService.SendTextMessageAsync(phoneNumber, msg);
                return "TOMORROW_COUNTDOWN";
            }
        }
    }
}
