using System;
using System.Globalization;
using System.IO;

namespace My_clinic.Utils
{
    /// <summary>
    /// إعدادات المواعيد: مدة الموعد (تحدد التضارب وخطوة قائمة الساعات) وساعات الدوام.
    /// تُحفظ في C:\ProgramData\MyClinic\appointments.txt بأسطر key=value
    /// (slot=30 / start=08:00 / end=22:00) وتُعدَّل من الإعدادات ← «🕒 إعدادات المواعيد»
    /// </summary>
    public static class AppointmentSettings
    {
        public const int DefaultSlotMinutes = 30;
        public static readonly TimeSpan DefaultStart = TimeSpan.FromHours(8);
        public static readonly TimeSpan DefaultEnd = TimeSpan.FromHours(22);

        private static string SettingsFile => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "MyClinic", "appointments.txt");

        private static bool _loaded;
        private static int _slot = DefaultSlotMinutes;
        private static TimeSpan _start = DefaultStart;
        private static TimeSpan _end = DefaultEnd;

        public static int SlotMinutes { get { Load(); return _slot; } }
        public static TimeSpan DayStart { get { Load(); return _start; } }
        public static TimeSpan DayEnd { get { Load(); return _end; } }

        private static void Load()
        {
            if (_loaded) return;
            _loaded = true;
            try
            {
                if (!File.Exists(SettingsFile)) return;
                int slot = _slot; TimeSpan start = _start, end = _end;
                foreach (var raw in File.ReadAllLines(SettingsFile))
                {
                    var parts = raw.Split('=', 2);
                    if (parts.Length != 2) continue;
                    string key = parts[0].Trim().ToLowerInvariant(), value = parts[1].Trim();
                    if (key == "slot" && int.TryParse(value, out int s)) slot = s;
                    else if (key == "start" && TryParseTime(value, out var st)) start = st;
                    else if (key == "end" && TryParseTime(value, out var en)) end = en;
                }
                if (IsValid(slot, start, end)) { _slot = slot; _start = start; _end = end; }
            }
            catch { }
        }

        public static bool IsValid(int slot, TimeSpan start, TimeSpan end) =>
            slot >= 5 && slot <= 240 && start >= TimeSpan.Zero && end <= TimeSpan.FromHours(24) && end > start;

        public static bool TryParseTime(string text, out TimeSpan time) =>
            TimeSpan.TryParseExact(text.Trim(), new[] { @"hh\:mm", @"h\:mm" }, CultureInfo.InvariantCulture, out time)
            || (text.Trim() == "24:00" && (time = TimeSpan.FromHours(24)) > TimeSpan.Zero);

        /// <summary>يحفظ الإعدادات (يرمي استثناء إذا تعذرت الكتابة)</summary>
        public static void Save(int slot, TimeSpan start, TimeSpan end)
        {
            if (!IsValid(slot, start, end)) throw new ArgumentException("invalid appointment settings");
            Directory.CreateDirectory(Path.GetDirectoryName(SettingsFile)!);
            File.WriteAllText(SettingsFile,
                $"slot={slot}\nstart={Format(start)}\nend={Format(end)}\n");
            _slot = slot; _start = start; _end = end; _loaded = true;
        }

        public static string Format(TimeSpan t) => $"{(int)t.TotalHours:00}:{t.Minutes:00}";
    }
}
