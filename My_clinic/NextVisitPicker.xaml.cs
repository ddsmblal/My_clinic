using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using My_clinic.Helpers;

namespace My_clinic
{
    /// <summary>
    /// أداة اختيار الموعد القادم، تُستخدم في رأس صفحة المريض وفي نافذة إنجاز مرحلة عمل
    /// </summary>
    public partial class NextVisitPicker : UserControl
    {
        private bool _suppress;

        /// <summary>يُطلق عند تغيير المستخدم للتاريخ (وليس عند التعيين من الكود)</summary>
        public event EventHandler? DateChanged;

        public NextVisitPicker()
        {
            InitializeComponent();
            UpdateRelative();
        }

        public DateTime? SelectedDate
        {
            get => Picker.SelectedDate?.Date;
            set
            {
                _suppress = true;
                try
                {
                    Picker.SelectedDate = value?.Date;
                    // DatePicker لا يمسح نصه عند تعيين null، فيبقى التاريخ القديم مكتوباً
                    if (value == null) Picker.Text = "";
                }
                finally { _suppress = false; }
                UpdateRelative();
            }
        }

        /// <summary>
        /// DatePicker لا يعتمد التاريخ المكتوب يدوياً إلا عند Enter أو مغادرة الحقل.
        /// تُستدعى قبل الحفظ وعند إغلاق النافذة حتى لا يضيع تاريخ مكتوب لم يُعتمد بعد.
        /// </summary>
        public void CommitText()
        {
            // فقط إذا كان المستخدم يكتب في الحقل الآن؛ وإلا قد يكون النص قديماً فيُعيد موعداً أُلغي
            if (!Picker.IsKeyboardFocusWithin) return;

            string text = Picker.Text?.Trim() ?? "";
            if (text.Length == 0)
            {
                if (Picker.SelectedDate != null) Picker.SelectedDate = null;
                return;
            }
            if (NextVisitHelper.TryParse(text, out var date) && date != Picker.SelectedDate?.Date)
                Picker.SelectedDate = date;
        }

        private void Picker_SelectedDateChanged(object? sender, SelectionChangedEventArgs e)
        {
            UpdateRelative();
            if (!_suppress) DateChanged?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>الأزرار السريعة تُحسب من اليوم</summary>
        private void Quick_Click(object sender, RoutedEventArgs e)
        {
            var today = DateTime.Today;
            string? tag = (sender as FrameworkElement)?.Tag as string;
            Picker.SelectedDate = tag switch
            {
                "month" => today.AddMonths(1),
                string s when int.TryParse(s, out int days) => today.AddDays(days),
                _ => today
            };
        }

        private void Clear_Click(object sender, RoutedEventArgs e)
        {
            Picker.SelectedDate = null;
            Picker.Text = "";
        }

        private void UpdateRelative()
        {
            var date = Picker.SelectedDate;
            RelativeText.Text = NextVisitHelper.Relative(date);
            RelativeText.Foreground = date is DateTime d && d.Date < DateTime.Today
                ? new SolidColorBrush(Color.FromRgb(0xB9, 0x1C, 0x1C))   // موعد فات
                : new SolidColorBrush(Color.FromRgb(0x05, 0x96, 0x69));  // موعد قادم
            ClearButton.Visibility = date == null ? Visibility.Collapsed : Visibility.Visible;
        }
    }
}
