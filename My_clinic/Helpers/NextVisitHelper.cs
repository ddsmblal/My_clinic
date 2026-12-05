using System;
using System.Globalization;
using System.Linq;
using Microsoft.Extensions.DependencyInjection;
using My_clinic.Models;

namespace My_clinic.Helpers
{
    /// <summary>
    /// قراءة وحفظ "الزيارة القادمة" للمريض (العمود info.next_visit بصيغة yyyy/MM/dd)
    /// </summary>
    public static class NextVisitHelper
    {
        private static readonly string[] Formats =
            { "yyyy/MM/dd", "yyyy/M/d", "yyyy-MM-dd", "yyyy-M-d", "dd/MM/yyyy", "d/M/yyyy" };

        public static bool TryParse(string? text, out DateTime date)
        {
            string value = text?.Trim() ?? "";
            if (DateTime.TryParseExact(value, Formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out date)
                || DateTime.TryParse(value, out date))
            {
                date = date.Date;
                return true;
            }
            return false;
        }

        public static DateTime? Parse(string? text) => TryParse(text, out var d) ? d : null;

        public static string? Format(DateTime? date) =>
            date?.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture);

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
