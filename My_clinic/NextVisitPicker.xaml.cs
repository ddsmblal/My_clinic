using System;
using System.Collections.Generic;
using System.Linq;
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
        private bool _filling;
        private TimeSpan? _time;

        /// <summary>رقم المريض صاحب الموعد: يُستثنى موعده الحالي عند فحص التضارب</summary>
        public int PatientId { get; set; }

        /// <summary>يُطلق عند تغيير المستخدم للتاريخ (وليس عند التعيين من الكود)</summary>
        public event EventHandler? DateChanged;

        public NextVisitPicker()
        {
            InitializeComponent();
            UpdateRelative();
        }

        /// <summary>التاريخ مع الساعة إن اختيرت (الساعة 00:00 = بدون ساعة)</summary>
        public DateTime? SelectedDate
        {
            get => Picker.SelectedDate is DateTime d ? d.Date + (_time ?? TimeSpan.Zero) : null;
            set
            {
                _suppress = true;
                try
                {
                    Picker.SelectedDate = value?.Date;
                    // DatePicker لا يمسح نصه عند تعيين null، فيبقى التاريخ القديم مكتوباً
                    if (value == null) Picker.Text = "";
                    _time = value is DateTime v && NextVisitHelper.HasTime(v) ? v.TimeOfDay : null;
                    // بدون فحص الحجوزات هنا (تُقرأ عند فتح القائمة) حتى لا يُستعلم عند كل تعيين
                    FillTimes(false);
                }
                finally { _suppress = false; }
                UpdateRelative();
            }
        }

        /// <summary>
        /// يملأ قائمة الساعات: "بدون ساعة" ثم كل نصف ساعة ضمن الدوام.
        /// الأوقات القريبة (أقل من مدة الموعد) من موعد مريض آخر تظهر معطلة مع اسمه.
        /// </summary>
        internal static void FillTimeItems(ComboBox combo, DateTime? day, TimeSpan? current, int patientId, bool withBookings)
        {
            combo.Items.Clear();
            combo.IsEnabled = day != null;
            var none = new ComboBoxItem { Content = "بدون ساعة" };
            combo.Items.Add(none);
            ComboBoxItem selected = none;

            var bookings = withBookings && day is DateTime dd
                ? NextVisitHelper.GetBookings(dd, patientId)
                : new List<(DateTime When, string Name)>();

            var slots = new SortedSet<TimeSpan>();
            for (var t = NextVisitHelper.DayStart; t < NextVisitHelper.DayEnd; t += TimeSpan.FromMinutes(NextVisitHelper.SlotMinutes))
                slots.Add(t);
            if (current is TimeSpan c) slots.Add(c);   // موعد محفوظ خارج الشبكة (مثلاً 10:15)

            foreach (var t in slots)
            {
                string text = NextVisitHelper.FormatTime(t);
                var item = new ComboBoxItem { Content = text, Tag = t };
                var booked = bookings.FirstOrDefault(b => Math.Abs((b.When.TimeOfDay - t).TotalMinutes) < NextVisitHelper.SlotMinutes);
                if (booked.Name != null)
                {
                    item.Content = $"{text}  ⛔ {booked.Name}";
                    item.IsEnabled = false;
                    item.Foreground = new SolidColorBrush(Color.FromRgb(0xB9, 0x1C, 0x1C));
                    item.ToolTip = Localization.Loc.T($"محجوز للمريض {booked.Name} الساعة {NextVisitHelper.FormatTime(booked.When.TimeOfDay)}");
                    ToolTipService.SetShowOnDisabled(item, true);
                }
                combo.Items.Add(item);
                if (current == t) selected = item;
            }
            combo.SelectedItem = selected;
        }

        private void FillTimes(bool withBookings)
        {
            _filling = true;
            try { FillTimeItems(TimeCombo, Picker.SelectedDate?.Date, _time, PatientId, withBookings); }
            finally { _filling = false; }
        }

        /// <summary>عند فتح القائمة تُقرأ الحجوزات من قاعدة البيانات (قد تكون تغيرت من نافذة أخرى)</summary>
        private void TimeCombo_DropDownOpened(object? sender, EventArgs e) => FillTimes(true);

        private void TimeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_filling || Picker.SelectedDate is not DateTime day) return;
            var time = (TimeCombo.SelectedItem as ComboBoxItem)?.Tag as TimeSpan?;
            if (time == _time) return;

            if (time is TimeSpan t && NextVisitHelper.FindConflict(day.Date + t, PatientId) is string other)
            {
                ShowConflict(t, other);
                FillTimes(true);   // إرجاع الاختيار السابق
                return;
            }
            _time = time;
            UpdateRelative();
            if (!_suppress) DateChanged?.Invoke(this, EventArgs.Empty);
        }

        private static void ShowConflict(TimeSpan time, string other)
        {
            MessageBox.Show(
                $"الساعة {NextVisitHelper.FormatTime(time)} محجوزة في هذا اليوم للمريض {other}.\nاختر ساعة أخرى.",
                "موعد محجوز", MessageBoxButton.OK, MessageBoxImage.Warning);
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
            if (!_suppress)
            {
                // تغيير اليوم مع بقاء الساعة: إن كانت محجوزة في اليوم الجديد تُلغى الساعة
                if (Picker.SelectedDate is not DateTime day) _time = null;
                else if (_time is TimeSpan t && NextVisitHelper.FindConflict(day.Date + t, PatientId) is string other)
                {
                    ShowConflict(t, other);
                    _time = null;
                }
                FillTimes(false);
            }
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
