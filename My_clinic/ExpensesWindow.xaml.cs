using Microsoft.Extensions.DependencyInjection;
using My_clinic.Helpers;
using My_clinic.Localization;
using My_clinic.Models;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace My_clinic
{
    /// <summary>
    /// مصاريف العيادة (مواد، مخبر، إيجار...) والمردود الصافي لفترة:
    /// المردود الصافي = المقبوض فعلياً من المرضى (current_treat.paid_amount) − المصروفات في الفترة نفسها.
    /// </summary>
    public partial class ExpensesWindow : Window
    {
        private sealed record ExpenseRow(int Id, string Date, string Category, string Description,
                                         string PatientName, decimal Amount)
        {
            public string AmountText => Amount.ToString("N0");
        }

        /// <summary>دفعة واحدة في تبويب «المقبوضات في الفترة»</summary>
        /// <summary>مريض مدين في تبويب «المرضى المدينون»</summary>
        private sealed record DebtRow(int PatientId, string PatientName, string Phone, decimal Due, decimal Paid)
        {
            public decimal Balance => Due - Paid;
            public string DueText => Due.ToString("N0");
            public string PaidText => Paid.ToString("N0");
            public string BalanceText => Balance.ToString("N0");
        }

        private sealed record IncomeRow(int PatientId, string Date, string PatientName, string Tooth,
                                        string Treatment, int? Cycle, decimal Amount)
        {
            public string AmountText => Amount.ToString("N0");
        }

        private sealed record ChartRow(string Label, string Display, double Magnitude, double Maximum,
                                       Visibility BarVisibility);

        /// <summary>رقم المصروف الجاري تعديله، أو null عند إضافة مصروف جديد</summary>
        private int? _editingId;

        public ExpensesWindow()
        {
            InitializeComponent();

            CategoryCombo.ItemsSource = ExpenseSchemaHelper.Categories;
            CategoryCombo.SelectedIndex = 0;
            ExpenseDatePicker.SelectedDate = DateTime.Today;

            var today = DateTime.Today;
            StartDate.SelectedDate = new DateTime(today.Year, today.Month, 1);
            EndDate.SelectedDate = today;

            // بعد استعادة نسخة احتياطية قديمة قد لا يكون الجدول موجوداً
            using (var context = App.ServiceProvider.GetRequiredService<ClinicContext>())
                ExpenseSchemaHelper.EnsureExpensesTable(context);

            Loaded += (_, _) => Refresh();
        }

        #region الفترة

        private void Refresh_Click(object sender, RoutedEventArgs e) => Refresh();

        private void ThisMonth_Click(object sender, RoutedEventArgs e)
        {
            var today = DateTime.Today;
            SetPeriod(new DateTime(today.Year, today.Month, 1), today);
        }

        private void LastMonth_Click(object sender, RoutedEventArgs e)
        {
            var first = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1).AddMonths(-1);
            SetPeriod(first, first.AddMonths(1).AddDays(-1));
        }

        private void ThisYear_Click(object sender, RoutedEventArgs e) =>
            SetPeriod(new DateTime(DateTime.Today.Year, 1, 1), DateTime.Today);

        private void SetPeriod(DateTime start, DateTime end)
        {
            StartDate.SelectedDate = start;
            EndDate.SelectedDate = end;
            Refresh();
        }

        /// <summary>المقارنة باليوم فقط، لأن تواريخ الجلسات تحمل الساعة أيضاً</summary>
        private static bool InRange(string? text, DateTime start, DateTime end) =>
            DateTime.TryParse(text, out var date) && date.Date >= start.Date && date.Date <= end.Date;

        private void Refresh()
        {
            if (StartDate.SelectedDate is not DateTime start || EndDate.SelectedDate is not DateTime end)
            {
                MessageBox.Show("يرجى تحديد تاريخ البداية والنهاية.");
                return;
            }
            if (start > end)
            {
                MessageBox.Show("تاريخ البداية بعد تاريخ النهاية.");
                return;
            }

            try
            {
                using var context = App.ServiceProvider.GetRequiredService<ClinicContext>();

                // المقبوضات: الدفعات المسجلة في جلسات العلاج ضمن الفترة
                var payments = context.CurrentTreats
                    .Where(c => c.TreatDate != null && c.PaidAmount != null && c.PaidAmount != 0)
                    .Select(c => new { c.Id, c.Pid, c.TreatDate, c.ToothNumber, c.CurrentTreat1, c.Cycle, c.PaidAmount })
                    .ToList()
                    .Where(c => InRange(c.TreatDate, start, end))
                    .ToList();
                decimal income = payments.Sum(p => (decimal)(p.PaidAmount ?? 0));

                var payers = PatientNames(context, payments.Select(p => p.Pid));
                IncomeGrid.ItemsSource = payments
                    .OrderByDescending(p => DateTime.TryParse(p.TreatDate, out var d) ? d : DateTime.MinValue)
                    .ThenByDescending(p => p.Id)
                    .Select(p => new IncomeRow(
                        p.Pid,
                        p.TreatDate!.Trim(),
                        payers.TryGetValue(p.Pid, out var n) ? n : $"#{p.Pid}",
                        p.ToothNumber is int t && t > 0 ? Helpers.JawSession.Label(t) : "",
                        p.CurrentTreat1?.Trim() ?? "",
                        p.Cycle,
                        p.PaidAmount ?? 0))
                    .ToList();
                IncomeTab.Header = Loc.T($"💵 المقبوضات — {payments.Count}");

                var expenses = context.Expenses.ToList()
                    .Where(x => InRange(x.ExpenseDate, start, end))
                    .OrderByDescending(x => DateTime.TryParse(x.ExpenseDate, out var d) ? d : DateTime.MinValue)
                    .ThenByDescending(x => x.Id)
                    .ToList();
                decimal spent = expenses.Sum(x => x.Amount);

                var names = PatientNames(context, expenses.Where(x => x.Pid.HasValue).Select(x => x.Pid!.Value));
                ExpensesGrid.ItemsSource = expenses.Select(x => new ExpenseRow(
                    x.Id, x.ExpenseDate, x.Category, x.Description ?? "",
                    x.Pid is int pid ? (names.TryGetValue(pid, out var n) ? n : $"#{pid}") : "",
                    x.Amount)).ToList();

                ShowCategories(expenses);
                LoadDebts(context);

                IncomeText.Text = Loc.T($"{income:N0} ل.س");
                IncomeCountText.Text = Loc.T($"{payments.Count} دفعة");
                ExpensesText.Text = Loc.T($"{spent:N0} ل.س");
                ExpensesCountText.Text = Loc.T($"{expenses.Count} مصروف");
                decimal net = income - spent;
                NetText.Text = Loc.T($"{net:N0} ل.س");
                NetText.Foreground = net >= 0
                    ? new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x15, 0x65, 0xC0))
                    : new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xC6, 0x28, 0x28));

                // الصافي مع الديون = قيمة المعالجات المنفذة في الفترة − المصروفات.
                // يُحسب فقط إذا بدأت الفترة بعد أول معالجة مؤرخة (المعالجات القديمة بلا تاريخ)
                var dated = DatedTreatments(context);
                DateTime? firstDated = dated.Count == 0 ? null : dated.Min(t => t.Date).Date;
                if (firstDated is DateTime fd && start.Date >= fd)
                {
                    decimal billed = dated.Where(t => t.Date.Date >= start.Date && t.Date.Date <= end.Date).Sum(t => t.Price);
                    NetWithDebtsText.Text = Loc.T($"مع الديون: {billed - spent:N0} ل.س");
                    NetWithDebtsText.ToolTip = string.Join("\n",
                        Loc.T("الصافي لو حُصّلت كل معالجات الفترة: قيمة المعالجات المنفذة − المصروفات"),
                        Loc.T($"قيمة المعالجات المنفذة: {billed:N0} ل.س"),
                        Loc.T($"ديون الفترة: {billed - income:N0} ل.س"));
                }
                else
                {
                    NetWithDebtsText.Text = firstDated is DateTime f
                        ? Loc.T($"مع الديون: متاح من {f:yyyy/MM/dd} فقط (المعالجات الأقدم بلا تاريخ)")
                        : Loc.T("مع الديون: لا توجد معالجات مؤرخة");
                }

                ListTab.Header = Loc.T($"🧾 المصروفات — {expenses.Count}");

                // البيانات تغيّرت (إضافة/حذف مصروف أو جلسة): تُعاد المقارنة عند الحاجة
                _monthTotals = null;
                if (DetailTabs.SelectedItem == CompareTab) LoadComparison();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"تعذر تحميل البيانات:\n{ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        #region التفاصيل

        private void IncomeCard_Click(object sender, System.Windows.Input.MouseButtonEventArgs e) =>
            DetailTabs.SelectedItem = IncomeTab;

        private void ExpensesCard_Click(object sender, System.Windows.Input.MouseButtonEventArgs e) =>
            DetailTabs.SelectedItem = ListTab;

        /// <summary>تمييز البطاقة التي يُعرض تبويب تفاصيلها، وإخفاء لوحة الإدخال في تبويب المقارنة لتوسيع الرسم</summary>
        private void DetailTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (e.Source != DetailTabs || FormPanel == null) return; // أحداث الجداول الداخلية تصعد إلى هنا أيضاً
            bool compare = DetailTabs.SelectedItem == CompareTab;
            FormColumn.Width = compare ? new GridLength(0) : new GridLength(300);
            FormPanel.Visibility = compare ? Visibility.Collapsed : Visibility.Visible;
            if (compare) LoadComparison();

            var normal = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xDD, 0xE3, 0xEA));
            IncomeCard.BorderBrush = DetailTabs.SelectedItem == IncomeTab
                ? new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x2E, 0x7D, 0x32)) : normal;
            IncomeCard.BorderThickness = new Thickness(DetailTabs.SelectedItem == IncomeTab ? 2 : 1);
            ExpensesCard.BorderBrush = DetailTabs.SelectedItem == ListTab
                ? new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xC6, 0x28, 0x28)) : normal;
            ExpensesCard.BorderThickness = new Thickness(DetailTabs.SelectedItem == ListTab ? 2 : 1);
            DebtCard.BorderBrush = DetailTabs.SelectedItem == DebtTab
                ? new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x6A, 0x1B, 0x9A)) : normal;
            DebtCard.BorderThickness = new Thickness(DetailTabs.SelectedItem == DebtTab ? 2 : 1);
        }

        private void DebtCard_Click(object sender, System.Windows.Input.MouseButtonEventArgs e) =>
            DetailTabs.SelectedItem = DebtTab;

        private void IncomeGrid_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (IncomeGrid.SelectedItem is IncomeRow row) OpenPatient(row.PatientId, IncomeTab);
        }

        private void DebtGrid_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (DebtGrid.SelectedItem is DebtRow row) OpenPatient(row.PatientId, DebtTab);
        }

        /// <summary>فتح ملف المريض، ثم إعادة الحساب لأن المستخدم ربما عدّل المعالجات أو الجلسات</summary>
        private void OpenPatient(int patientId, TabItem returnTab)
        {
            Info? patient;
            using (var context = App.ServiceProvider.GetRequiredService<ClinicContext>())
                patient = context.Infos.FirstOrDefault(i => i.Id == patientId);
            if (patient == null)
            {
                MessageBox.Show("لم يتم العثور على بيانات المريض");
                return;
            }

            new PatientDetailsWindow(patientId.ToString(), patient) { Owner = this }.ShowDialog();
            Refresh();
            DetailTabs.SelectedItem = returnTab;
        }

        /// <summary>
        /// الديون الحالية: لكل مريض مجموع أسعار المعالجات ناقص مجموع الدفعات (عبر كل الدورات)،
        /// والمدين هو من رصيده موجب. بنفس منطق تقرير «المرضى المدينون» في نافذة التقارير.
        /// لا تُقسَّم حسب الفترة لأن أغلب المعالجات القديمة بلا تاريخ.
        /// </summary>
        private void LoadDebts(ClinicContext context)
        {
            var due = context.Treatments
                .GroupBy(t => t.Pid)
                .Select(g => new { Pid = g.Key, Sum = g.Sum(t => t.Price ?? 0) })
                .ToDictionary(x => x.Pid, x => x.Sum);
            var paid = context.CurrentTreats
                .GroupBy(c => c.Pid)
                .Select(g => new { Pid = g.Key, Sum = g.Sum(c => (long)(c.PaidAmount ?? 0)) })
                .ToDictionary(x => x.Pid, x => (decimal)x.Sum);

            var debtorIds = due.Where(d => d.Value > 0 && d.Value > paid.GetValueOrDefault(d.Key))
                               .Select(d => d.Key).ToHashSet();
            // التصفية في الذاكرة: قائمة المدينين قد تتجاوز حد معاملات SQL في جملة IN
            var patients = context.Infos
                .Select(p => new { p.Id, p.Fname, p.Midname, p.Lastname, p.Mobile, p.Linephone })
                .AsEnumerable()
                .Where(p => debtorIds.Contains(p.Id))
                .ToList();

            var rows = patients
                .Select(p => new DebtRow(
                    p.Id,
                    string.Join(" ", new[] { p.Fname, p.Midname, p.Lastname }
                        .Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s!.Trim())),
                    (string.IsNullOrWhiteSpace(p.Mobile) ? p.Linephone : p.Mobile)?.Trim() ?? "",
                    due[p.Id],
                    paid.GetValueOrDefault(p.Id)))
                .OrderByDescending(r => r.Balance)
                .ToList();

            DebtGrid.ItemsSource = rows;
            DebtText.Text = Loc.T($"{rows.Sum(r => r.Balance):N0} ل.س");
            DebtCountText.Text = Loc.T($"{rows.Count} مريض مدين");
            DebtTab.Header = Loc.T($"💳 المدينون — {rows.Count}");
        }

        #endregion

        #region مقارنة الأشهر والسنوات

        private static readonly string[] MonthNames =
        {
            "كانون الثاني", "شباط", "آذار", "نيسان", "أيار", "حزيران",
            "تموز", "آب", "أيلول", "تشرين الأول", "تشرين الثاني", "كانون الأول",
        };

        private const double ChartBarArea = 200; // ارتفاع منطقة الأعمدة بالبكسل

        private static readonly System.Windows.Media.Brush NetPositiveBrush = Freeze(0x1E, 0x88, 0xE5);
        private static readonly System.Windows.Media.Brush NetNegativeBrush = Freeze(0xF5, 0x7C, 0x00);
        private static readonly System.Windows.Media.Brush NetUpBrush = Freeze(0x2E, 0x7D, 0x32);
        private static readonly System.Windows.Media.Brush NetDownBrush = Freeze(0xC6, 0x28, 0x28);

        /// <summary>الجدول داخل ScrollViewer: تمرير عجلة الفأرة للصفحة كلها بدل أن يبتلعها الجدول</summary>
        private void CompareGrid_PreviewMouseWheel(object sender, System.Windows.Input.MouseWheelEventArgs e)
        {
            if (e.Handled) return;
            e.Handled = true;
            var forwarded = new System.Windows.Input.MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta)
            {
                RoutedEvent = UIElement.MouseWheelEvent,
                Source = sender
            };
            ((UIElement)((FrameworkElement)sender).Parent).RaiseEvent(forwarded);
        }

        private static System.Windows.Media.Brush Freeze(byte r, byte g, byte b)
        {
            var brush = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(r, g, b));
            brush.Freeze();
            return brush;
        }

        /// <summary>مجاميع شهر: Billed = قيمة المعالجات المنفذة (المؤرخة) في الشهر</summary>
        private sealed record MonthTotal(decimal Income, int Payments, decimal Expenses, decimal Billed = 0)
        {
            public decimal Net => Income - Expenses;
        }

        /// <summary>عمود في الرسم وسطر في جدول المقارنة (شهر أو سنة)</summary>
        private sealed class CompareRow
        {
            public string Label { get; init; } = "";
            public string ShortLabel { get; init; } = "";
            public decimal Income { get; init; }
            public decimal Expenses { get; init; }
            public int Payments { get; init; }
            public decimal Net => Income - Expenses;
            public decimal? PreviousNet { get; init; }   // الفترة السابقة مباشرة (للتغير)
            public decimal? PrevYearNet { get; init; }   // نفس الشهر من السنة السابقة

            /// <summary>قيمة المعالجات المنفذة، أو null إذا كانت الفترة قبل أول معالجة مؤرخة</summary>
            public decimal? Billed { get; init; }
            /// <summary>الصافي لو حُصّلت كل معالجات الفترة</summary>
            public decimal? NetWithDebts => Billed - Expenses;
            /// <summary>ما بقي ديناً من معالجات الفترة (سالب = حُصّلت ديون قديمة أكثر مما نشأ)</summary>
            public decimal? PeriodDebt => Billed - Income;

            public double IncomeHeight { get; set; }
            public double ExpensesHeight { get; set; }
            public double NetHeight { get; set; }
            public double NetWithDebtsHeight { get; set; }

            public string BilledText => Billed?.ToString("N0") ?? "—";
            public string NetWithDebtsText => NetWithDebts?.ToString("N0") ?? "—";
            public string PeriodDebtText => PeriodDebt?.ToString("N0") ?? "—";

            public System.Windows.Media.Brush NetBrush => Net >= 0 ? NetPositiveBrush : NetNegativeBrush;
            public string IncomeText => Income.ToString("N0");
            public string ExpensesText => Expenses.ToString("N0");
            public string NetText => Net.ToString("N0");
            public string PrevYearText => PrevYearNet?.ToString("N0") ?? "—";
            public string NetShort => Income == 0 && Expenses == 0 ? "" : Compact(Net);

            public string ChangeText
            {
                get
                {
                    if (PreviousNet is not decimal prev || prev == 0) return "—";
                    decimal pct = (Net - prev) * 100 / Math.Abs(prev);
                    return $"{(pct >= 0 ? "▲" : "▼")} {Math.Abs(pct):0}%";
                }
            }

            public System.Windows.Media.Brush ChangeBrush =>
                PreviousNet is not decimal prev || prev == 0 || Net == prev
                    ? System.Windows.Media.Brushes.Gray
                    : Net > prev ? NetUpBrush : NetDownBrush;

            public string Tip => string.Join("\n", new[]
            {
                Label,
                Loc.T($"المقبوضات: {IncomeText} ل.س"),
                Loc.T($"المصروفات: {ExpensesText} ل.س"),
                Loc.T($"الصافي: {NetText} ل.س"),
                Billed.HasValue ? Loc.T($"الصافي مع الديون: {NetWithDebtsText} ل.س") : null,
                Billed.HasValue ? Loc.T($"ديون الفترة: {PeriodDebtText} ل.س") : null,
            }.Where(s => s != null));
        }

        /// <summary>رقم مختصر فوق العمود: 2.5 مليون، 350 ألف</summary>
        private static string Compact(decimal value)
        {
            decimal abs = Math.Abs(value);
            string sign = value < 0 ? "-" : "";
            if (abs >= 1_000_000)
                return Loc.IsEnglish ? $"{sign}{abs / 1_000_000:0.#}M" : $"{sign}{abs / 1_000_000:0.#} مليون";
            if (abs >= 1_000)
                return Loc.IsEnglish ? $"{sign}{abs / 1_000:0.#}K" : $"{sign}{abs / 1_000:0.#} ألف";
            return $"{sign}{abs:0}";
        }

        /// <summary>مجاميع كل شهر (سنة، شهر) من الدفعات والمصروفات. تُحسب مرة وتُلغى عند تغيّر البيانات</summary>
        private Dictionary<(int Year, int Month), MonthTotal>? _monthTotals;
        /// <summary>أول شهر فيه معالجة مؤرخة. قبله لا يمكن حساب «الصافي مع الديون» (المعالجات القديمة بلا تاريخ)</summary>
        private (int Year, int Month)? _billedFrom;
        private bool _fillingCompareOptions;

        private bool BilledCovers(int year, int month) =>
            _billedFrom is (int, int) from && (year > from.Item1 || (year == from.Item1 && month >= from.Item2));

        /// <summary>تواريخ وأسعار المعالجات المؤرخة فقط</summary>
        private static List<(DateTime Date, decimal Price)> DatedTreatments(ClinicContext context) =>
            context.Treatments
                .Where(t => t.TreatDate != null && t.TreatDate != "")
                .Select(t => new { t.TreatDate, t.Price })
                .AsEnumerable()
                .Select(t => (Ok: DateTime.TryParse(t.TreatDate, out var d), Date: d, Price: t.Price ?? 0))
                .Where(t => t.Ok)
                .Select(t => (t.Date, t.Price))
                .ToList();

        private Dictionary<(int Year, int Month), MonthTotal> ComputeMonthTotals()
        {
            using var context = App.ServiceProvider.GetRequiredService<ClinicContext>();

            var billed = new Dictionary<(int, int), decimal>();
            var treatments = DatedTreatments(context);
            foreach (var t in treatments)
            {
                var key = (t.Date.Year, t.Date.Month);
                billed[key] = billed.GetValueOrDefault(key) + t.Price;
            }
            _billedFrom = null;
            if (treatments.Count > 0)
            {
                var first = treatments.Min(t => t.Date);
                _billedFrom = (first.Year, first.Month);
            }
            var income = new Dictionary<(int, int), (decimal Sum, int Count)>();
            foreach (var p in context.CurrentTreats
                         .Where(c => c.TreatDate != null && c.PaidAmount != null && c.PaidAmount != 0)
                         .Select(c => new { c.TreatDate, c.PaidAmount }))
            {
                if (!DateTime.TryParse(p.TreatDate, out var d)) continue;
                var key = (d.Year, d.Month);
                income.TryGetValue(key, out var cur);
                income[key] = (cur.Sum + (p.PaidAmount ?? 0), cur.Count + 1);
            }

            var expenses = new Dictionary<(int, int), decimal>();
            foreach (var x in context.Expenses.Select(x => new { x.ExpenseDate, x.Amount }))
            {
                if (!DateTime.TryParse(x.ExpenseDate, out var d)) continue;
                var key = (d.Year, d.Month);
                expenses[key] = expenses.GetValueOrDefault(key) + x.Amount;
            }

            return income.Keys.Union(expenses.Keys).Union(billed.Keys).ToDictionary(
                k => k,
                k => new MonthTotal(
                    income.TryGetValue(k, out var i) ? i.Sum : 0,
                    income.TryGetValue(k, out var j) ? j.Count : 0,
                    expenses.GetValueOrDefault(k),
                    billed.GetValueOrDefault(k)));
        }

        private void CompareOptions_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (_fillingCompareOptions || !IsLoaded) return;
            LoadComparison();
        }

        private void LoadComparison()
        {
            try
            {
                _monthTotals ??= ComputeMonthTotals();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"تعذر تحميل البيانات:\n{ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            FillCompareOptions();
            bool yearsMode = (CompareModeCombo.SelectedItem as ComboBoxItem)?.Tag as string == "years";
            int year = CompareYearCombo.SelectedItem is int y ? y : DateTime.Today.Year;

            CompareYearLabel.Visibility = yearsMode ? Visibility.Collapsed : Visibility.Visible;
            CompareYearCombo.Visibility = CompareYearLabel.Visibility;
            PrevYearColumn.Visibility = yearsMode ? Visibility.Collapsed : Visibility.Visible;

            var rows = yearsMode ? BuildYearRows() : BuildMonthRows(year);
            ScaleBars(rows);
            CompareChart.ItemsSource = rows;
            CompareGrid.ItemsSource = rows;
            CompareSummary.Text = BuildSummary(rows, yearsMode, year);
        }

        /// <summary>تعبئة قائمة السنوات (السنوات التي فيها بيانات + السنة الحالية) واختيار الوضع الافتراضي مرة واحدة</summary>
        private void FillCompareOptions()
        {
            _fillingCompareOptions = true;
            try
            {
                if (CompareModeCombo.SelectedIndex < 0) CompareModeCombo.SelectedIndex = 0;

                var years = _monthTotals!.Keys.Select(k => k.Year)
                    .Append(DateTime.Today.Year)
                    .Where(y => y > 1990 && y <= DateTime.Today.Year)
                    .Distinct().OrderByDescending(y => y).ToList();
                int? selected = CompareYearCombo.SelectedItem as int?;
                if (!years.SequenceEqual(CompareYearCombo.Items.OfType<int>()))
                {
                    CompareYearCombo.ItemsSource = years;
                    CompareYearCombo.SelectedItem = selected is int s && years.Contains(s) ? s : years[0];
                }
                if (CompareYearCombo.SelectedIndex < 0) CompareYearCombo.SelectedIndex = 0;
            }
            finally
            {
                _fillingCompareOptions = false;
            }
        }

        private MonthTotal Total(int year, int month) =>
            _monthTotals!.TryGetValue((year, month), out var t) ? t : new MonthTotal(0, 0, 0);

        private List<CompareRow> BuildMonthRows(int year)
        {
            var today = DateTime.Today;
            int lastMonth = year == today.Year ? today.Month : 12;
            bool hasPrevYear = _monthTotals!.Keys.Any(k => k.Year == year - 1);

            var rows = new List<CompareRow>();
            for (int m = 1; m <= lastMonth; m++)
            {
                var t = Total(year, m);
                var previous = m == 1 ? Total(year - 1, 12) : Total(year, m - 1);
                bool previousExists = m > 1 || _monthTotals.ContainsKey((year - 1, 12));
                rows.Add(new CompareRow
                {
                    Label = $"{Loc.T(MonthNames[m - 1])} {year}",
                    ShortLabel = Loc.T(MonthNames[m - 1]),
                    Income = t.Income,
                    Expenses = t.Expenses,
                    Payments = t.Payments,
                    PreviousNet = previousExists ? previous.Net : null,
                    PrevYearNet = hasPrevYear ? Total(year - 1, m).Net : null,
                    Billed = BilledCovers(year, m) ? t.Billed : null,
                });
            }
            return rows;
        }

        private List<CompareRow> BuildYearRows()
        {
            var byYear = _monthTotals!
                .Where(k => k.Key.Year > 1990 && k.Key.Year <= DateTime.Today.Year)
                .GroupBy(k => k.Key.Year)
                .ToDictionary(g => g.Key, g => new MonthTotal(
                    g.Sum(x => x.Value.Income), g.Sum(x => x.Value.Payments), g.Sum(x => x.Value.Expenses),
                    g.Sum(x => x.Value.Billed)));
            if (byYear.Count == 0) byYear[DateTime.Today.Year] = new MonthTotal(0, 0, 0);

            var rows = new List<CompareRow>();
            for (int y = byYear.Keys.Min(); y <= DateTime.Today.Year; y++)
            {
                var t = byYear.GetValueOrDefault(y) ?? new MonthTotal(0, 0, 0);
                rows.Add(new CompareRow
                {
                    Label = y.ToString(),
                    ShortLabel = y.ToString(),
                    Income = t.Income,
                    Expenses = t.Expenses,
                    Payments = t.Payments,
                    PreviousNet = byYear.TryGetValue(y - 1, out var p) ? p.Net : null,
                    // السنة كلها يجب أن تكون بعد أول معالجة مؤرخة، وإلا يكون الرقم ناقصاً
                    Billed = BilledCovers(y, 1) ? t.Billed : null,
                });
            }
            return rows;
        }

        private static void ScaleBars(List<CompareRow> rows)
        {
            decimal max = rows.Count == 0 ? 0 : rows.Max(r => new[]
                { r.Income, r.Expenses, Math.Abs(r.Net), Math.Abs(r.NetWithDebts ?? 0) }.Max());
            double Height(decimal v) => max <= 0 || v == 0 ? 0 : Math.Max(2, (double)(Math.Abs(v) / max) * ChartBarArea);
            foreach (var r in rows)
            {
                r.IncomeHeight = Height(r.Income);
                r.ExpensesHeight = Height(r.Expenses);
                r.NetHeight = Height(r.Net);
                r.NetWithDebtsHeight = Height(r.NetWithDebts ?? 0);
            }
        }

        private static string BuildSummary(List<CompareRow> rows, bool yearsMode, int year)
        {
            var active = rows.Where(r => r.Income != 0 || r.Expenses != 0).ToList();
            if (active.Count == 0)
                return Loc.T("لا توجد بيانات للفترة المحددة");

            decimal income = rows.Sum(r => r.Income), spent = rows.Sum(r => r.Expenses);
            var best = active.MaxBy(r => r.Net)!;
            var worst = active.MinBy(r => r.Net)!;

            var parts = new List<string>
            {
                yearsMode
                    ? Loc.T($"كل السنوات: المقبوضات {income:N0} — المصروفات {spent:N0} — الصافي {income - spent:N0} ل.س")
                    : Loc.T($"مجموع {year}: المقبوضات {income:N0} — المصروفات {spent:N0} — الصافي {income - spent:N0} ل.س"),
                yearsMode
                    ? Loc.T($"متوسط الصافي السنوي: {(income - spent) / active.Count:N0} ل.س")
                    : Loc.T($"متوسط الصافي الشهري: {(income - spent) / active.Count:N0} ل.س"),
            };
            // الصافي مع الديون: للفترات التي معالجاتها مؤرخة فقط
            var covered = rows.Where(r => r.Billed.HasValue).ToList();
            if (covered.Count > 0)
            {
                decimal withDebts = covered.Sum(r => r.NetWithDebts!.Value);
                decimal debts = covered.Sum(r => r.PeriodDebt!.Value);
                decimal coveredNet = covered.Sum(r => r.Net);
                string line = covered.Count == rows.Count
                    ? Loc.T($"الصافي {coveredNet:N0} — ومع الديون {withDebts:N0} ل.س (ديون الفترة {debts:N0})")
                    : Loc.T($"من {covered[0].Label}: الصافي {coveredNet:N0} — ومع الديون {withDebts:N0} ل.س (ديون الفترة {debts:N0})");
                parts.Add(line);
            }

            if (active.Count > 1)
            {
                parts.Add(Loc.T($"الأفضل: {best.Label} ({best.Net:N0})"));
                parts.Add(Loc.T($"الأضعف: {worst.Label} ({worst.Net:N0})"));
            }
            return string.Join("\n", parts);
        }

        #endregion

        private void ShowCategories(List<Expense> expenses)
        {
            var groups = expenses
                .GroupBy(x => x.Category)
                .Select(g => (Label: g.Key, Value: g.Sum(x => x.Amount)))
                .OrderByDescending(g => g.Value)
                .ToList();

            if (groups.Count == 0)
            {
                CategoryChart.ItemsSource = new[] { new ChartRow("لا توجد مصروفات في الفترة المحددة", "", 0, 1, Visibility.Collapsed) };
                return;
            }

            double max = Math.Max(1, (double)groups.Max(g => g.Value));
            decimal total = groups.Sum(g => g.Value);
            CategoryChart.ItemsSource = groups.Select(g => new ChartRow(
                g.Label,
                $"{g.Value:N0} ({(total == 0 ? 0 : g.Value * 100 / total):0}%)",
                (double)g.Value, max, Visibility.Visible)).ToList();
        }

        private static Dictionary<int, string> PatientNames(ClinicContext context, IEnumerable<int> ids)
        {
            var list = ids.Distinct().ToList();
            if (list.Count == 0) return new Dictionary<int, string>();
            return context.Infos
                .Where(p => list.Contains(p.Id))
                .Select(p => new { p.Id, p.Fname, p.Midname, p.Lastname })
                .ToList()
                .ToDictionary(p => p.Id, p => string.Join(" ",
                    new[] { p.Fname, p.Midname, p.Lastname }.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s!.Trim())));
        }

        #endregion

        #region النموذج

        private void ExpensesGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (ExpensesGrid.SelectedItem is not ExpenseRow row) return;

            using var context = App.ServiceProvider.GetRequiredService<ClinicContext>();
            var expense = context.Expenses.Find(row.Id);
            if (expense == null) return;

            _editingId = expense.Id;
            ExpenseDatePicker.SelectedDate = DateTime.TryParse(expense.ExpenseDate, out var d) ? d : DateTime.Today;
            // فئة قديمة غير موجودة في القائمة تُعرض كما هي حتى لا تضيع عند الحفظ
            if (!ExpenseSchemaHelper.Categories.Contains(expense.Category))
                CategoryCombo.ItemsSource = ExpenseSchemaHelper.Categories.Append(expense.Category).ToArray();
            CategoryCombo.SelectedItem = expense.Category;
            DescriptionBox.Text = expense.Description ?? "";
            AmountBox.Text = expense.Amount.ToString("0.##", CultureInfo.InvariantCulture);
            PatientIdBox.Text = expense.Pid?.ToString() ?? "";

            FormTitle.Text = Loc.T("✏️ تعديل مصروف");
            SaveButton.Content = "💾 حفظ التعديل";
            NewButton.Visibility = Visibility.Visible;
            DeleteButton.Visibility = Visibility.Visible;
        }

        private void New_Click(object sender, RoutedEventArgs e) => ResetForm();

        private void ResetForm()
        {
            _editingId = null;
            ExpensesGrid.SelectedItem = null;
            CategoryCombo.ItemsSource = ExpenseSchemaHelper.Categories;
            CategoryCombo.SelectedIndex = 0;
            DescriptionBox.Text = "";
            AmountBox.Text = "";
            PatientIdBox.Text = "";
            FormTitle.Text = Loc.T("➕ مصروف جديد");
            SaveButton.Content = "➕ إضافة";
            NewButton.Visibility = Visibility.Collapsed;
            DeleteButton.Visibility = Visibility.Collapsed;
        }

        /// <summary>تحويل الأرقام العربية الهندية (٠١٢...) والفواصل إلى صيغة قابلة للقراءة</summary>
        private static string NormalizeDigits(string text)
        {
            var chars = text.Trim().Select(c =>
                c >= '٠' && c <= '٩' ? (char)('0' + (c - '٠')) :
                c >= '۰' && c <= '۹' ? (char)('0' + (c - '۰')) :
                c == '٫' ? '.' : c).ToArray();
            return new string(chars).Replace(",", "").Replace("٬", "").Replace(" ", "");
        }

        private static bool TryParseAmount(string text, out decimal amount) =>
            decimal.TryParse(NormalizeDigits(text), NumberStyles.Number, CultureInfo.InvariantCulture, out amount);

        private void PatientIdBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            string text = NormalizeDigits(PatientIdBox.Text);
            if (text.Length == 0)
            {
                PatientNameText.Text = "";
                return;
            }
            if (!int.TryParse(text, out int id))
            {
                PatientNameText.Text = Loc.T("⚠️ رقم غير صالح");
                return;
            }

            using var context = App.ServiceProvider.GetRequiredService<ClinicContext>();
            var names = PatientNames(context, new[] { id });
            PatientNameText.Text = names.TryGetValue(id, out var name)
                ? "👤 " + name
                : Loc.T("⚠️ لا يوجد مريض بهذا الرقم");
        }

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            if (ExpenseDatePicker.SelectedDate is not DateTime date)
            {
                MessageBox.Show("يرجى تحديد التاريخ.");
                return;
            }
            if (CategoryCombo.SelectedItem is not string category)
            {
                MessageBox.Show("يرجى اختيار الفئة.");
                return;
            }
            if (!TryParseAmount(AmountBox.Text, out decimal amount) || amount <= 0)
            {
                MessageBox.Show("يرجى كتابة مبلغ صحيح أكبر من صفر.");
                AmountBox.Focus();
                return;
            }

            int? pid = null;
            string pidText = NormalizeDigits(PatientIdBox.Text);
            if (pidText.Length > 0)
            {
                if (!int.TryParse(pidText, out int id))
                {
                    MessageBox.Show("رقم المريض غير صالح.");
                    return;
                }
                using var check = App.ServiceProvider.GetRequiredService<ClinicContext>();
                if (!check.Infos.Any(p => p.Id == id))
                {
                    MessageBox.Show("لا يوجد مريض بهذا الرقم.");
                    return;
                }
                pid = id;
            }

            try
            {
                using var context = App.ServiceProvider.GetRequiredService<ClinicContext>();
                Expense? expense = _editingId is int editId ? context.Expenses.Find(editId) : null;
                if (_editingId.HasValue && expense == null)
                {
                    MessageBox.Show("لم يعد هذا المصروف موجوداً.");
                    ResetForm();
                    Refresh();
                    return;
                }
                if (expense == null)
                {
                    expense = new Expense();
                    context.Expenses.Add(expense);
                }

                expense.ExpenseDate = date.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture);
                expense.Category = category;
                expense.Description = string.IsNullOrWhiteSpace(DescriptionBox.Text) ? null : DescriptionBox.Text.Trim();
                expense.Amount = amount;
                expense.Pid = pid;
                context.SaveChanges();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"تعذر حفظ المصروف:\n{ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            // تُبقي الفئة والتاريخ لتسهيل إدخال عدة مصروفات متتالية
            var keepDate = ExpenseDatePicker.SelectedDate;
            ResetForm();
            CategoryCombo.SelectedItem = category;
            ExpenseDatePicker.SelectedDate = keepDate;
            Refresh();
            AmountBox.Focus();
        }

        private void Delete_Click(object sender, RoutedEventArgs e)
        {
            if (_editingId is not int id) return;
            if (MessageBox.Show("هل تريد حذف هذا المصروف؟", "تأكيد الحذف",
                    MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                return;

            try
            {
                using var context = App.ServiceProvider.GetRequiredService<ClinicContext>();
                var expense = context.Expenses.Find(id);
                if (expense != null)
                {
                    context.Expenses.Remove(expense);
                    context.SaveChanges();
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"تعذر حذف المصروف:\n{ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            ResetForm();
            Refresh();
        }

        #endregion
    }
}
