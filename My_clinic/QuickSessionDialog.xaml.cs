using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;

namespace My_clinic
{
    /// <summary>
    /// نافذة صغيرة لتسجيل إنجاز مرحلة عمل (جلسة) مع دفعة لسن محدد مباشرة من خريطة الأسنان (بالزر الأيسر)
    /// </summary>
    public partial class QuickSessionDialog : Window
    {
        public string SessionName { get; private set; } = "";
        public int? PaidAmount { get; private set; }
        public string TreatDate { get; private set; } = "";
        public bool IsEndStage { get; private set; }

        /// <summary>اختار المستخدم إلغاء إنهاء معالجة السن بدل إضافة جلسة</summary>
        public bool UnfinishRequested { get; private set; }

        /// <param name="requiredTreatments">المعالجات المقترحة لهذا السن في الدورة (اقتراحات لاسم المرحلة)</param>
        /// <param name="toothBalance">باقي الحساب على السن (null = غير معروف)</param>
        public QuickSessionDialog(int toothNumber, int cycle, IEnumerable<string> requiredTreatments,
                                  bool isFinished, decimal? toothBalance)
        {
            InitializeComponent();
            TitleText.Text = $"✔️ إنجاز مرحلة عمل للسن {toothNumber}";

            string info = $"ستُضاف الجلسة إلى الدورة رقم {cycle}";
            if (toothBalance is decimal b && b > 0)
                info += $"\nباقي الحساب على هذا السن: {b:N0}";
            if (isFinished)
                info += "\n✅ معالجة هذا السن منتهية (end stage)";
            InfoText.Text = info;

            var names = requiredTreatments
                .Select(n => PatientDetailsWindow.RemoveEndStage(n))
                .Where(n => !string.IsNullOrWhiteSpace(n))
                .Distinct()
                .ToList();
            StageCombo.ItemsSource = names;
            if (names.Count == 1) StageCombo.SelectedIndex = 0;

            DatePickerBox.SelectedDate = DateTime.Today;
            TimeBox.Text = DateTime.Now.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);

            // السن المنتهي: لا داعي لخانة الإنهاء، ونعرض زر إلغاء الإنهاء
            if (isFinished)
            {
                EndStageCheck.Visibility = Visibility.Collapsed;
                UnfinishButton.Visibility = Visibility.Visible;
            }

            Loaded += (_, __) =>
            {
                if (names.Count == 1) { PaidBox.Focus(); }
                else StageCombo.Focus();
            };
        }

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            string name = StageCombo.Text?.Trim() ?? "";
            string paidText = PaidBox.Text.Trim().Replace(",", "");

            int? paid = null;
            if (paidText.Length > 0)
            {
                if (!int.TryParse(paidText, out int p) || p < 0)
                {
                    MessageBox.Show("يرجى إدخال مبلغ دفعة صحيح (رقم صحيح بدون كسور).", "تنبيه",
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                    PaidBox.Focus();
                    PaidBox.SelectAll();
                    return;
                }
                paid = p;
            }

            if (string.IsNullOrWhiteSpace(name) && paid == null && EndStageCheck.IsChecked != true)
            {
                MessageBox.Show("يرجى كتابة اسم المرحلة المنجزة أو إدخال دفعة.", "تنبيه",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                StageCombo.Focus();
                return;
            }

            // الساعة: HH:mm (تُقبل أيضاً 9:5 أو 930 أو 14.30)
            string timeText = TimeBox.Text.Trim().Replace('.', ':').Replace('،', ':');
            if (timeText.Length is 3 or 4 && !timeText.Contains(':'))
                timeText = timeText.Insert(timeText.Length - 2, ":");
            if (!TimeSpan.TryParseExact(timeText, new[] { @"h\:m", @"hh\:mm", @"h\:mm", @"hh\:m" },
                    System.Globalization.CultureInfo.InvariantCulture, out var time) || time.TotalHours >= 24)
            {
                MessageBox.Show("يرجى إدخال الساعة بصيغة 24 ساعة، مثل 09:30 أو 14:30.", "تنبيه",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                TimeBox.Focus();
                TimeBox.SelectAll();
                return;
            }

            if (string.IsNullOrWhiteSpace(name)) name = "جلسة";

            SessionName = name;
            PaidAmount = paid;
            TreatDate = ((DatePickerBox.SelectedDate ?? DateTime.Today).Date + time)
                .ToString("yyyy/MM/dd HH:mm", System.Globalization.CultureInfo.InvariantCulture);
            IsEndStage = EndStageCheck.IsChecked == true;
            DialogResult = true;
        }

        private void Unfinish_Click(object sender, RoutedEventArgs e)
        {
            UnfinishRequested = true;
            DialogResult = true;
        }
    }
}
