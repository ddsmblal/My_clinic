using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;

namespace My_clinic
{
    public class ToothToBrushConverter : IValueConverter
    {
        // خريطة ألوان ثابتة لكل سن (FDI 11..48) لضمان عدم التكرار
        // رتّبتها بحيث تغطي الدائرة اللونية بتباعد متساوٍ تقريبًا.
        private static readonly Dictionary<string, SolidColorBrush> FixedMap = BuildFixedMap();

        public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        {
            if (value == null) return DefaultBrush;

            var key = value.ToString().Trim();

            // جرّب المطابقة المباشرة
            if (FixedMap.TryGetValue(key, out var brush))
                return brush;

            // إن كانت قيمة رقمية (int) مثل 26 بدون بادئة صفر
            if (int.TryParse(key, out var n))
            {
                if (FixedMap.TryGetValue(n.ToString(), out brush))
                    return brush;
            }

            // fallback: لون لطيف لكن غير ضمن الجدول
            return DefaultBrush;
        }

        public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
            => throw new NotImplementedException();

        private static readonly SolidColorBrush DefaultBrush =
            new SolidColorBrush(Color.FromRgb(200, 200, 200));

        private static Dictionary<string, SolidColorBrush> BuildFixedMap()
        {
            // ترتيب أسنان دائم (FDI): 11..18, 21..28, 31..38, 41..48
            var teeth = new List<string>();
            for (int t = 11; t <= 18; t++) teeth.Add(t.ToString());
            for (int t = 21; t <= 28; t++) teeth.Add(t.ToString());
            for (int t = 31; t <= 38; t++) teeth.Add(t.ToString());
            for (int t = 41; t <= 48; t++) teeth.Add(t.ToString());

            // 32 لونًا متباعدين: hue = i * (360/32)
            // ثبات التشبع/الإضاءة ليظهر النص الأبيض بوضوح.
            double sat = 0.60;
            double lig = 0.50;

            var map = new Dictionary<string, SolidColorBrush>(StringComparer.Ordinal);
            for (int i = 0; i < teeth.Count; i++)
            {
                double hue = (i * (360.0 / teeth.Count)) % 360.0;
                var color = FromHsl(hue, sat, lig);
                map[teeth[i]] = new SolidColorBrush(color);
            }

            return map;
        }

        // ===== HSL helpers =====
        private static Color FromHsl(double h, double s, double l)
        {
            h /= 360.0;
            double r, g, b;

            if (s == 0) { r = g = b = l; }
            else
            {
                double q = l < 0.5 ? l * (1 + s) : (l + s - l * s);
                double p = 2 * l - q;
                r = Hue2Rgb(p, q, h + 1.0 / 3.0);
                g = Hue2Rgb(p, q, h);
                b = Hue2Rgb(p, q, h - 1.0 / 3.0);
            }

            return Color.FromRgb((byte)(r * 255), (byte)(g * 255), (byte)(b * 255));
        }

        private static double Hue2Rgb(double p, double q, double t)
        {
            if (t < 0) t += 1;
            if (t > 1) t -= 1;
            if (t < 1.0 / 6.0) return p + (q - p) * 6 * t;
            if (t < 1.0 / 2.0) return q;
            if (t < 2.0 / 3.0) return p + (q - p) * (2.0 / 3.0 - t) * 6;
            return p;
        }
    }
}
