using System;
using System.Windows;

namespace My_clinic.Utils
{
    /// <summary>
    /// ضمان أن النافذة لا تتجاوز مساحة الشاشة المتاحة (بدون شريط المهام)،
    /// حتى يبقى شريط العنوان وزر الإغلاق والأزرار السفلية ظاهرة على الشاشات الصغيرة.
    /// </summary>
    public static class WindowSizing
    {
        public static void FitToScreen(Window window, double margin = 16)
        {
            var area = SystemParameters.WorkArea;
            window.MaxWidth = Math.Max(400, area.Width - margin);
            window.MaxHeight = Math.Max(300, area.Height - margin);
            if (!double.IsNaN(window.Width) && window.Width > window.MaxWidth) window.Width = window.MaxWidth;
            if (!double.IsNaN(window.Height) && window.Height > window.MaxHeight) window.Height = window.MaxHeight;

            // بعد الظهور: إن خرجت النافذة عن الشاشة نعيدها إلى داخلها
            window.Loaded += (_, __) =>
            {
                if (window.WindowState != WindowState.Normal) return;
                if (window.Top < area.Top) window.Top = area.Top;
                if (window.Left < area.Left) window.Left = area.Left;
                if (window.Top + window.ActualHeight > area.Bottom) window.Top = Math.Max(area.Top, area.Bottom - window.ActualHeight);
                if (window.Left + window.ActualWidth > area.Right) window.Left = Math.Max(area.Left, area.Right - window.ActualWidth);
            };
        }
    }
}
