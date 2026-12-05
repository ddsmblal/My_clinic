using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace My_clinic
{
    /// <summary>
    /// اختيار تاريخ الجلسة وساعتها. القيمة المخزنة بصيغة "yyyy/MM/dd HH:mm"
    /// أو "yyyy/MM/dd" إذا تُركت الساعة فارغة.
    /// </summary>
    public partial class SessionDatePicker : UserControl
    {
        public SessionDatePicker()
        {
            InitializeComponent();
            SetNow();
        }

        public bool HasDate => Picker.SelectedDate != null;

        /// <summary>تاريخ وساعة الآن</summary>
        public void SetNow()
        {
            Picker.SelectedDate = DateTime.Today;
            TimeBox.Text = DateTime.Now.ToString("HH:mm", CultureInfo.InvariantCulture);
        }

        private void Now_Click(object sender, RoutedEventArgs e) => SetNow();

        /// <summary>تعبئة الحقلين من قيمة مخزنة ("2026/12/01 14:30" أو "2026-12-01" ...)</summary>
        public void SetStamp(string? stamp)
        {
            string text = stamp?.Trim() ?? "";
            if (DateTime.TryParse(text, out var value))
            {
                Picker.SelectedDate = value.Date;
                TimeBox.Text = text.Contains(':') ? value.ToString("HH:mm", CultureInfo.InvariantCulture) : "";
            }
            else
            {
                Picker.SelectedDate = null;
                TimeBox.Text = "";
            }
        }

        /// <summary>
        /// قراءة القيمة للحفظ. يعيد false مع رسالة إذا لم يُختر تاريخ أو كانت الساعة غير صحيحة.
        /// </summary>
        public bool TryGetStamp(out string stamp)
        {
            stamp = "";
            if (Picker.SelectedDate is not DateTime date)
            {
                MessageBox.Show("يرجى اختيار تاريخ الجلسة.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                Picker.Focus();
                return false;
            }

            string dateText = date.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture);

            // الساعة: HH:mm (تُقبل أيضاً 9:5 أو 930 أو 14.30)، وفارغة = تاريخ بدون ساعة
            string timeText = TimeBox.Text.Trim().Replace('.', ':').Replace('،', ':');
            if (timeText.Length == 0)
            {
                stamp = dateText;
                return true;
            }
            if (timeText.Length is 3 or 4 && !timeText.Contains(':'))
                timeText = timeText.Insert(timeText.Length - 2, ":");
            if (!TimeSpan.TryParseExact(timeText, new[] { @"h\:m", @"hh\:mm", @"h\:mm", @"hh\:m" },
                    CultureInfo.InvariantCulture, out var time) || time.TotalHours >= 24)
            {
                MessageBox.Show("يرجى إدخال الساعة بصيغة 24 ساعة، مثل 09:30 أو 14:30.", "تنبيه",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                TimeBox.Focus();
                TimeBox.SelectAll();
                return false;
            }

            stamp = (date.Date + time).ToString("yyyy/MM/dd HH:mm", CultureInfo.InvariantCulture);
            return true;
        }
    }
}
