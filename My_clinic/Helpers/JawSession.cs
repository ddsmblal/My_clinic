using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows.Data;

namespace My_clinic.Helpers
{
    /// <summary>
    /// جلسات على فك كامل (تقويم، إعادة تأهيل فموي): عمود current_treat.tooth_number رقمي،
    /// فتُحفظ الجلسة بالرمز 100 = الفكين، 101 = فك علوي، 102 = فك سفلي
    /// (نفس الرموز المستخدمة عند إضافة معالجات الفك). المعالجة نفسها تبقى في Treatment.Tooth
    /// بالاسم ("الفكين" / "فك علوي" / "فك سفلي").
    /// </summary>
    public static class JawSession
    {
        public const int Both = 100, Upper = 101, Lower = 102;

        public static readonly IReadOnlyDictionary<int, string> Names = new Dictionary<int, string>
        {
            [Both] = "الفكين",
            [Upper] = "فك علوي",
            [Lower] = "فك سفلي"
        };

        public static readonly int[] UpperTeeth = { 11, 12, 13, 14, 15, 16, 17, 18, 21, 22, 23, 24, 25, 26, 27, 28, 51, 52, 53, 54, 55, 61, 62, 63, 64, 65 };
        public static readonly int[] LowerTeeth = { 31, 32, 33, 34, 35, 36, 37, 38, 41, 42, 43, 44, 45, 46, 47, 48, 71, 72, 73, 74, 75, 81, 82, 83, 84, 85 };

        public static bool IsJaw(int? tooth) => tooth is >= Both and <= Lower;

        /// <summary>رمز الفك من اسمه المحفوظ في المعالجة ("فك علوي" ← 101)، وإلا null</summary>
        public static int? KeyOf(string? text)
        {
            string t = text?.Trim() ?? "";
            foreach (var kv in Names)
                if (t == kv.Value || t == Localization.Loc.T(kv.Value)) return kv.Key;
            return null;
        }

        /// <summary>أسنان الفك (للتلميحات في خريطة الأسنان)</summary>
        public static IEnumerable<int> Teeth(int key) =>
            (key is Both or Upper ? UpperTeeth : Array.Empty<int>())
            .Concat(key is Both or Lower ? LowerTeeth : Array.Empty<int>());

        /// <summary>هل يشمل هذا الفك السن؟</summary>
        public static bool Covers(int key, int tooth) => Teeth(key).Contains(tooth);

        /// <summary>نص عمود السن في القوائم والتقارير: رقم السن، أو اسم الفك، أو "" لجلسة بدون سن</summary>
        public static string Label(int? tooth) =>
            tooth is int n ? (Names.TryGetValue(n, out var jaw) ? Localization.Loc.T(jaw) : n.ToString()) : "";

        /// <summary>
        /// قراءة ما يكتبه المستخدم في حقل سن الجلسة: رقم سن، أو اسم فك (الفكين / فك علوي / فك سفلي)
        /// </summary>
        public static bool TryParse(string? text, out int value)
        {
            if (KeyOf(text) is int key) { value = key; return true; }
            return int.TryParse(text?.Trim(), out value);
        }
    }

    /// <summary>عرض سن الجلسة في القائمة: "🦷 السن 16" أو "😁 الفكين" أو "🦷 بدون سن"</summary>
    public class SessionToothLabelConverter : IValueConverter
    {
        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            int? tooth = value as int?;
            if (tooth == null) return Localization.Loc.T("🦷 بدون سن");
            return JawSession.IsJaw(tooth)
                ? "😁 " + JawSession.Label(tooth)
                : Localization.Loc.T($"🦷 السن {tooth}");
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
            Binding.DoNothing;
    }
}
