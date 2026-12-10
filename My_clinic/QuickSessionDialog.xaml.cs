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

        /// <summary>الموعد القادم المختار (null = بلا موعد)</summary>
        public DateTime? NextVisit { get; private set; }

        /// <summary>هل غيّر المستخدم الموعد القادم عن قيمته الأصلية</summary>
        public bool NextVisitChanged { get; private set; }

        private readonly DateTime? _originalNextVisit;

        /// <summary>عدة أسنان: السن الذي تُسجل عليه الدفعة (null = سن واحد، أي السن نفسه)</summary>
        public int? PaidTooth { get; private set; }

        /// <summary>
        /// جلسة عمل واحدة لعدة أسنان: تُضاف جلسة لكل سن، والدفعة على سن واحد فقط يختاره المستخدم
        /// </summary>
        public QuickSessionDialog(IReadOnlyList<int> teeth, int clickedTooth, int cycle,
                                  IEnumerable<string> requiredTreatments, decimal teethBalance,
                                  DateTime? nextVisit = null)
            : this(clickedTooth, cycle, requiredTreatments, isFinished: false, toothBalance: null, nextVisit)
        {
            string list = string.Join("، ", teeth);
            TitleText.Text = $"✔️ إنجاز مرحلة عمل للأسنان {list}";

            string info = $"ستُضاف جلسة لكل سن ({teeth.Count} جلسات) في الدورة رقم {cycle}";
            if (teethBalance > 0)
                info += $"\nباقي الحساب على هذه الأسنان: {teethBalance:N0}";
            InfoText.Text = info;

            EndStageCheck.Content = "✅ انتهت معالجة هذه الأسنان (end stage)";
            EndStageCheck.Visibility = Visibility.Visible;
            UnfinishButton.Visibility = Visibility.Collapsed;

            PayToothCombo.ItemsSource = teeth;
            PayToothCombo.SelectedItem = teeth.Contains(clickedTooth) ? clickedTooth : teeth[0];
            PayToothPanel.Visibility = Visibility.Visible;
        }

        /// <summary>رقم المريض: يُستثنى موعده الحالي عند فحص تضارب ساعة الموعد القادم</summary>
        public int PatientId
        {
            get => NextVisitBox.PatientId;
            set => NextVisitBox.PatientId = value;
        }

        /// <summary>اختار المستخدم إلغاء إنهاء معالجة السن بدل إضافة جلسة</summary>
        public bool UnfinishRequested { get; private set; }

        /// <param name="requiredTreatments">المعالجات المقترحة لهذا السن في الدورة (اقتراحات لاسم المرحلة)</param>
        /// <param name="toothBalance">باقي الحساب على السن (null = غير معروف)</param>
        public QuickSessionDialog(int toothNumber, int cycle, IEnumerable<string> requiredTreatments,
                                  bool isFinished, decimal? toothBalance, DateTime? nextVisit = null)
        {
            InitializeComponent();
            _originalNextVisit = nextVisit;
            NextVisitBox.SelectedDate = _originalNextVisit;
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
            if (PayToothPanel.Visibility == Visibility.Visible)
                PaidTooth = PayToothCombo.SelectedItem as int?;
            NextVisitBox.CommitText();
            NextVisit = NextVisitBox.SelectedDate;
            NextVisitChanged = NextVisit != _originalNextVisit;
            DialogResult = true;
        }

        private void Unfinish_Click(object sender, RoutedEventArgs e)
        {
            UnfinishRequested = true;
            DialogResult = true;
        }
    }
}
