using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.Extensions.DependencyInjection;
using My_clinic.Models;

namespace My_clinic.Helpers
{
    /// <summary>
    /// قراءة وحفظ "الزيارة القادمة" للمريض (العمود info.next_visit بصيغة yyyy/MM/dd
    /// أو yyyy/MM/dd HH:mm عند تحديد الساعة؛ العمود nvarchar(20) يتسع للصيغتين)
    /// </summary>
    public static class NextVisitHelper
    {
        private static readonly string[] Formats =
            { "yyyy/MM/dd HH:mm", "yyyy/M/d H:mm", "yyyy/MM/dd", "yyyy/M/d", "yyyy-MM-dd", "yyyy-M-d", "dd/MM/yyyy", "d/M/yyyy" };

        /// <summary>مدة الموعد الواحد بالدقائق: موعدان يتضاربان إذا كان الفرق بينهما أقل منها (من الإعدادات)</summary>
        public static int SlotMinutes => Utils.AppointmentSettings.SlotMinutes;

        /// <summary>ساعات الدوام المعروضة في قائمة اختيار الساعة (من الإعدادات)</summary>
        public static TimeSpan DayStart => Utils.AppointmentSettings.DayStart;
        public static TimeSpan DayEnd => Utils.AppointmentSettings.DayEnd;

        public static bool TryParse(string? text, out DateTime date)
        {
            string value = text?.Trim() ?? "";
            if (DateTime.TryParseExact(value, Formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out date)
                || DateTime.TryParse(value, out date))
            {
                // الساعة تُحفظ بالدقائق فقط
                date = date.Date + new TimeSpan(date.Hour, date.Minute, 0);
                return true;
            }
            return false;
        }

        public static DateTime? Parse(string? text) => TryParse(text, out var d) ? d : null;

        /// <summary>yyyy/MM/dd، أو yyyy/MM/dd HH:mm إذا حُددت ساعة</summary>
        public static string? Format(DateTime? date) =>
            date is not DateTime d ? null
            : HasTime(d) ? d.ToString("yyyy/MM/dd HH:mm", CultureInfo.InvariantCulture)
            : d.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture);

        public static bool HasTime(DateTime date) => date.TimeOfDay != TimeSpan.Zero;

        public static string FormatTime(TimeSpan time) => $"{time.Hours:00}:{time.Minutes:00}";

        /// <summary>
        /// مواعيد المرضى الآخرين المحددة بساعة في هذا اليوم (المواعيد بدون ساعة لا تتضارب مع شيء)
        /// </summary>
        public static List<(DateTime When, string Name)> GetBookings(DateTime day, int excludePatientId)
        {
            var result = new List<(DateTime When, string Name)>();
            try
            {
                string prefix = day.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture);
                using var context = App.ServiceProvider.GetRequiredService<ClinicContext>();
                var rows = context.Infos
                    .Where(i => i.Id != excludePatientId && i.NextVisit != null && i.NextVisit.StartsWith(prefix))
                    .Select(i => new { i.Fname, i.Midname, i.Lastname, i.NextVisit })
                    .ToList();
                foreach (var r in rows)
                {
                    if (TryParse(r.NextVisit, out var when) && when.Date == day.Date && HasTime(when))
                        result.Add((when, $"{r.Fname} {r.Midname} {r.Lastname}".Trim()));
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"GetBookings failed: {ex.Message}");
            }
            return result;
        }

        /// <summary>اسم المريض الذي يتضارب موعده مع هذا الوقت، أو null إذا كان الوقت متاحاً</summary>
        public static string? FindConflict(DateTime when, int excludePatientId)
        {
            if (!HasTime(when)) return null;
            foreach (var b in GetBookings(when.Date, excludePatientId))
                if (Math.Abs((b.When - when).TotalMinutes) < SlotMinutes)
                    return b.Name;
            return null;
        }

        /// <summary>
        /// يحفظ الموعد القادم للمريض فوراً (null = إلغاء الموعد) ويحدّث الكائن الممرَّر إن وُجد
        /// </summary>
        public static void Save(int patientId, DateTime? date, Info? patient = null)
        {
            string? value = Format(date);
            using (var context = App.ServiceProvider.GetRequiredService<ClinicContext>())
            {
                var dbPatient = context.Infos.FirstOrDefault(i => i.Id == patientId);
                if (dbPatient == null) return;
                dbPatient.NextVisit = value;
                context.SaveChanges();
            }
            if (patient != null) patient.NextVisit = value;
            Saved?.Invoke(patientId, value);
        }

        /// <summary>يُطلق بعد حفظ موعد (رقم المريض، القيمة الجديدة) لتحديث "الزيارات القادمة" فوراً</summary>
        public static event Action<int, string?>? Saved;

        /// <summary>وصف قصير للموعد نسبةً إلى اليوم: اليوم / غداً / بعد 5 أيام / فات منذ 3 أيام</summary>
        public static string Relative(DateTime? date)
        {
            if (date is not DateTime d) return "";
            int days = (d.Date - DateTime.Today).Days;
            string text = days switch
            {
                0 => "اليوم",
                1 => "غداً",
                > 1 => $"بعد {days} يوم",
                _ => $"فات منذ {-days} يوم"
            };
            return Localization.Loc.T(text);
        }
    }
}
