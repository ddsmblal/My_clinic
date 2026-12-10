using Microsoft.Extensions.DependencyInjection;
using Microsoft.Win32;
using My_clinic.Models;
using My_clinic.Utils;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace My_clinic
{
    public partial class PatientDetailsWindow : Window
    {
        private Info patientInfo;
        private Dictionary<int, List<string>> teethTreatmentCodesForImages = new Dictionary<int, List<string>>();
        private DispatcherTimer _navHideTimer;
        private class SimpleTreatment
        {
            public string Name { get; set; }
            public decimal Price { get; set; }
            public string Code { get; set; }
        }

        private Dictionary<int, List<SimpleTreatment>> teethTreatments = new Dictionary<int, List<SimpleTreatment>>();
        private List<CheckBox> allTeethCheckboxes = new List<CheckBox>();
        private int? editingTreatmentId = null;
        private int? editingSessionId = null;
        PatientFilesManager filesManager;

        private void SaveSessionButton_Click(object sender, RoutedEventArgs e)
        {

        }

        // معالج حدث تغيير نوع التجميع
        private void GroupingComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (GroupingComboBox.SelectedItem == null) return;

            var selectedItem = GroupingComboBox.SelectedItem as ComboBoxItem;
            string groupingType = selectedItem.Tag?.ToString();

            // تطبيق التجميع على البيانات الحالية
            ApplyGrouping(groupingType);
        }

        // تطبيق التجميع على ListView
        private void ApplyGrouping(string groupingType)
        {
            if (CurrentTreatListView.ItemsSource == null) return;

            ICollectionView view = CollectionViewSource.GetDefaultView(CurrentTreatListView.ItemsSource);
            view.GroupDescriptions.Clear();
            view.SortDescriptions.Clear();

            switch (groupingType)
            {
                case "Tooth":
                    view.GroupDescriptions.Add(new PropertyGroupDescription("ToothNumber"));
                    break;

                case "Date":
                    // باليوم فقط: الجلسات صارت تحمل الساعة أيضاً
                    view.GroupDescriptions.Add(new PropertyGroupDescription("TreatDate", new DayOnlyConverter()));
                    break;

                case "None":
                default:
                    // عند اختيار "بدون تجميع"، يتم فرز العناصر حسب الحقل Id
                    view.SortDescriptions.Add(new SortDescription("Id", ListSortDirection.Ascending));
                    break;
            }

            view.Refresh();
        }
        /// <summary>
        /// تاريخ الجلسة مع الساعة بصيغة ثابتة: 2026/12/01 14:30
        /// </summary>
        internal static string NowSessionStamp() =>
            DateTime.Now.ToString("yyyy/MM/dd HH:mm", System.Globalization.CultureInfo.InvariantCulture);

        /// <summary>تجميع حسب اليوم: "2026/12/01 14:30" → "2026/12/01"</summary>
        private sealed class DayOnlyConverter : IValueConverter
        {
            public object Convert(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture)
            {
                string text = value?.ToString()?.Trim() ?? "";
                return DateTime.TryParse(text, out var d) ? d.ToString("yyyy/MM/dd", System.Globalization.CultureInfo.InvariantCulture) : text;
            }

            public object ConvertBack(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture)
                => throw new NotSupportedException();
        }

        private void LoadTeethImagesWithTreatments(int cycle)
        {
            UpperTeethGrid.Children.Clear();
            LowerTeethGrid.Children.Clear();

            // الأسنان المنتهية في الدورة المعروضة (أو في أي دورة عند عرض "كل الدورات")
            var finishedPairs = GetFinishedTeeth()
                .Where(f => cycle == 0 || f.Cycle == cycle)
                .ToList();
            var finishedTeeth = finishedPairs.Select(f => f.Tooth).ToHashSet();

            // باقي الحساب على كل سن منتهٍ
            var balances = GetToothBalances();
            var owingByTooth = finishedPairs
                .GroupBy(f => f.Tooth)
                .ToDictionary(g => g.Key, g => g.Sum(f => Math.Max(0, balances.GetValueOrDefault(f))));

            // سجل كل سن (المعالجات المطلوبة + الجلسات المنجزة) لعرضه في التلميح عند المرور
            var history = LoadTeethHistory(cycle);

            // عدد صور الأشعة المرتبطة بكل سن (للتلميح)
            try { _xrayCountByTooth = filesManager.CountByTooth(); }
            catch { _xrayCountByTooth = new Dictionary<int, int>(); }

            int[] upperTeeth = { 28, 27, 26, 25, 24, 23, 22, 21, 11, 12, 13, 14, 15, 16, 17, 18 };
            foreach (var num in upperTeeth)
                UpperTeethGrid.Children.Add(CreateToothCell(num, numberOnTop: false, finishedTeeth.Contains(num), owingByTooth.GetValueOrDefault(num), history.GetValueOrDefault(num)));

            int[] lowerTeeth = { 38, 37, 36, 35, 34, 33, 32, 31, 41, 42, 43, 44, 45, 46, 47, 48 };
            foreach (var num in lowerTeeth)
                LowerTeethGrid.Children.Add(CreateToothCell(num, numberOnTop: true, finishedTeeth.Contains(num), owingByTooth.GetValueOrDefault(num), history.GetValueOrDefault(num)));
        }

        private static readonly int[] UpperJawTeeth = { 11, 12, 13, 14, 15, 16, 17, 18, 21, 22, 23, 24, 25, 26, 27, 28 };
        private static readonly int[] LowerJawTeeth = { 31, 32, 33, 34, 35, 36, 37, 38, 41, 42, 43, 44, 45, 46, 47, 48 };

        /// <summary>
        /// الأسنان التي يشملها عمود السن في المعالجة: رقم سن واحد، أو كل أسنان
        /// "الفكين" / "فك علوي" / "فك سفلي" (معالجات التقويم وإعادة التأهيل)
        /// </summary>
        private static IEnumerable<int> TeethForToothField(string? tooth)
        {
            string t = tooth?.Trim() ?? "";
            if (int.TryParse(t, out int n)) return new[] { n };
            bool both = t == JawScopeKeys[100];
            return (both || t == JawScopeKeys[101] ? UpperJawTeeth : Array.Empty<int>())
                .Concat(both || t == JawScopeKeys[102] ? LowerJawTeeth : Array.Empty<int>());
        }

        /// <summary>
        /// سطر واحد في تلميح السن: الاسم + التاريخ + المبلغ (سعر المعالجة أو الدفعة)
        /// </summary>
        private sealed record ToothHistoryEntry(string Name, string? Date, decimal? Amount, int Cycle);

        private sealed class ToothHistory
        {
            public List<ToothHistoryEntry> Required { get; } = new();
            public List<ToothHistoryEntry> Done { get; } = new();
        }

        /// <summary>
        /// المعالجات المقترحة (المطلوبة) والجلسات الجارية (المنجزة) لكل سن في الدورة المعروضة (0 = كل الدورات)
        /// </summary>
        private Dictionary<int, ToothHistory> LoadTeethHistory(int cycle)
        {
            var result = new Dictionary<int, ToothHistory>();
            ToothHistory For(int tooth) =>
                result.TryGetValue(tooth, out var h) ? h : result[tooth] = new ToothHistory();

            using var context = App.ServiceProvider.GetService<ClinicContext>()!;

            var treatments = context.Treatments
                .Where(t => t.Pid == patientInfo.Id && t.Tooth != null && (cycle == 0 || t.Cycle == cycle))
                .Select(t => new { t.Id, t.Tooth, t.Treatment1, t.TreatDate, t.Price, t.Cycle })
                .ToList();
            foreach (var t in treatments.OrderBy(t => t.Id))
            {
                // معالجة الفك (مثل التقويم) تظهر في تلميح كل سن من أسنان الفك، مع ذكر الفك
                bool isJaw = !int.TryParse(t.Tooth!.Trim(), out _);
                string name = isJaw ? $"{t.Treatment1} ({t.Tooth.Trim()})" : t.Treatment1 ?? "";
                foreach (int tooth in TeethForToothField(t.Tooth))
                    For(tooth).Required.Add(new ToothHistoryEntry(name, t.TreatDate, t.Price, t.Cycle));
            }

            var sessions = context.CurrentTreats
                .Where(c => c.Pid == patientInfo.Id && c.ToothNumber != null && (cycle == 0 || c.Cycle == cycle))
                .Select(c => new { c.Id, c.ToothNumber, c.CurrentTreat1, c.TreatDate, c.PaidAmount, c.Cycle })
                .ToList();
            foreach (var s in sessions
                         .OrderBy(s => DateTime.TryParse(s.TreatDate, out var d) ? d : DateTime.MaxValue)
                         .ThenBy(s => s.Id))
            {
                // جلسة على فك كامل (تقويم / إعادة تأهيل) تظهر في تلميح كل سن من أسنان الفك
                if (Helpers.JawSession.IsJaw(s.ToothNumber))
                {
                    string jawName = $"{s.CurrentTreat1} ({Helpers.JawSession.Label(s.ToothNumber)})";
                    foreach (int tooth in Helpers.JawSession.Teeth(s.ToothNumber!.Value))
                        For(tooth).Done.Add(new ToothHistoryEntry(jawName, s.TreatDate, s.PaidAmount, s.Cycle));
                }
                else
                    For(s.ToothNumber!.Value).Done.Add(new ToothHistoryEntry(s.CurrentTreat1 ?? "", s.TreatDate, s.PaidAmount, s.Cycle));
            }

            return result;
        }

        /// <summary>
        /// تلميح السن: المعالجة المطلوبة، وتحتها المعالجات المنجزة مع تواريخها، ثم تعليمات النقر
        /// </summary>
        private ToolTip BuildToothToolTip(int num, string statusLine, ToothHistory? history, bool showCycle)
        {
            var panel = new StackPanel { FlowDirection = FlowDirection.RightToLeft, MaxWidth = 380 };

            panel.Children.Add(new TextBlock
            {
                Text = $"🦷 السن {num}",
                FontSize = 15,
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush(Color.FromRgb(0x0D, 0x47, 0xA1))
            });
            if (!string.IsNullOrEmpty(statusLine))
                panel.Children.Add(new TextBlock { Text = statusLine, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });

            void AddSection(string title, Color color, List<ToothHistoryEntry>? entries, string empty, bool isPayment)
            {
                panel.Children.Add(new Border
                {
                    Margin = new Thickness(0, 8, 0, 2),
                    Padding = new Thickness(0, 0, 0, 2),
                    BorderBrush = new SolidColorBrush(color),
                    BorderThickness = new Thickness(0, 0, 0, 1),
                    Child = new TextBlock { Text = title, FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(color) }
                });

                if (entries == null || entries.Count == 0)
                {
                    panel.Children.Add(new TextBlock { Text = empty, Foreground = Brushes.Gray, FontStyle = FontStyles.Italic });
                    return;
                }

                foreach (var e in entries)
                {
                    string name = IsEndStage(e.Name) ? $"{RemoveEndStageOrDefault(e.Name)} ✅" : e.Name;
                    var line = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 1) };
                    line.Inlines.Add(new System.Windows.Documents.Run($"• {name}"));
                    if (!string.IsNullOrWhiteSpace(e.Date))
                        line.Inlines.Add(new System.Windows.Documents.Run($"   📅 {e.Date}") { Foreground = Brushes.DimGray });
                    if (e.Amount is decimal a && a > 0)
                        line.Inlines.Add(new System.Windows.Documents.Run(isPayment ? $"   💵 {a:N0}" : $"   💰 {a:N0}") { Foreground = Brushes.DimGray });
                    if (showCycle)
                        line.Inlines.Add(new System.Windows.Documents.Run($"   (دورة {e.Cycle})") { Foreground = Brushes.Gray });
                    panel.Children.Add(line);
                }
            }

            AddSection("📋 المعالجة المطلوبة", Color.FromRgb(0x15, 0x65, 0xC0), history?.Required, "لا توجد معالجة مطلوبة", isPayment: false);
            AddSection("✔️ المعالجات المنجزة", Color.FromRgb(0x2E, 0x7D, 0x32), history?.Done, "لا توجد جلسات منجزة", isPayment: true);

            if (_xrayCountByTooth.TryGetValue(num, out int xrays) && xrays > 0)
                panel.Children.Add(new TextBlock
                {
                    Text = $"🖼 صور أشعة لهذا السن: {xrays} (في تبويب صور الأشعة)",
                    Foreground = new SolidColorBrush(Color.FromRgb(0x6A, 0x1B, 0x9A)),
                    FontWeight = FontWeights.Bold,
                    Margin = new Thickness(0, 8, 0, 0)
                });

            panel.Children.Add(new TextBlock
            {
                Text = "الزر الأيسر: إنجاز مرحلة عمل مع دفعة  |  الزر الأيمن: إضافة معالجة  |  Ctrl + الزر الأيسر: تحديد عدة أسنان",
                FontSize = 11,
                Foreground = Brushes.Gray,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 8, 0, 0)
            });

            return new ToolTip { Content = panel, Padding = new Thickness(10) };
        }

        /// <summary>
        /// خلية سن = الصورة + رقم السن (الأرقام بين الفكين: تحت العلوي وفوق السفلي)
        /// </summary>
        private FrameworkElement CreateToothCell(int num, bool numberOnTop, bool isFinished, decimal owing = 0, ToothHistory? history = null)
        {
            bool finishedWithBalance = isFinished && owing > 0;
            bool hasTreatment = teethTreatmentCodesForImages.TryGetValue(num, out var codes) && codes.Any();

            var label = new Border
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(8, 1, 8, 1),
                Margin = new Thickness(0, 2, 0, 2),
                // برتقالي = منتهية وعليها باقي حساب | أخضر = منتهية ومسددة | أزرق = عليه معالجة | شفاف = بدون معالجة
                Background = finishedWithBalance
                    ? new SolidColorBrush(Color.FromRgb(0xE6, 0x51, 0x00))
                    : isFinished
                    ? new SolidColorBrush(Color.FromRgb(0x2E, 0x7D, 0x32))
                    : hasTreatment
                        ? new SolidColorBrush(Color.FromRgb(0x15, 0x65, 0xC0))
                        : Brushes.Transparent,
                Child = new TextBlock
                {
                    Text = isFinished ? $"✓ {num}" : num.ToString(),
                    FontSize = 14,
                    FontWeight = FontWeights.Bold,
                    Foreground = hasTreatment || isFinished
                        ? Brushes.White
                        : new SolidColorBrush(Color.FromRgb(0x44, 0x44, 0x44))
                }
            };
            TextOptions.SetTextFormattingMode(label.Child, TextFormattingMode.Display);

            // السن غير المعالج (لا معالجة مطلوبة ولا منجزة ولا صور أشعة) لا يُظهر تلميحاً
            bool hasInfo = isFinished || hasTreatment
                || (history?.Required.Count ?? 0) > 0
                || (history?.Done.Count ?? 0) > 0
                || (_xrayCountByTooth.TryGetValue(num, out int xrayCount) && xrayCount > 0);

            var cell = new StackPanel
            {
                Tag = num,
                Background = Brushes.Transparent, // لالتقاط النقر على كامل الخلية
                Cursor = Cursors.Hand,
                ToolTip = !hasInfo ? null : BuildToothToolTip(num,
                    finishedWithBalance
                        ? $"✅ انتهت المعالجة لكن ⚠️ عليه باقي حساب: {owing:N0} (لن يُخفى حتى يُسدد)"
                        : isFinished ? "✅ انتهت المعالجة ومسددة (end stage)" : "",
                    history,
                    showCycle: CycleComboBox.SelectedItem is not int c || c == 0)
            };
            // إظهار التلميح بسرعة وإبقاؤه ظاهراً طالما المؤشر فوق السن
            ToolTipService.SetInitialShowDelay(cell, 250);
            ToolTipService.SetShowDuration(cell, int.MaxValue);

            var img = CreateToothImage(num);
            if (numberOnTop)
            {
                cell.Children.Add(label);
                cell.Children.Add(img);
            }
            else
            {
                cell.Children.Add(img);
                cell.Children.Add(label);
            }

            cell.MouseRightButtonUp += ToothImage_MouseRightButtonUp;
            cell.MouseLeftButtonDown += ToothImage_MouseLeftButtonDown;
            cell.MouseLeftButtonUp += ToothImage_MouseLeftButtonUp;

            _toothCells[num] = cell;
            ApplyToothSelectionLook(cell, _multiSelectedTeeth.Contains(num));
            return cell;
        }

        #region اختيار عدة أسنان (Ctrl + نقر)

        /// <summary>الأسنان المحددة بـ Ctrl + النقر بالزر الأيسر لإضافة معالجة واحدة لها جميعاً</summary>
        private readonly SortedSet<int> _multiSelectedTeeth = new();
        private readonly Dictionary<int, FrameworkElement> _toothCells = new();

        private static readonly Brush SelectedToothBrush = CreateFrozenBrush(Color.FromArgb(0x55, 0x19, 0x76, 0xD2));

        private static Brush CreateFrozenBrush(Color c)
        {
            var b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        private static void ApplyToothSelectionLook(FrameworkElement cell, bool selected)
        {
            if (cell is Panel panel)
                panel.Background = selected ? SelectedToothBrush : Brushes.Transparent; // شفاف لالتقاط النقر
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int vKey);
        private const int VK_CONTROL = 0x11;

        /// <summary>
        /// حالة Ctrl: من WPF ومن الحالة الفعلية للوحة المفاتيح معاً، لأن حالة WPF قد لا تتحدث
        /// أحياناً بين نقرتين متتاليتين مع إبقاء Ctrl مضغوطاً
        /// </summary>
        private static bool IsCtrlDown() =>
            (Keyboard.Modifiers & ModifierKeys.Control) != 0 || (GetAsyncKeyState(VK_CONTROL) & 0x8000) != 0;

        private void ToggleToothSelection(int toothNumber)
        {
            bool selected = _multiSelectedTeeth.Add(toothNumber);
            if (!selected) _multiSelectedTeeth.Remove(toothNumber);
            if (_toothCells.TryGetValue(toothNumber, out var cell))
                ApplyToothSelectionLook(cell, selected);
            UpdateToothSelectionBar();
        }

        private void ClearToothSelection()
        {
            foreach (int n in _multiSelectedTeeth)
                if (_toothCells.TryGetValue(n, out var cell))
                    ApplyToothSelectionLook(cell, false);
            _multiSelectedTeeth.Clear();
            UpdateToothSelectionBar();
        }

        private void UpdateToothSelectionBar()
        {
            if (ToothSelectionBar == null) return;
            if (_multiSelectedTeeth.Count == 0)
            {
                ToothSelectionBar.Visibility = Visibility.Collapsed;
                return;
            }
            ToothSelectionText.Text =
                $"الأسنان المحددة: {string.Join("، ", _multiSelectedTeeth)}  —  انقر لإضافة/إزالة سن، وانقر مرتين لإضافة جلسة عمل لها، والزر الأيمن لإضافة معالجة لها";
            ToothSelectionBar.Visibility = Visibility.Visible;
        }

        private void ClearToothSelection_Click(object sender, RoutedEventArgs e) => ClearToothSelection();

        #endregion

        #region تجميع وإخفاء المعالجات المقترحة

        /// <summary>
        /// الكلمة التي يكتبها المستخدم في اسم الجلسة الجارية للدلالة على انتهاء معالجة السن
        /// </summary>
        private const string EndStageMarker = "end stage";

        private void TreatmentViewOptions_Changed(object sender, RoutedEventArgs e)
        {
            ApplyTreatmentView();
            // تفعيل/إلغاء إخفاء الأسنان المنتهية يغيّر الأرقام المعروضة في الملخص المالي
            if (ReferenceEquals(sender, HideFinishedTeethCheckBox) && FinancialSummaryTextBlock != null)
                UpdateFinancialSummary();
        }

        /// <summary>
        /// تطبيق التجميع (سن/تاريخ/دورة) وإخفاء الأسنان المنتهية على بطاقات المعالجات المقترحة
        /// </summary>
        private void ApplyTreatmentView()
        {
            // قد يُستدعى أثناء InitializeComponent قبل إنشاء العناصر
            if (TreatmentListView?.ItemsSource == null || TreatmentGroupingComboBox == null || HideFinishedTeethCheckBox == null)
                return;

            ICollectionView view = CollectionViewSource.GetDefaultView(TreatmentListView.ItemsSource);
            view.GroupDescriptions.Clear();
            view.SortDescriptions.Clear();

            string groupBy = (TreatmentGroupingComboBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "None";
            if (groupBy != "None")
            {
                view.GroupDescriptions.Add(new PropertyGroupDescription(groupBy, new GroupLabelConverter(groupBy)));
                view.SortDescriptions.Add(new SortDescription(groupBy, ListSortDirection.Ascending));
            }
            view.SortDescriptions.Add(new SortDescription("Id", ListSortDirection.Ascending));

            // إخفاء الأسنان المنتهية من القائمتين: المعالجات المقترحة والمعالجات الجارية
            ICollectionView? sessionsView = CurrentTreatListView?.ItemsSource != null
                ? CollectionViewSource.GetDefaultView(CurrentTreatListView.ItemsSource)
                : null;

            if (HideFinishedTeethCheckBox.IsChecked == true)
            {
                var coverage = ComputePaymentCoverage();
                var finished = coverage.HideableTeeth; // منتهية ومغطاة بالكامل

                view.Filter = item =>
                {
                    string? tooth = (GetProp(item, "Tooth") as string)?.Trim();
                    int cycle = GetProp(item, "Cycle") is int c ? c : 0;
                    return !(int.TryParse(tooth, out int t) && finished.Contains((t, cycle)));
                };

                // الجلسات المستخدمة دفعاتها لتغطية الأسنان المخفية (مهما كان رقم السن المسجل فيها)
                if (sessionsView != null)
                    sessionsView.Filter = item =>
                        !(GetProp(item, "Id") is int id && coverage.HiddenSessionIds.Contains(id));
            }
            else
            {
                view.Filter = null;
                if (sessionsView != null)
                    sessionsView.Filter = null;
            }
        }

        /// <summary>
        /// الأسنان المنتهية = (رقم السن، الدورة) لكل جلسة جارية أو معالجة مقترحة يحتوي اسمها على "end stage"
        /// </summary>
        private HashSet<(int Tooth, int Cycle)> GetFinishedTeeth()
        {
            using var context = App.ServiceProvider.GetService<ClinicContext>()!;

            var fromSessions = context.CurrentTreats
                .Where(c => c.Pid == patientInfo.Id && c.ToothNumber != null && c.CurrentTreat1 != null)
                .Select(c => new { c.ToothNumber, c.Cycle, c.CurrentTreat1 })
                .ToList()
                .Where(c => IsEndStage(c.CurrentTreat1))
                .Select(c => (c.ToothNumber!.Value, c.Cycle));

            var fromTreatments = context.Treatments
                .Where(t => t.Pid == patientInfo.Id && t.Tooth != null && t.Treatment1 != null)
                .Select(t => new { t.Tooth, t.Cycle, t.Treatment1 })
                .ToList()
                .Where(t => IsEndStage(t.Treatment1) && int.TryParse(t.Tooth, out _))
                .Select(t => (int.Parse(t.Tooth!), t.Cycle));

            return fromSessions.Concat(fromTreatments).ToHashSet();
        }

        /// <summary>
        /// نتيجة تغطية الدفعات المؤقتة (للعرض فقط - لا يتغير أي سجل في القاعدة)
        /// </summary>
        private sealed class PaymentCoverage
        {
            /// <summary>باقي الحساب على كل سن بعد التغطية (≥ 0)</summary>
            public Dictionary<(int Tooth, int Cycle), decimal> Balances { get; } = new();
            /// <summary>الأسنان المنتهية التي غُطيت بالكامل → تُخفى</summary>
            public HashSet<(int Tooth, int Cycle)> HideableTeeth { get; } = new();
            /// <summary>الجلسات (Id) التي استُخدمت دفعتها كاملة لتغطية أسنان مخفية → تُخفى</summary>
            public HashSet<int> HiddenSessionIds { get; } = new();
        }

        /// <summary>
        /// تغطية الأسنان بالدفعات مؤقتاً، لكل دورة على حدة:
        /// 1) تكلفة كل سن = مجموع أسعار معالجاته المقترحة.
        /// 2) تُجمع دفعات الدورة جلسةً جلسة (جلسات الأسنان المنتهية أولاً، ثم الأقدم تاريخاً)
        ///    بغض النظر عن رقم السن المسجل في الجلسة.
        /// 3) تُغطّى الأسنان المنتهية (end stage) أولاً، ثم بقية الأسنان، والأقدم معالجةً أولاً.
        /// 4) السن المنتهي المغطى بالكامل يُخفى، وكذلك كل جلسة استُخدمت دفعتها كاملة له
        ///    وجلسات هذا السن التي بدون دفعة. مبلغ الدفعة وتاريخها يبقيان في القاعدة كما هما.
        /// </summary>
        private PaymentCoverage ComputePaymentCoverage()
        {
            var result = new PaymentCoverage();
            using var context = App.ServiceProvider.GetService<ClinicContext>()!;

            var firstTreatmentId = new Dictionary<(int Tooth, int Cycle), int>();
            foreach (var t in context.Treatments
                         .Where(t => t.Pid == patientInfo.Id)
                         .Select(t => new { t.Id, t.Tooth, t.Cycle, t.Price })
                         .ToList())
            {
                // معالجة بدون رقم سن صحيح لا تدخل في أرصدة الأسنان
                if (!int.TryParse(t.Tooth?.Trim(), out int tooth)) continue;
                var key = (tooth, t.Cycle);
                result.Balances[key] = result.Balances.GetValueOrDefault(key) + (t.Price ?? 0);
                if (!firstTreatmentId.TryGetValue(key, out int first) || t.Id < first)
                    firstTreatmentId[key] = t.Id;
            }

            var sessions = context.CurrentTreats
                .Where(c => c.Pid == patientInfo.Id)
                .Select(c => new { c.Id, c.ToothNumber, c.Cycle, c.PaidAmount, c.TreatDate })
                .ToList();

            var finished = GetFinishedTeeth();

            foreach (int cycle in result.Balances.Keys.Select(k => k.Cycle)
                         .Concat(sessions.Select(s => s.Cycle)).Distinct().ToList())
            {
                // قائمة الدفعات بترتيب الاستخدام
                var queue = sessions
                    .Where(s => s.Cycle == cycle && (s.PaidAmount ?? 0) > 0)
                    .OrderBy(s => s.ToothNumber is int tn && finished.Contains((tn, cycle)) ? 0 : 1)
                    .ThenBy(s => DateTime.TryParse(s.TreatDate, out var d) ? d : DateTime.MaxValue)
                    .ThenBy(s => s.Id)
                    .Select(s => new { s.Id, Remaining = (decimal)(s.PaidAmount ?? 0), PaidTeeth = new List<(int, int)>() })
                    .ToList();
                var remaining = queue.ToDictionary(q => q.Id, q => q.Remaining);

                var teethOrder = result.Balances.Keys
                    .Where(k => k.Cycle == cycle && result.Balances[k] > 0)
                    .OrderBy(k => finished.Contains(k) ? 0 : 1)          // المنتهية أولاً
                    .ThenBy(k => firstTreatmentId.GetValueOrDefault(k))  // ثم الأقدم
                    .ToList();

                int qi = 0;
                foreach (var key in teethOrder)
                {
                    while (result.Balances[key] > 0 && qi < queue.Count)
                    {
                        var s = queue[qi];
                        decimal use = Math.Min(remaining[s.Id], result.Balances[key]);
                        remaining[s.Id] -= use;
                        result.Balances[key] -= use;
                        s.PaidTeeth.Add(key);
                        if (remaining[s.Id] <= 0) qi++;
                    }
                }

                // الأسنان المنتهية المغطاة بالكامل
                foreach (var f in finished.Where(f => f.Cycle == cycle && result.Balances.GetValueOrDefault(f) <= 0))
                    result.HideableTeeth.Add(f);

                // جلسة تُخفى إذا استُخدمت دفعتها كاملة وكل ما غطته أسنان مخفية
                foreach (var s in queue)
                    if (remaining[s.Id] <= 0 && s.PaidTeeth.Count > 0 && s.PaidTeeth.All(result.HideableTeeth.Contains))
                        result.HiddenSessionIds.Add(s.Id);

                // جلسات السن المخفي التي بدون دفعة (مثل جلسة end stage) تُخفى أيضاً
                foreach (var s in sessions.Where(s => s.Cycle == cycle && (s.PaidAmount ?? 0) <= 0
                                                      && s.ToothNumber is int tn && result.HideableTeeth.Contains((tn, cycle))))
                    result.HiddenSessionIds.Add(s.Id);
            }

            return result;
        }

        private Dictionary<(int Tooth, int Cycle), decimal> GetToothBalances() => ComputePaymentCoverage().Balances;

        /// <summary>
        /// الأسنان التي تُخفى = منتهية (end stage) ومغطاة بالكامل من دفعات الدورة
        /// </summary>
        private HashSet<(int Tooth, int Cycle)> GetHideableTeeth() => ComputePaymentCoverage().HideableTeeth;

        /// <summary>
        /// إضافة " end stage" إلى آخر الاسم (إن لم تكن موجودة)
        /// </summary>
        private static string AddEndStage(string? name)
        {
            string text = name?.Trim() ?? "";
            if (IsEndStage(text)) return text;
            return string.IsNullOrEmpty(text) ? EndStageMarker : $"{text} {EndStageMarker}";
        }

        /// <summary>
        /// إزالة end stage بأي صيغة (End Stage / endstage / end-stage) من الاسم
        /// </summary>
        internal static string RemoveEndStage(string? name)
        {
            string text = System.Text.RegularExpressions.Regex.Replace(
                name ?? "", @"end[\s\-_]*stage", " ", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            return System.Text.RegularExpressions.Regex.Replace(text, @"\s{2,}", " ").Trim();
        }

        private bool _syncingEndStage;

        /// <summary>
        /// اختيار/إلغاء خانة end stage يضيف/يزيل العبارة في حقل اسم الجلسة فوراً
        /// </summary>
        private void EndStageCheckBox_Changed(object sender, RoutedEventArgs e)
        {
            if (_syncingEndStage || SessionNameTextBox == null) return;
            _syncingEndStage = true;
            try
            {
                SessionNameTextBox.Text = EndStageCheckBox.IsChecked == true
                    ? AddEndStage(SessionNameTextBox.Text)
                    : RemoveEndStage(SessionNameTextBox.Text);
                SessionNameTextBox.CaretIndex = SessionNameTextBox.Text.Length;
            }
            finally
            {
                _syncingEndStage = false;
            }
        }

        /// <summary>
        /// كتابة/حذف end stage يدوياً في اسم الجلسة يحدّث حالة الخانة
        /// </summary>
        private void SessionNameTextBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_syncingEndStage || EndStageCheckBox == null) return;
            _syncingEndStage = true;
            try
            {
                EndStageCheckBox.IsChecked = IsEndStage(SessionNameTextBox.Text);
            }
            finally
            {
                _syncingEndStage = false;
            }
        }

        private static string EndStageMenuHeader(bool isEndStage) =>
            isEndStage ? "↩️ إزالة end stage" : "✅ إضافة end stage";

        // تغيير نص الأمر حسب حالة البطاقة المحددة (إضافة / إزالة)
        private void TreatmentContextMenu_Opened(object sender, RoutedEventArgs e)
        {
            var item = TreatmentListView.SelectedItem;
            TreatmentEndStageMenuItem.IsEnabled = item != null;
            TreatmentEndStageMenuItem.Header = EndStageMenuHeader(item != null && IsEndStage(GetProp(item, "Treatment1") as string));
        }

        private void SessionContextMenu_Opened(object sender, RoutedEventArgs e)
        {
            var item = CurrentTreatListView.SelectedItem;
            SessionEndStageMenuItem.IsEnabled = item != null;
            SessionEndStageMenuItem.Header = EndStageMenuHeader(item != null && IsEndStage(GetProp(item, "CurrentTreat1") as string));
        }

        private void TreatmentEndStageMenuItem_Click(object sender, RoutedEventArgs e)
        {
            if (TreatmentListView.SelectedItem is not { } item || GetProp(item, "Id") is not int id) return;
            string? name = GetProp(item, "Treatment1") as string;
            SaveInlineEdit("TreatmentName", id, IsEndStage(name) ? RemoveEndStageOrDefault(name) : AddEndStage(name));
        }

        private void SessionEndStageMenuItem_Click(object sender, RoutedEventArgs e)
        {
            if (CurrentTreatListView.SelectedItem is not { } item || GetProp(item, "Id") is not int id) return;
            string? name = GetProp(item, "CurrentTreat1") as string;
            SaveInlineEdit("SessionName", id, IsEndStage(name) ? RemoveEndStageOrDefault(name) : AddEndStage(name));
        }

        // الاسم لا يمكن أن يكون فارغاً؛ إذا كان الاسم "end stage" فقط نستبدله بـ "جلسة"
        private static string RemoveEndStageOrDefault(string? name)
        {
            string cleaned = RemoveEndStage(name);
            return string.IsNullOrEmpty(cleaned) ? "جلسة" : cleaned;
        }

        /// <summary>
        /// من خريطة الأسنان: إضافة/إزالة end stage لكل المعالجات المقترحة لهذا السن في الدورة المحددة
        /// </summary>
        private void ToggleToothEndStage(int toothNumber, int cycle, bool finish)
        {
            using var context = App.ServiceProvider.GetService<ClinicContext>()!;
            string tooth = toothNumber.ToString();
            var treatments = context.Treatments
                .Where(t => t.Pid == patientInfo.Id && t.Cycle == cycle && t.Tooth == tooth)
                .ToList();

            if (finish && treatments.Count == 0)
            {
                MessageBox.Show($"لا توجد معالجات مقترحة للسن {toothNumber} في الدورة {cycle}.\n" +
                                "أضف معالجة أولاً، أو أضف جلسة جارية مع اختيار end stage.",
                    "تنبيه", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            foreach (var t in treatments)
                t.Treatment1 = finish ? AddEndStage(t.Treatment1) : RemoveEndStageOrDefault(t.Treatment1);

            // الإلغاء يشمل أيضاً جلسات هذا السن في نفس الدورة
            if (!finish)
            {
                var sessions = context.CurrentTreats
                    .Where(c => c.Pid == patientInfo.Id && c.Cycle == cycle && c.ToothNumber == toothNumber)
                    .ToList()
                    .Where(c => IsEndStage(c.CurrentTreat1));
                foreach (var s in sessions)
                    s.CurrentTreat1 = RemoveEndStageOrDefault(s.CurrentTreat1);
            }

            context.SaveChanges();
            LoadTreatmentsAndTeethImages(cycle);
            UpdateFinancialSummary(); // الأرقام تتغير عند إخفاء الأسنان المنتهية
        }

        /// <summary>
        /// يقبل: end stage / End Stage / endstage / end-stage
        /// </summary>
        internal static bool IsEndStage(string? sessionName)
        {
            if (string.IsNullOrWhiteSpace(sessionName)) return false;
            string normalized = new string(sessionName.Where(char.IsLetter).ToArray()).ToLowerInvariant();
            return normalized.Contains(EndStageMarker.Replace(" ", ""));
        }

        /// <summary>
        /// عنوان واضح لكل مجموعة: "🦷 السن 16" / "📅 2026-11-30" / "🔄 الدورة 2"
        /// </summary>
        private sealed class GroupLabelConverter : IValueConverter
        {
            private readonly string _groupBy;
            public GroupLabelConverter(string groupBy) => _groupBy = groupBy;

            public object Convert(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture)
            {
                string text = value?.ToString()?.Trim() ?? "";
                return _groupBy switch
                {
                    "Tooth" => string.IsNullOrEmpty(text) ? "🦷 بدون سن" : $"🦷 السن {text}",
                    "TreatDate" => string.IsNullOrEmpty(text) ? "📅 بدون تاريخ" : $"📅 {text}",
                    "Cycle" => $"🔄 الدورة {text}",
                    _ => text
                };
            }

            public object ConvertBack(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture)
                => throw new NotSupportedException();
        }

        #endregion

        #region التعديل المباشر على البطاقات (الاسم / السعر / التاريخ)

        private System.Windows.Controls.Primitives.Popup? _inlinePopup;

        // منع تحديد البطاقة عند النقر على حقل قابل للتعديل
        // (تحديد بطاقة المعالجة يغيّر الدورة ويعيد تحميل القائمة)
        private void InlineEdit_SuppressSelection(object sender, MouseButtonEventArgs e) => e.Handled = true;

        /// <summary>
        /// النقر على حقل داخل بطاقة معالجة/جلسة يفتح محرراً صغيراً بجانبه.
        /// Tag يحدد الحقل: TreatmentName/Price/Date/Tooth/Cycle, SessionName/Paid/Date/Tooth
        /// الفتح عند رفع الزر حتى لا تُغلق النافذة المنبثقة فوراً بحدث الرفع
        /// </summary>
        private void InlineEdit_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (sender is not FrameworkElement target || target.Tag is not string field || target.DataContext == null)
                return;

            e.Handled = true;

            object item = target.DataContext;
            if (GetProp(item, "Id") is not int id) return;

            if (_inlinePopup != null) _inlinePopup.IsOpen = false;

            var popup = new System.Windows.Controls.Primitives.Popup
            {
                PlacementTarget = target,
                Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom,
                StaysOpen = false,
                AllowsTransparency = true,
                PopupAnimation = System.Windows.Controls.Primitives.PopupAnimation.Fade
            };

            var frame = new Border
            {
                Background = Brushes.White,
                BorderBrush = new SolidColorBrush(Color.FromRgb(0x15, 0x65, 0xC0)),
                BorderThickness = new Thickness(2),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(8),
                Margin = new Thickness(0, 4, 8, 8),
                FlowDirection = FlowDirection.RightToLeft,
                Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 10, ShadowDepth = 2, Opacity = 0.3 }
            };
            popup.Child = frame;

            bool isDate = field.EndsWith("Date");
            if (field == "SessionNextVisitDate")
            {
                // الموعد القادم المحفوظ مع الجلسة: تقويم + ساعة (الأوقات المحجوزة معطلة) + حفظ + إزالة
                DateTime? currentNext = Helpers.NextVisitHelper.Parse(GetProp(item, "NextVisit") as string);
                TimeSpan? currentTime = currentNext is DateTime cn && Helpers.NextVisitHelper.HasTime(cn) ? cn.TimeOfDay : null;
                var nextCalendar = new Calendar
                {
                    SelectedDate = currentNext?.Date,
                    DisplayDate = currentNext ?? DateTime.Today
                };
                var timeCombo = new ComboBox { Margin = new Thickness(0, 6, 0, 0), Height = 30, FontSize = 14, MaxDropDownHeight = 300 };
                NextVisitPicker.FillTimeItems(timeCombo, nextCalendar.SelectedDate, currentTime, patientInfo.Id, true);
                nextCalendar.SelectedDatesChanged += (_, __) =>
                {
                    var keep = (timeCombo.SelectedItem as ComboBoxItem)?.Tag as TimeSpan?;
                    NextVisitPicker.FillTimeItems(timeCombo, nextCalendar.SelectedDate, keep, patientInfo.Id, true);
                    // الساعة السابقة محجوزة في اليوم الجديد: تُترك بدون ساعة
                    if ((timeCombo.SelectedItem as ComboBoxItem)?.IsEnabled == false) timeCombo.SelectedIndex = 0;
                };
                nextCalendar.PreviewMouseUp += (_, __) => { if (Mouse.Captured is System.Windows.Controls.Primitives.CalendarItem) Mouse.Capture(null); };

                var saveNext = new Button
                {
                    Content = "✔ حفظ الموعد",
                    Margin = new Thickness(0, 6, 0, 0),
                    Padding = new Thickness(10, 4, 10, 4),
                    Foreground = Brushes.White,
                    Background = new SolidColorBrush(Color.FromRgb(0x05, 0x96, 0x69)),
                    BorderThickness = new Thickness(0),
                    Cursor = Cursors.Hand
                };
                saveNext.Click += (_, __) =>
                {
                    if (nextCalendar.SelectedDate is not DateTime picked) return;
                    var time = (timeCombo.SelectedItem as ComboBoxItem)?.Tag as TimeSpan?;
                    var when = picked.Date + (time ?? TimeSpan.Zero);
                    if (Helpers.NextVisitHelper.FindConflict(when, patientInfo.Id) is string other)
                    {
                        MessageBox.Show(
                            $"الساعة {Helpers.NextVisitHelper.FormatTime(when.TimeOfDay)} محجوزة في هذا اليوم للمريض {other}.\nاختر ساعة أخرى.",
                            "موعد محجوز", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }
                    popup.IsOpen = false;
                    SaveInlineEdit(field, id, Helpers.NextVisitHelper.Format(when)!);
                };

                var panel = new StackPanel();
                panel.Children.Add(nextCalendar);
                panel.Children.Add(timeCombo);
                panel.Children.Add(saveNext);
                if (currentNext != null)
                {
                    var remove = new Button
                    {
                        Content = "✖ إزالة الموعد",
                        Margin = new Thickness(0, 6, 0, 0),
                        Padding = new Thickness(10, 4, 10, 4),
                        Foreground = Brushes.White,
                        Background = new SolidColorBrush(Color.FromRgb(0xB9, 0x1C, 0x1C)),
                        BorderThickness = new Thickness(0),
                        Cursor = Cursors.Hand
                    };
                    remove.Click += (_, __) =>
                    {
                        popup.IsOpen = false;
                        SaveInlineEdit(field, id, "");
                    };
                    panel.Children.Add(remove);
                }
                frame.Child = panel;
            }
            else if (isDate)
            {
                // اختيار التاريخ من تقويم - يُحفظ فور الاختيار
                string? current = GetProp(item, "TreatDate") as string;
                var calendar = new Calendar
                {
                    SelectedDate = DateTime.TryParse(current, out var d) ? d : DateTime.Today,
                    DisplayDate = DateTime.TryParse(current, out var d2) ? d2 : DateTime.Today
                };
                calendar.SelectedDatesChanged += (_, __) =>
                {
                    if (calendar.SelectedDate is not DateTime picked) return;
                    // الحفاظ على صيغة الفاصل المستخدمة في السجل الأصلي
                    string sep = current != null && current.Contains('/') ? "/" : "-";
                    string formatted = picked.ToString($"yyyy{sep}MM{sep}dd");
                    // الحفاظ على الساعة المسجلة مع تاريخ الجلسة (إن وُجدت)
                    if (current != null && current.Contains(':') && DateTime.TryParse(current, out var old))
                        formatted += " " + old.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);
                    popup.IsOpen = false;
                    SaveInlineEdit(field, id, formatted);
                };
                // التقويم يلتقط الفأرة بعد النقر - تحريرها حتى تعمل الأزرار الأخرى
                calendar.PreviewMouseUp += (_, __) => { if (Mouse.Captured is System.Windows.Controls.Primitives.CalendarItem) Mouse.Capture(null); };
                frame.Child = calendar;
            }
            else
            {
                string currentText = field switch
                {
                    "TreatmentName" => Localization.Loc.Data(GetProp(item, "Treatment1") as string),
                    "SessionName" => Localization.Loc.Data(GetProp(item, "CurrentTreat1") as string),
                    "TreatmentPrice" => Convert.ToDecimal(GetProp(item, "Price") ?? 0m).ToString("0.##"),
                    "SessionPaid" => GetProp(item, "PaidAmount")?.ToString() ?? "",
                    "TreatmentTooth" => GetProp(item, "Tooth") as string ?? "",
                    "SessionTooth" => Helpers.JawSession.Label(GetProp(item, "ToothNumber") as int?),
                    "TreatmentCycle" => GetProp(item, "Cycle")?.ToString() ?? "",
                    _ => ""
                };

                bool isTooth = field.EndsWith("Tooth") || field.EndsWith("Cycle");
                bool isNumber = isTooth || field is "TreatmentPrice" or "SessionPaid";
                var box = new TextBox
                {
                    Text = currentText,
                    MinWidth = isTooth ? 70 : isNumber ? 120 : 220,
                    MaxLength = isTooth ? 2 : 0,
                    FontSize = 14,
                    Height = 32,
                    Padding = new Thickness(6, 2, 6, 2),
                    VerticalContentAlignment = VerticalAlignment.Center,
                    FlowDirection = isNumber ? FlowDirection.LeftToRight : FlowDirection.RightToLeft
                };
                var ok = new Button
                {
                    Content = "✔",
                    Width = 32,
                    Height = 32,
                    Margin = new Thickness(6, 0, 0, 0),
                    FontWeight = FontWeights.Bold,
                    Foreground = Brushes.White,
                    Background = new SolidColorBrush(Color.FromRgb(0x2E, 0x7D, 0x32)),
                    BorderThickness = new Thickness(0),
                    ToolTip = "حفظ (Enter)"
                };

                void commit()
                {
                    string value = box.Text.Trim();
                    if (value == currentText) { popup.IsOpen = false; return; }
                    if (field is "TreatmentName" or "SessionName") value = Localization.Loc.ToStored(value);
                    if (SaveInlineEdit(field, id, value))
                        popup.IsOpen = false;
                    else
                    {
                        box.Focus();
                        box.SelectAll();
                    }
                }

                ok.Click += (_, __) => commit();
                box.KeyDown += (_, ke) =>
                {
                    if (ke.Key == Key.Enter) { commit(); ke.Handled = true; }
                    else if (ke.Key == Key.Escape) { popup.IsOpen = false; ke.Handled = true; }
                };

                var row = new StackPanel { Orientation = Orientation.Horizontal };
                row.Children.Add(box);
                row.Children.Add(ok);
                frame.Child = new StackPanel
                {
                    Children =
                    {
                        row,
                        new TextBlock
                        {
                            Text = "Enter للحفظ • Esc للإلغاء",
                            FontSize = 11,
                            Foreground = Brushes.Gray,
                            Margin = new Thickness(0, 4, 0, 0)
                        }
                    }
                };
                popup.Opened += (_, __) =>
                {
                    box.Focus();
                    Keyboard.Focus(box);
                    box.SelectAll();
                };
            }

            _inlinePopup = popup;
            popup.IsOpen = true;
        }

        /// <summary>
        /// حفظ قيمة حقل واحد في قاعدة البيانات ثم تحديث البطاقات والملخص المالي
        /// </summary>
        private bool SaveInlineEdit(string field, int id, string value)
        {
            using var context = App.ServiceProvider.GetService<ClinicContext>()!;
            bool cycleChanged = false;
            bool sessionNextVisitChanged = false;

            if (field.StartsWith("Treatment"))
            {
                var t = context.Treatments.FirstOrDefault(x => x.Id == id);
                if (t == null) return true;

                switch (field)
                {
                    case "TreatmentName":
                        if (string.IsNullOrWhiteSpace(value)) { WarnInline("اسم المعالجة لا يمكن أن يكون فارغاً."); return false; }
                        t.Treatment1 = value;
                        break;
                    case "TreatmentPrice":
                        if (!decimal.TryParse(value.Replace(",", ""), out var price) || price < 0) { WarnInline("يرجى إدخال سعر صحيح."); return false; }
                        t.Price = price;
                        break;
                    case "TreatmentDate":
                        t.TreatDate = value;
                        break;
                    case "TreatmentTooth":
                        if (!IsValidToothNumber(value, out var tooth)) { WarnInline(ToothNumberHint); return false; }
                        t.Tooth = tooth.ToString();
                        break;
                    case "TreatmentCycle":
                        if (!int.TryParse(value, out var newCycle) || newCycle <= 0) { WarnInline("يرجى إدخال رقم دورة صحيح أكبر من 0."); return false; }
                        t.Cycle = newCycle;
                        cycleChanged = true;
                        break;
                }
            }
            else
            {
                var s = context.CurrentTreats.FirstOrDefault(x => x.Id == id);
                if (s == null) return true;

                switch (field)
                {
                    case "SessionName":
                        if (string.IsNullOrWhiteSpace(value)) { WarnInline("اسم الجلسة لا يمكن أن يكون فارغاً."); return false; }
                        s.CurrentTreat1 = value;
                        break;
                    case "SessionPaid":
                        if (string.IsNullOrWhiteSpace(value)) { s.PaidAmount = null; break; }
                        if (!int.TryParse(value.Replace(",", ""), out var paid) || paid < 0) { WarnInline("يرجى إدخال مبلغ صحيح (رقم صحيح بدون كسور)."); return false; }
                        s.PaidAmount = paid;
                        break;
                    case "SessionDate":
                        s.TreatDate = value;
                        break;
                    case "SessionNextVisitDate":
                        s.NextVisit = string.IsNullOrWhiteSpace(value) ? null : value;
                        sessionNextVisitChanged = true;
                        break;
                    case "SessionTooth":
                        // الجلسة يمكن أن تكون بدون سن (مثل التنظيف)
                        if (string.IsNullOrWhiteSpace(value)) { s.ToothNumber = null; break; }
                        if (Helpers.JawSession.KeyOf(value) is int jawKey) { s.ToothNumber = jawKey; break; }
                        if (!IsValidToothNumber(value, out var sTooth)) { WarnInline(ToothNumberHint + "\nأو اكتب: الفكين / فك علوي / فك سفلي، أو اتركه فارغاً لجلسة بدون سن."); return false; }
                        s.ToothNumber = sTooth;
                        break;
                }
            }

            context.SaveChanges();

            // تعديل موعد آخر جلسة مسجلة للمريض = تعديل موعده القادم أيضاً (رأس الصفحة والنافذة الرئيسية)
            if (sessionNextVisitChanged)
            {
                int latestSessionId = context.CurrentTreats
                    .Where(c => c.Pid == patientInfo.Id)
                    .Max(c => (int?)c.Id) ?? 0;
                if (latestSessionId == id)
                {
                    var date = Helpers.NextVisitHelper.Parse(value);
                    SaveNextVisit(date);
                    ShowNextVisit(date);
                }
            }

            // تحديث قائمة الدورات إذا ظهرت دورة جديدة (نفس سلوك "تعديل رقم الدورة")
            if (cycleChanged)
                RefreshCyclesComboBox();

            if (CycleComboBox.SelectedItem is int cycle)
                LoadTreatmentsAndTeethImages(cycle);
            UpdateFinancialSummary();
            return true;
        }

        private const string ToothNumberHint =
            "رقم السن غير صحيح.\nالأسنان الدائمة: 11-18، 21-28، 31-38، 41-48\nالأسنان اللبنية: 51-55، 61-65، 71-75، 81-85";

        /// <summary>
        /// التحقق من رقم السن حسب نظام FDI (دائمة ولبنية)
        /// </summary>
        private static bool IsValidToothNumber(string value, out int tooth)
        {
            if (!int.TryParse(value.Trim(), out tooth)) return false;
            int quadrant = tooth / 10, position = tooth % 10;
            return (quadrant is >= 1 and <= 4 && position is >= 1 and <= 8)
                || (quadrant is >= 5 and <= 8 && position is >= 1 and <= 5);
        }

        private static void WarnInline(string message) =>
            MessageBox.Show(message, "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);

        private static object? GetProp(object item, string name) =>
            item.GetType().GetProperty(name)?.GetValue(item);

        #endregion

        private Image CreateToothImage(int num)
        {
            // النقر والتلميح على الخلية الكاملة (CreateToothCell)
            return new Image
            {
                Width = 70,
                Height = 110,
                Margin = new Thickness(2),
                Source = GetToothImageSource(num)
            };
        }

        /// <summary>
        /// النقر بالزر الأيمن على سن في الخريطة: نافذة إضافة معالجة وتكلفة مباشرة
        /// </summary>
        private void ToothImage_MouseRightButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (sender is not FrameworkElement { Tag: int toothNumber }) return;
            e.Handled = true;

            if (!TryGetSelectedCycle(out int cycle)) return;

            // إذا كانت هناك أسنان محددة بـ Ctrl تُضاف المعالجة لها جميعاً (مع السن الذي نُقر عليه)
            var teeth = new SortedSet<int>(_multiSelectedTeeth) { toothNumber };
            OpenQuickTreatmentDialog(teeth.ToList(), cycle);
        }

        /// <summary>
        /// النقر بالزر الأيسر على سن في الخريطة: تسجيل إنجاز مرحلة عمل (جلسة) مع دفعة،
        /// مع خيار إنهاء معالجة السن (end stage)، أو إلغاء الإنهاء إذا كان السن منتهياً
        /// </summary>
        /// <summary>آخر سن تغيّر تحديده بنقرة (لاكتشاف النقر المزدوج في وضع التحديد)</summary>
        private int? _lastToggledTooth;

        /// <summary>سن نُقر عليه مرتين في وضع التحديد: تُفتح جلسة الأسنان المحددة عند رفع الزر</summary>
        private int? _pendingMultiSessionTooth;

        /// <summary>
        /// النقر المزدوج على سن أثناء تحديد عدة أسنان: جلسة عمل واحدة لكل الأسنان المحددة.
        /// النقرة الأولى غيّرت تحديد السن، فنُرجعه محدداً؛ والنافذة تُفتح عند رفع الزر الثاني.
        /// </summary>
        private void ToothImage_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ClickCount != 2 || sender is not FrameworkElement { Tag: int toothNumber }) return;
            if (_multiSelectedTeeth.Count == 0 && _lastToggledTooth != toothNumber) return;

            e.Handled = true;
            if (_multiSelectedTeeth.Add(toothNumber))
            {
                if (_toothCells.TryGetValue(toothNumber, out var cell))
                    ApplyToothSelectionLook(cell, true);
                UpdateToothSelectionBar();
            }
            _pendingMultiSessionTooth = toothNumber;
        }

        private void ToothImage_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (sender is not FrameworkElement { Tag: int toothNumber }) return;
            e.Handled = true;

            // رفع الزر الثاني من النقر المزدوج: جلسة لكل الأسنان المحددة
            if (_pendingMultiSessionTooth is int pending)
            {
                _pendingMultiSessionTooth = null;
                _lastToggledTooth = null;
                if (pending == toothNumber)
                    OpenMultiToothSession(toothNumber);
                return;
            }

            // Ctrl + نقر يبدأ التحديد المتعدد؛ وما دام هناك أسنان محددة فالنقر (مع Ctrl أو بدونه)
            // يضيف/يزيل السن من التحديد بدل فتح نافذة الجلسة. الإلغاء: زر "إلغاء التحديد" أو Esc
            if (IsCtrlDown() || _multiSelectedTeeth.Count > 0)
            {
                ToggleToothSelection(toothNumber);
                _lastToggledTooth = toothNumber;
                return;
            }
            _lastToggledTooth = null;

            if (!TryGetSelectedCycle(out int cycle)) return;

            // السن ضمن معالجة على فك كامل (تقويم / إعادة تأهيل): هل الجلسة للفك أم لهذا السن فقط؟
            var jawTreatments = JawTreatmentsCovering(toothNumber, cycle);
            if (jawTreatments.Count > 0)
            {
                int? target = AskSessionTarget(toothNumber, jawTreatments);
                if (target == null) return;
                if (Helpers.JawSession.IsJaw(target))
                {
                    OpenJawSession(target.Value, cycle, jawTreatments[target.Value]);
                    return;
                }
            }

            bool finished = GetFinishedTeeth().Contains((toothNumber, cycle));
            decimal? balance = GetToothBalances().TryGetValue((toothNumber, cycle), out var b) ? b : null;

            // المعالجات المقترحة لهذا السن في الدورة (اقتراحات لاسم المرحلة)
            List<string> names;
            using (var context = App.ServiceProvider.GetService<ClinicContext>()!)
            {
                string tooth = toothNumber.ToString();
                names = context.Treatments
                    .Where(t => t.Pid == patientInfo.Id && t.Cycle == cycle && t.Tooth == tooth)
                    .OrderBy(t => t.Id)
                    .Select(t => Localization.Loc.Data(t.Treatment1 ?? ""))
                    .ToList();
            }

            var dialog = new QuickSessionDialog(toothNumber, cycle, names, finished, balance,
                                                HeaderNextVisit.SelectedDate) { Owner = this, PatientId = patientInfo.Id };
            if (dialog.ShowDialog() != true) return;

            if (dialog.UnfinishRequested)
            {
                var answer = MessageBox.Show(
                    $"↩️ هل تريد إلغاء إنهاء معالجة السن {toothNumber} في الدورة {cycle}؟\n\n" +
                    "ستُزال عبارة end stage من معالجات هذا السن وجلساته في نفس الدورة.",
                    "تأكيد إلغاء الإنهاء",
                    MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No,
                    MessageBoxOptions.RtlReading);
                if (answer == MessageBoxResult.Yes)
                    ToggleToothEndStage(toothNumber, cycle, finish: false);
                return;
            }

            using (var context = App.ServiceProvider.GetService<ClinicContext>()!)
            {
                context.CurrentTreats.Add(new CurrentTreat
                {
                    Pid = patientInfo.Id,
                    Cycle = cycle,
                    ToothNumber = toothNumber,
                    CurrentTreat1 = dialog.IsEndStage ? AddEndStage(Localization.Loc.ToStored(dialog.SessionName)) : Localization.Loc.ToStored(dialog.SessionName),
                    PaidAmount = dialog.PaidAmount,
                    TreatDate = dialog.TreatDate,
                    NextVisit = SessionNextVisitValue(dialog.NextVisit)
                });
                context.SaveChanges();
            }

            // الموعد القادم المختار في نافذة الجلسة: يُحفظ ويُحدَّث في رأس الصفحة
            if (dialog.NextVisitChanged)
            {
                SaveNextVisit(dialog.NextVisit);
                ShowNextVisit(dialog.NextVisit);
            }

            LoadTreatmentsAndTeethImages(cycle);
            UpdateFinancialSummary();
        }

        /// <summary>
        /// معالجات الفك في هذه الدورة التي تشمل السن، مجمعة حسب رمز الفك (100/101/102) مع أسماء المعالجات
        /// </summary>
        private Dictionary<int, List<string>> JawTreatmentsCovering(int toothNumber, int cycle)
        {
            var result = new Dictionary<int, List<string>>();
            using var context = App.ServiceProvider.GetService<ClinicContext>()!;
            var jawNames = Helpers.JawSession.Names.Values.ToList();
            var rows = context.Treatments
                .Where(t => t.Pid == patientInfo.Id && t.Cycle == cycle && t.Tooth != null)
                .Select(t => new { t.Tooth, t.Treatment1 })
                .ToList();
            foreach (var t in rows)
            {
                if (Helpers.JawSession.KeyOf(t.Tooth) is not int key || !Helpers.JawSession.Covers(key, toothNumber)) continue;
                if (!result.TryGetValue(key, out var names)) result[key] = names = new List<string>();
                names.Add(Localization.Loc.Data(t.Treatment1 ?? ""));
            }
            return result;
        }

        /// <summary>
        /// اختيار مكان تسجيل الجلسة عندما يكون السن ضمن معالجة فك: على الفك كاملاً (الافتراضي) أو على السن فقط.
        /// يُرجع رمز الفك أو رقم السن، أو null عند الإلغاء
        /// </summary>
        private int? AskSessionTarget(int toothNumber, Dictionary<int, List<string>> jawTreatments)
        {
            int? result = null;
            var panel = new StackPanel { Margin = new Thickness(18) };
            panel.Children.Add(new TextBlock
            {
                Text = Localization.Loc.T($"السن {toothNumber} ضمن معالجة على الفك. أين تُسجَّل جلسة العمل؟"),
                FontSize = 16, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12)
            });

            var win = new Window
            {
                Title = Localization.Loc.T("تسجيل جلسة عمل"), Width = 460, SizeToContent = SizeToContent.Height,
                ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner, Owner = this,
                FlowDirection = FlowDirection.RightToLeft, ShowInTaskbar = false, Content = panel,
                Background = new SolidColorBrush(Color.FromRgb(0xF5, 0xF7, 0xFA))
            };

            Button Choice(string title, string detail, int value, bool primary)
            {
                var content = new StackPanel();
                content.Children.Add(new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeights.Bold });
                if (detail.Length > 0)
                    content.Children.Add(new TextBlock { Text = detail, FontSize = 12, Opacity = 0.85, TextWrapping = TextWrapping.Wrap });
                var button = new Button
                {
                    Content = content, Padding = new Thickness(12, 8, 12, 8), Margin = new Thickness(0, 0, 0, 8),
                    HorizontalContentAlignment = HorizontalAlignment.Right, Cursor = Cursors.Hand, IsDefault = primary,
                    Background = primary ? new SolidColorBrush(Color.FromRgb(0x4F, 0x46, 0xE5)) : Brushes.White,
                    Foreground = primary ? Brushes.White : new SolidColorBrush(Color.FromRgb(0x1F, 0x29, 0x37)),
                    BorderBrush = new SolidColorBrush(Color.FromRgb(0xC7, 0xD2, 0xFE))
                };
                button.Click += (_, __) => { result = value; win.DialogResult = true; };
                return button;
            }

            bool first = true;
            foreach (var kv in jawTreatments.OrderBy(k => k.Key))
            {
                string names = string.Join("، ", kv.Value.Distinct());
                panel.Children.Add(Choice(Localization.Loc.T($"😁 على {Helpers.JawSession.Names[kv.Key]}"), names, kv.Key, first));
                first = false;
            }
            panel.Children.Add(Choice(Localization.Loc.T($"🦷 على السن {toothNumber} فقط"), "", toothNumber, false));
            panel.Children.Add(new Button
            {
                Content = Localization.Loc.T("إلغاء"), IsCancel = true, Width = 100, Height = 32,
                HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 0)
            });

            return win.ShowDialog() == true ? result : null;
        }

        /// <summary>
        /// جلسة عمل على فك كامل (تقويم / إعادة تأهيل): جلسة واحدة برمز الفك بدل رقم سن،
        /// فلا تُسجل على السن الذي نُقر عليه ولا تتكرر على كل أسنان الفك
        /// </summary>
        private void OpenJawSession(int jawKey, int cycle, List<string> treatmentNames)
        {
            string jaw = Helpers.JawSession.Names[jawKey];
            var dialog = new QuickSessionDialog(jawKey, cycle, treatmentNames.Distinct(), false, null,
                                                HeaderNextVisit.SelectedDate) { Owner = this, PatientId = patientInfo.Id };
            dialog.TitleText.Text = Localization.Loc.T($"✔️ إنجاز مرحلة عمل على {jaw}");
            if (dialog.ShowDialog() != true || dialog.UnfinishRequested) return;

            using (var context = App.ServiceProvider.GetService<ClinicContext>()!)
            {
                string name = Localization.Loc.ToStored(dialog.SessionName);
                context.CurrentTreats.Add(new CurrentTreat
                {
                    Pid = patientInfo.Id,
                    Cycle = cycle,
                    ToothNumber = jawKey,
                    CurrentTreat1 = dialog.IsEndStage ? AddEndStage(name) : name,
                    PaidAmount = dialog.PaidAmount,
                    TreatDate = dialog.TreatDate,
                    NextVisit = SessionNextVisitValue(dialog.NextVisit)
                });
                context.SaveChanges();
            }

            if (dialog.NextVisitChanged)
            {
                SaveNextVisit(dialog.NextVisit);
                ShowNextVisit(dialog.NextVisit);
            }

            LoadTreatmentsAndTeethImages(cycle);
            UpdateFinancialSummary();
        }

        /// <summary>
        /// جلسة عمل واحدة لكل الأسنان المحددة: نفس الاسم والتاريخ (و end stage إن اختير)،
        /// والدفعة تُسجل على سن واحد فقط حتى لا يتكرر المبلغ في الحساب
        /// </summary>
        private void OpenMultiToothSession(int clickedTooth)
        {
            if (!TryGetSelectedCycle(out int cycle)) return;
            var teeth = _multiSelectedTeeth.ToList();
            if (teeth.Count == 0) return;

            var balances = GetToothBalances();
            decimal balance = teeth.Sum(t => balances.TryGetValue((t, cycle), out var b) && b > 0 ? b : 0);

            // اقتراحات اسم المرحلة: معالجات كل الأسنان المحددة في الدورة
            List<string> names;
            using (var context = App.ServiceProvider.GetService<ClinicContext>()!)
            {
                var toothTexts = teeth.Select(t => t.ToString()).ToList();
                names = context.Treatments
                    .Where(t => t.Pid == patientInfo.Id && t.Cycle == cycle && toothTexts.Contains(t.Tooth!))
                    .OrderBy(t => t.Id)
                    .Select(t => t.Treatment1 ?? "")
                    .ToList()
                    .Select(n => Localization.Loc.Data(n))
                    .ToList();
            }

            var dialog = new QuickSessionDialog(teeth, clickedTooth, cycle, names, balance,
                                                HeaderNextVisit.SelectedDate) { Owner = this, PatientId = patientInfo.Id };
            if (dialog.ShowDialog() != true) return;

            string name = Localization.Loc.ToStored(dialog.SessionName);
            if (dialog.IsEndStage) name = AddEndStage(name);
            int paidTooth = dialog.PaidTooth ?? clickedTooth;

            using (var context = App.ServiceProvider.GetService<ClinicContext>()!)
            {
                foreach (int tooth in teeth)
                {
                    context.CurrentTreats.Add(new CurrentTreat
                    {
                        Pid = patientInfo.Id,
                        Cycle = cycle,
                        ToothNumber = tooth,
                        CurrentTreat1 = name,
                        PaidAmount = tooth == paidTooth ? dialog.PaidAmount : null,
                        TreatDate = dialog.TreatDate,
                        NextVisit = SessionNextVisitValue(dialog.NextVisit)
                    });
                }
                context.SaveChanges();
            }

            if (dialog.NextVisitChanged)
            {
                SaveNextVisit(dialog.NextVisit);
                ShowNextVisit(dialog.NextVisit);
            }

            ClearToothSelection();
            LoadTreatmentsAndTeethImages(cycle);
            UpdateFinancialSummary();
        }

        /// <summary>
        /// الموعد الذي يُحفظ مع الجلسة الجديدة: الموعد القادم الحالي إن كان اليوم أو بعده
        /// (موعد فات لا معنى لربطه بجلسة جديدة)
        /// </summary>
        private static string? SessionNextVisitValue(DateTime? next) =>
            next is DateTime d && d.Date >= DateTime.Today ? Helpers.NextVisitHelper.Format(d) : null;

        /// <summary>كل أدوات الموعد القادم في الصفحة (تعرض القيمة نفسها)</summary>
        private NextVisitPicker[] NextVisitPickers =>
            new[] { HeaderNextVisit, AddSessionNextVisit, EditSessionNextVisit };

        private void NextVisitPicker_DateChanged(object? sender, EventArgs e)
        {
            if (sender is not NextVisitPicker picker) return;
            SaveNextVisit(picker.SelectedDate);
            ShowNextVisit(picker.SelectedDate);
        }

        /// <summary>عرض الموعد القادم في كل الأدوات (بدون حفظ)</summary>
        private void ShowNextVisit(DateTime? date)
        {
            foreach (var picker in NextVisitPickers)
                picker.SelectedDate = date;
        }

        /// <summary>
        /// بعد حذف جلسة: يُلغى الموعد القادم للمريض مباشرة (بدون سؤال)
        /// لأن الموعد غالباً حُدد مع تلك الجلسة
        /// </summary>
        private void CancelNextVisit()
        {
            if (HeaderNextVisit.SelectedDate == null) return;
            SaveNextVisit(null);
            ShowNextVisit(null);
        }

        private void SaveNextVisit(DateTime? date)
        {
            try
            {
                Helpers.NextVisitHelper.Save(patientInfo.Id, date, patientInfo);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"تعذر حفظ الموعد القادم: {ex.Message}", "خطأ",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private bool TryGetSelectedCycle(out int cycle)
        {
            if (CycleComboBox.SelectedItem is int c && c != 0)
            {
                cycle = c;
                return true;
            }

            cycle = 0;
            MessageBox.Show("يرجى اختيار دورة علاجية محددة أولاً (وليس 'كل الدورات').",
                "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }

        /// <summary>
        /// نافذة إضافة معالجة وتكلفتها مباشرة لسن محدد
        /// </summary>
        private void OpenQuickTreatmentDialog(IReadOnlyList<int> teeth, int cycle)
        {
            using var context = App.ServiceProvider.GetService<ClinicContext>()!;

            // كل المعالجات من قوائم الأسعار الخمس
            var catalog = context.List1s.Select(x => new { x.Name, x.Price, x.TreatmentCode }).ToList()
                .Concat(context.List2s.Select(x => new { x.Name, x.Price, x.TreatmentCode }).ToList())
                .Concat(context.List3s.Select(x => new { x.Name, x.Price, x.TreatmentCode }).ToList())
                .Concat(context.List4s.Select(x => new { x.Name, x.Price, x.TreatmentCode }).ToList())
                .Concat(context.List5s.Select(x => new { x.Name, x.Price, x.TreatmentCode }).ToList())
                .Concat(context.List6s.Select(x => new { x.Name, x.Price, x.TreatmentCode }).ToList())
                .Concat(context.List7s.Select(x => new { x.Name, x.Price, x.TreatmentCode }).ToList())
                .Concat(context.List8s.Select(x => new { x.Name, x.Price, x.TreatmentCode }).ToList())
                .Where(x => !string.IsNullOrWhiteSpace(x.Name))
                .Select(x => new QuickTreatmentDialog.CatalogItem
                {
                    Name = Localization.Loc.Data(x.Name!.Trim()),
                    Price = Convert.ToDecimal(x.Price ?? 0),
                    Code = x.TreatmentCode?.ToString()?.Trim() ?? ""
                })
                .ToList();

            var dialog = new QuickTreatmentDialog(teeth, cycle, catalog) { Owner = this };
            if (dialog.ShowDialog() != true) return;

            // نفس المعالجة والتكلفة لكل سن محدد (صف مستقل لكل سن)
            string date = DateTime.Now.ToString("yyyy-MM-dd");
            foreach (int toothNumber in teeth)
            {
                context.Treatments.Add(new Treatment
                {
                    Pid = patientInfo.Id,
                    Tooth = toothNumber.ToString(),
                    Treatment1 = Localization.Loc.ToStored(dialog.TreatmentName),
                    Price = dialog.Price,
                    TreatmentCode = dialog.TreatmentCode,
                    Cycle = cycle,
                    TreatDate = date
                });
            }
            context.SaveChanges();

            _multiSelectedTeeth.Clear(); // تُعاد رسم الخريطة بعد قليل بدون تحديد
            UpdateToothSelectionBar();
            LoadTreatmentsAndTeethImages(cycle);
            UpdateFinancialSummary();
        }

        private string GetTreatmentSpecificImagePath(int toothNumber, string treatmentCodeSegment)
        {
            string baseDir = "treatments/";
            string imgName = "";

            // جسر كامل على زرعات: fullarch<عدد> → السن الذي هو موقع زرعة يأخذ fullarch_imp والباقي fullarch
            if (TryParseFullArch(treatmentCodeSegment, out int implantCount))
                treatmentCodeSegment = FullArchImplantSites(implantCount, toothNumber < 30).Contains(toothNumber)
                    ? "fullarch_imp" : "fullarch";

            // صورة خاصة بهذا السن تحديداً تغلب صورة المجموعة (مثل مواقع زرعات All-on-4 / All-on-6):
            // tooth_16.png للسن 16 وحده (لأن 16.png هي صورة مجموعة 16/17/18)، أو 12.png لسن ليس اسم مجموعة
            string codeDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, baseDir, treatmentCodeSegment);
            foreach (string exact in new[] { $"tooth_{toothNumber}.png", $"{toothNumber}.png" })
            {
                string exactPath = Path.Combine(codeDir, exact);
                if (File.Exists(exactPath))
                    return exactPath;
            }

            if (new[] { 11, 12, 21, 22 }.Contains(toothNumber)) imgName = "11.png";
            else if (new[] { 13, 14, 15, 23, 24, 25 }.Contains(toothNumber)) imgName = "13.png";
            else if (new[] { 16, 17, 18, 26, 27, 28 }.Contains(toothNumber)) imgName = "16.png";
            else if (new[] { 31, 32, 41, 42 }.Contains(toothNumber)) imgName = "41.png";
            else if (new[] { 33, 34, 35, 43, 44, 45 }.Contains(toothNumber)) imgName = "43.png";
            else if (new[] { 36, 37, 38, 46, 47, 48 }.Contains(toothNumber)) imgName = "46.png";
            else imgName = "11.png";

            string imagePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, baseDir, treatmentCodeSegment, imgName);

            if (!File.Exists(imagePath))
            {
                return GetDefaultImagePath(toothNumber);
            }
            return imagePath;
        }

        private BitmapSource CreateLayeredToothImage(int toothNumber, List<string> treatmentCodeSegments)
        {
            if (treatmentCodeSegments == null || !treatmentCodeSegments.Any())
            {
                return new BitmapImage(new Uri(GetDefaultImagePath(toothNumber), UriKind.RelativeOrAbsolute));
            }

            List<BitmapImage> treatmentImages = new List<BitmapImage>();
            foreach (string segment in treatmentCodeSegments)
            {
                string imagePath = GetTreatmentSpecificImagePath(toothNumber, segment);
                if (File.Exists(imagePath))
                {
                    BitmapImage img = new BitmapImage();
                    img.BeginInit();
                    img.UriSource = new Uri(imagePath, UriKind.RelativeOrAbsolute);
                    img.CacheOption = BitmapCacheOption.OnLoad;
                    img.EndInit();
                    img.Freeze();
                    treatmentImages.Add(img);
                }
            }

            if (!treatmentImages.Any())
            {
                return new BitmapImage(new Uri(GetDefaultImagePath(toothNumber), UriKind.RelativeOrAbsolute));
            }

            DrawingVisual drawingVisual = new DrawingVisual();
            using (DrawingContext drawingContext = drawingVisual.RenderOpen())
            {
                int width = (int)treatmentImages.First().PixelWidth;
                int height = (int)treatmentImages.First().PixelHeight;

                foreach (BitmapImage img in treatmentImages)
                {
                    drawingContext.DrawImage(img, new Rect(0, 0, width, height));
                }
            }

            RenderTargetBitmap renderBitmap = new RenderTargetBitmap(
                (int)treatmentImages.First().PixelWidth,
                (int)treatmentImages.First().PixelHeight,
                96, 96,
                PixelFormats.Pbgra32);
            renderBitmap.Render(drawingVisual);

            return renderBitmap;
        }

        private BitmapSource GetToothImageSource(int toothNumber)
        {
            if (teethTreatmentCodesForImages.TryGetValue(toothNumber, out List<string> treatmentCodeSegments) && treatmentCodeSegments.Any())
            {
                return CreateLayeredToothImage(toothNumber, treatmentCodeSegments);
            }
            else
            {
                return new BitmapImage(new Uri(GetDefaultImagePath(toothNumber), UriKind.RelativeOrAbsolute));
            }
        }

        private string GetDefaultImagePath(int toothNumber)
        {
            string baseDir = "treatments/normal/";
            string imgName = "";

            if (new[] { 11, 12, 21, 22 }.Contains(toothNumber)) imgName = "11.png";
            else if (new[] { 13, 14, 15, 23, 24, 25 }.Contains(toothNumber)) imgName = "13.png";
            else if (new[] { 16, 17, 18, 26, 27, 28 }.Contains(toothNumber)) imgName = "16.png";
            else if (new[] { 31, 32, 41, 42 }.Contains(toothNumber)) imgName = "41.png";
            else if (new[] { 33, 34, 35, 43, 44, 45 }.Contains(toothNumber)) imgName = "43.png";
            else if (new[] { 36, 37, 38, 46, 47, 48 }.Contains(toothNumber)) imgName = "46.png";
            else imgName = "11.png";

            return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, baseDir, imgName);
        }

        // ===== شريط الإعلان فوق خريطة الأسنان =====
        private Uri? _adLink;

        private async void LoadAdAsync()
        {
            try
            {
                var ad = await Services.AdService.PickAsync();
                if (ad == null || !IsLoaded) return;

                AdText.Text = Localization.Loc.IsEnglish && !string.IsNullOrWhiteSpace(ad.TextEn) ? ad.TextEn : ad.Text;
                _adLink = Services.AdService.SafeUri(ad.Link);
                AdBanner.Cursor = _adLink != null ? Cursors.Hand : Cursors.Arrow;
                AdBanner.ToolTip = _adLink?.Host;

                if (!string.IsNullOrWhiteSpace(ad.Color))
                {
                    try { AdBanner.Background = (Brush)new BrushConverter().ConvertFromString(ad.Color.Trim())!; }
                    catch { /* لون غير صالح: يبقى اللون الافتراضي */ }
                }

                var img = Services.AdService.SafeUri(ad.Image);
                if (img != null)
                {
                    var bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.UriSource = img;
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.EndInit();
                    AdImage.Source = bmp;
                    AdImage.Visibility = Visibility.Visible;
                }

                AdBanner.Visibility = Visibility.Visible;
            }
            catch
            {
                AdBanner.Visibility = Visibility.Collapsed; // الإعلان لا يجوز أن يعطّل صفحة المريض
            }
        }

        private void AdBanner_Click(object sender, MouseButtonEventArgs e)
        {
            if (_adLink == null) return;
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(_adLink.AbsoluteUri) { UseShellExecute = true });
            }
            catch { }
        }

        private void AdClose_Click(object sender, RoutedEventArgs e)
        {
            AdBanner.Visibility = Visibility.Collapsed;
            e.Handled = true;
        }

        private void PatientDetailsWindow_Loaded(object sender, RoutedEventArgs e)
        {
            LoadAdAsync();
            var context = App.ServiceProvider.GetService<ClinicContext>();
            var patientInfoRow = context.Infos.FirstOrDefault(i => i.Id == patientInfo.Id);

            int latestCycle = 1;
            if (patientInfoRow != null && patientInfoRow.Cycle > 0)
                latestCycle = patientInfoRow.Cycle;

            var cycles = new List<int> { 0 };
            for (int i = 1; i <= latestCycle; i++)
                cycles.Add(i);

            CycleComboBox.ItemsSource = cycles;
            CycleComboBox.SelectedItem = latestCycle;
            SelectedCycleTextBox.Text = latestCycle.ToString();

            // تعيين القيمة الافتراضية لنوع التجميع
            GroupingComboBox.SelectedIndex = 0; // بدون تجميع افتراضياً

            // إخفاء قسم تعديل الجلسات افتراضياً
            SessionEditPanel.Visibility = Visibility.Collapsed;
            // Esc يلغي تحديد الأسنان المتعدد
            this.PreviewKeyDown += (_, ke) =>
            {
                if (ke.Key == Key.Escape && _multiSelectedTeeth.Count > 0)
                {
                    ClearToothSelection();
                    ke.Handled = true;
                }
            };
            this.PreviewMouseMove += (_, __) => ShowNavButtons();
            this.PreviewMouseWheel += (_, __) => ShowNavButtons();
            PrevTabBtn.MouseEnter += (_, __) => ShowNavButtons();
            NextTabBtn.MouseEnter += (_, __) => ShowNavButtons();
            // إعادة ضبط المؤقت عند المرور فوق الأزرار
            PrevTabBtn.MouseEnter += (_, __) => ShowNavButtons();
            NextTabBtn.MouseEnter += (_, __) => ShowNavButtons();

            _navHideTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            _navHideTimer.Tick += (_, __) => FadeButtons(to: 0.0, durationMs: 200);
            LoadTreatmentsAndTeethImages(latestCycle);
        }
        private void ShowNavButtons()
        {
            _navHideTimer?.Stop();
            FadeButtons(to: 1.0, durationMs: 120); // ظهور كامل
            _navHideTimer?.Start();
        }
        private void FadeButtons(double to, int durationMs)
        {
            if (ButtonsHost == null) return;

            var anim = new DoubleAnimation
            {
                To = to,
                Duration = TimeSpan.FromMilliseconds(durationMs),
                FillBehavior = FillBehavior.Stop
            };
            anim.Completed += (_, __) => ButtonsHost.Opacity = to;
            ButtonsHost.BeginAnimation(UIElement.OpacityProperty, anim);
        }
        private void FadeNavButtons(double to, int durationMs)
        {
          
        }

        private void PrevTab_Click(object sender, RoutedEventArgs e)
        {
            if (PatientTabs.SelectedIndex > 0)
                PatientTabs.SelectedIndex--;
            else
                PatientTabs.SelectedIndex = PatientTabs.Items.Count - 1;
            ShowNavButtons();
        }

        private void NextTab_Click(object sender, RoutedEventArgs e)
        {
            if (PatientTabs.SelectedIndex < PatientTabs.Items.Count - 1)
                PatientTabs.SelectedIndex++;
            else
                PatientTabs.SelectedIndex = 0;
            ShowNavButtons();
        }
        /// <summary>
        /// إعادة رسم خريطة الأسنان للدورة المعروضة بعد أي تغيير في الجلسات الجارية
        /// </summary>
        private void RefreshTeethChart()
        {
            if (UpperTeethGrid != null && CycleComboBox?.SelectedItem is int cycle)
                LoadTeethImagesWithTreatments(cycle);
        }

        private void LoadTreatmentsAndTeethImages(int cycle)
        {
            LoadTreatmentListByCycle(cycle);
            LoadCurrentTreatListByCycle(cycle);
            LoadTeethImagesWithTreatments(cycle);
        }

        private void LoadTreatmentListByCycle(int cycle)
        {
            var context = App.ServiceProvider.GetService<ClinicContext>();
            var treatments = context.Treatments
                .Where(t => t.Pid == patientInfo.Id && t.Cycle == cycle)

                .Select(t => new
                {
                    t.Id,
                    t.Tooth,
                    t.Treatment1,
                    t.Price,
                    t.TreatmentCode,
                    t.TreatDate,
                    t.Cycle
                })
                .ToList();

            TreatmentListView.ItemsSource = treatments;
            ApplyTreatmentView(); // التجميع وإخفاء الأسنان المنتهية

            teethTreatmentCodesForImages.Clear();
            foreach (var treatment in treatments)
            {
                if (string.IsNullOrEmpty(treatment.TreatmentCode)) continue;

                // دمج أيقونات كل المعالجات المقترحة لهذا السن (وليس آخر معالجة فقط)
                // معالجة الفك (مثل حاصرات التقويم على الفكين أو فك واحد) تُرسم على كل أسنان ذلك الفك
                var codes = treatment.TreatmentCode.Split('.').Select(c => c.Trim()).Where(c => c.Length > 0).ToList();
                foreach (int toothNum in TeethForToothField(treatment.Tooth))
                {
                    if (!teethTreatmentCodesForImages.TryGetValue(toothNum, out var existing))
                        teethTreatmentCodesForImages[toothNum] = existing = new List<string>();
                    foreach (var c in codes)
                        if (!existing.Contains(c, StringComparer.OrdinalIgnoreCase))
                            existing.Add(c);
                }
            }
        }

        private void LoadCurrentTreatListByCycle(int cycle)
        {
            var context = App.ServiceProvider.GetService<ClinicContext>();
            var sessions = context.CurrentTreats
                .Where(t => t.Pid == patientInfo.Id && t.Cycle == cycle)
                .Select(t => new
                {
                    t.Id,
                    t.ToothNumber,
                    t.CurrentTreat1,
                    t.Cycle,
                    t.PaidAmount,
                    t.TreatDate,
                    t.NextVisit
                })
                .ToList();

            CurrentTreatListView.ItemsSource = sessions;
            ApplyTreatmentView(); // التجميع وإخفاء الأسنان المنتهية
            
            // تطبيق التجميع المحدد حالياً
            if (GroupingComboBox.SelectedItem != null)
            {
                var selectedItem = GroupingComboBox.SelectedItem as ComboBoxItem;
                string groupingType = selectedItem.Tag?.ToString();
                //ApplyGrouping(groupingType);
                ApplyGrouping("None");
            }
        }

        private void EditSessionMenuItem_Click(object sender, RoutedEventArgs e)
        {
            if (CurrentTreatListView.SelectedItem == null)
            {
                MessageBox.Show("يرجى اختيار جلسة للتعديل", "تنبيه",
                              MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            dynamic selected = CurrentTreatListView.SelectedItem;
            editingSessionId = selected.Id;

            // ملء بيانات التعديل
            EditSessionToothTextBox.Text = Helpers.JawSession.Label((int?)selected.ToothNumber);
            EditSessionNameTextBox.Text = Localization.Loc.Data(selected.CurrentTreat1);
            EditSessionPayTextBox.Text = selected.PaidAmount?.ToString() ?? "";
            EditSessionDatePicker.SetStamp(selected.TreatDate);

            // إظهار قسم التعديل
            SessionEditPanel.Visibility = Visibility.Visible;
        }

        private class TreatmentEntry
        {
            public string TreatmentName { get; set; }
            public decimal Price { get; set; }
            public TextBox TextBox { get; set; }
            public Button RemoveButton { get; set; }
            public int ToothNumber { get; set; }
            public StackPanel Panel { get; set; }
        }

        private void PatientDetailsWindow_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (MainScrollViewer == null) return;

            // الحصول على العنصر تحت المؤشر
            var hitElement = e.OriginalSource as DependencyObject;

            // البحث عن ListView في التسلسل الهرمي
            while (hitElement != null)
            {
                if (hitElement is ListView listView)
                {
                    // التحقق من أن هذا هو أحد الجدولين المستهدفين
                    if (listView.Name == "TreatmentListView" || listView.Name == "CurrentTreatListView")
                    {
                        // البحث عن ScrollViewer داخل ListView
                        var scrollViewer = GetScrollViewer(listView);
                        if (scrollViewer != null && scrollViewer.ScrollableHeight > 0)
                        {
                            // تطبيق التمرير على الجدول
                            double scrollAmount = e.Delta > 0 ? -30 : 30;

                            // حركة أكثر سلاسة لجدول الجلسات
                            if (listView.Name == "CurrentTreatListView")
                            {
                                scrollAmount = e.Delta > 0 ? -20 : 20;
                            }

                            scrollViewer.ScrollToVerticalOffset(scrollViewer.VerticalOffset + scrollAmount);
                            e.Handled = true;
                            return;
                        }
                    }
                }

                // الانتقال للعنصر الأب
                // العناصر النصية مثل Run ليست Visual، فنستخدم الشجرة المنطقية لها
                hitElement = hitElement is Visual or System.Windows.Media.Media3D.Visual3D
                    ? VisualTreeHelper.GetParent(hitElement)
                    : LogicalTreeHelper.GetParent(hitElement);
            }

            // إذا لم نجد جدول، قم بتمرير الصفحة الرئيسية
            double pageScrollAmount = e.Delta > 0 ? -60 : 60;
            MainScrollViewer.ScrollToVerticalOffset(MainScrollViewer.VerticalOffset + pageScrollAmount);
            e.Handled = true;
        }

        // دالة للحصول على ScrollViewer من ListView
        private ScrollViewer GetScrollViewer(DependencyObject parent)
        {
            if (parent == null) return null;

            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);

                if (child is ScrollViewer scrollViewer)
                    return scrollViewer;

                var childScrollViewer = GetScrollViewer(child);
                if (childScrollViewer != null)
                    return childScrollViewer;
            }

            return null;
        }

        private void EditTreatmentCycleMenuItem_Click(object sender, RoutedEventArgs e)
        {
            if (TreatmentListView.SelectedItem == null) return;

            dynamic selected = TreatmentListView.SelectedItem;
            int treatmentId = selected.Id;
            int currentCycle = selected.Cycle > 0 ? selected.Cycle : 1;

            string input = Microsoft.VisualBasic.Interaction.InputBox(
                $"تعديل رقم الدورة للمعالجة: {selected.Treatment1}\n\nرقم الدورة الحالي: {currentCycle}",
                "تعديل رقم الدورة",
                currentCycle.ToString()
            );

            if (string.IsNullOrWhiteSpace(input)) return;

            if (int.TryParse(input, out int newCycle) && newCycle > 0)
            {
                var context = App.ServiceProvider.GetService<ClinicContext>();
                var treatment = context.Treatments.FirstOrDefault(t => t.Id == treatmentId);

                if (treatment != null)
                {
                    int oldCycle = treatment.Cycle > 0 ? treatment.Cycle : 1;
                    treatment.Cycle = newCycle;
                    context.SaveChanges();

                    RefreshCyclesComboBox();
                    LoadTreatmentList();
                    UpdateFinancialSummary();
                    LoadTreatmentsAndTeethImages((int)CycleComboBox.SelectedItem);

                    MessageBox.Show($"تم تحديث رقم الدورة من {oldCycle} إلى {newCycle}\n\n✅ تم تحديث قائمة الدورات!",
                                  "نجح التحديث", MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
            else
            {
                MessageBox.Show("يرجى إدخال رقم صحيح أكبر من 0", "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void EditSessionCycleMenuItem_Click(object sender, RoutedEventArgs e)
        {
            if (CurrentTreatListView.SelectedItem == null) return;

            dynamic selected = CurrentTreatListView.SelectedItem;
            int sessionId = selected.Id;
            int currentCycle = selected.Cycle > 0 ? selected.Cycle : 1;

            string input = Microsoft.VisualBasic.Interaction.InputBox(
                $"تعديل رقم الدورة للجلسة: {selected.CurrentTreat1}\n\nرقم الدورة الحالي: {currentCycle}",
                "تعديل رقم الدورة",
                currentCycle.ToString()
            );

            if (string.IsNullOrWhiteSpace(input)) return;

            if (int.TryParse(input, out int newCycle) && newCycle > 0)
            {
                var context = App.ServiceProvider.GetService<ClinicContext>();
                var session = context.CurrentTreats.FirstOrDefault(c => c.Id == sessionId);

                if (session != null)
                {
                    int oldCycle = session.Cycle > 0 ? session.Cycle : 1;
                    session.Cycle = newCycle;
                    context.SaveChanges();

                    RefreshCyclesComboBox();
                    LoadCurrentTreatList();
                    RefreshTeethChart(); // خريطة الأسنان تتأثر بالجلسات (end stage / باقي الحساب / التلميح)
                    UpdateFinancialSummary();

                    MessageBox.Show($"تم تحديث رقم الدورة من {oldCycle} إلى {newCycle}\n\n✅ تم تحديث قائمة الدورات!",
                                  "نجح التحديث", MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
            else
            {
                MessageBox.Show("يرجى إدخال رقم صحيح أكبر من 0", "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private T FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
        {
            if (parent == null) return null;

            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is T result)
                    return result;

                var childOfChild = FindVisualChild<T>(child);
                if (childOfChild != null)
                    return childOfChild;
            }
            return null;
        }

        public PatientDetailsWindow(string patientFullName, Info patient)
        {
            InitializeComponent();
            this.patientInfo = patient;
            filesManager = new PatientFilesManager(patientInfo.Id);
            SetupXrayDragDrop(); // سحب صور الأشعة من سطح المكتب/الفلاشة وإفلاتها في صفحة المريض
            TreatmentListView.AddHandler(GridViewColumnHeader.ClickEvent,
                new RoutedEventHandler(TreatmentListView_ColumnHeaderClick));
            this.PreviewMouseWheel += PatientDetailsWindow_PreviewMouseWheel;
            this.patientInfo = patient;
            PatientNameText.Text = $"{patient.Fname} {patient.Midname} {patient.Lastname}";

            // عنوان النافذة (بجانب الأيقونة في الأعلى) = اسم المريض الثلاثي
            // يُؤخذ من بيانات المريض وليس من patientFullName لأن بعض الأماكن تمرر رقم المريض
            string fullName = string.Join(" ", new[] { patient.Fname, patient.Midname, patient.Lastname }
                .Where(s => !string.IsNullOrWhiteSpace(s))
                .Select(s => s!.Trim()));
            Title = string.IsNullOrEmpty(fullName) ? "ملف المريض" : fullName;

            // الموعد القادم في رأس الصفحة: يُحفظ فور تغييره
            // ونفس القيمة في بطاقتي "إضافة جلسة" و"تعديل الجلسة"؛ تغيير أي منها يُحفظ ويحدّث البقية
            foreach (var picker in NextVisitPickers)
                picker.PatientId = patient.Id;   // موعده الحالي لا يُعد تضارباً مع نفسه
            ShowNextVisit(Helpers.NextVisitHelper.Parse(patient.NextVisit));
            foreach (var picker in NextVisitPickers)
                picker.DateChanged += NextVisitPicker_DateChanged;
            // اعتماد تاريخ مكتوب يدوياً لم يُضغط بعده Enter (يُحفظ عبر DateChanged)
            Closing += (_, __) =>
            {
                foreach (var picker in NextVisitPickers) picker.CommitText();
            };

            // إخفاء أقسام التعديل افتراضياً
            if (SessionEditPanel != null)
                SessionEditPanel.Visibility = Visibility.Collapsed;
            if (TreatmentEditPanel != null)
                TreatmentEditPanel.Visibility = Visibility.Collapsed;

            // إضافة معالجات خاصة لتحسين تجربة التمرير في الجداول
            SetupListViewScrollHandlers();

            LoadCycles();
            LoadTreatmentList();
            LoadTreatmentLists();
            RenderSelectedTreatments(); // عرض تلميح "المعالجات المختارة" الفارغة
            SetupCatalogContextMenus(); // الزر الأيمن على قوائم المعالجات: تعديل/إضافة صنف
            GenerateHorizontalTeethControls();
            AddSessionDatePicker.SetNow();
            ((GridView)TreatmentListView.View).AllowsColumnReorder = true;
            TreatmentListView.AddHandler(GridViewColumnHeader.ClickEvent,
                new RoutedEventHandler(TreatmentListView_ColumnHeaderClick));
        }

        /// <summary>
        /// فتح تبويب صور الأشعة مباشرة، مع تصفية اختيارية حسب النوع (مثل "صورة فوتوغرافية").
        /// يُستدعى من قائمة "المرضى" في النافذة الرئيسية.
        /// </summary>
        public void ShowXrayTab(string? typeFilter = null)
        {
            void Apply()
            {
                PatientTabs.SelectedItem = XrayTab; // يحمّل الصور عبر PatientTabs_SelectionChanged
                if (typeFilter != null && XrayTypeFilter.Items.Contains(typeFilter))
                    XrayTypeFilter.SelectedItem = typeFilter; // يطبّق التصفية عبر XrayFilter_Changed
            }

            if (IsLoaded) Apply();
            else Loaded += (_, _) => Apply();
        }

        // إعداد معالجات التمرير المحسنة للجداول
        private void SetupListViewScrollHandlers()
        {
            // إضافة معالجات للجداول لتحسين تجربة التمرير
            if (TreatmentListView != null)
            {
                TreatmentListView.MouseEnter += (s, e) => { /* يمكن إضافة تأثيرات بصرية هنا */ };
                TreatmentListView.MouseLeave += (s, e) => { /* يمكن إضافة تأثيرات بصرية هنا */ };
            }

            if (CurrentTreatListView != null)
            {
                CurrentTreatListView.MouseEnter += (s, e) => { /* يمكن إضافة تأثيرات بصرية هنا */ };
                CurrentTreatListView.MouseLeave += (s, e) => { /* يمكن إضافة تأثيرات بصرية هنا */ };
            }
        }

        private GridViewColumnHeader _lastHeaderClicked = null;
        private ListSortDirection _lastDirection = ListSortDirection.Ascending;
        private string _lastSortBy = null;

        private void TreatmentListView_ColumnHeaderClick(object sender, RoutedEventArgs e)
        {
            var headerClicked = e.OriginalSource as GridViewColumnHeader;
            if (headerClicked?.Column == null) return;

            string sortBy = null;

            if (headerClicked.Column.DisplayMemberBinding is Binding binding && binding.Path != null)
            {
                sortBy = binding.Path.Path;
            }
            else
            {
                MessageBox.Show("يمكنك الفرز فقط على الأعمدة المرتبطة بخصائص البيانات.");
                return;
            }

            ListSortDirection direction = ListSortDirection.Ascending;

            if (_lastSortBy == sortBy)
            {
                direction = _lastDirection == ListSortDirection.Ascending
                    ? ListSortDirection.Descending
                    : ListSortDirection.Ascending;
            }
            else
            {
                direction = ListSortDirection.Ascending;
            }

            ICollectionView dataView = CollectionViewSource.GetDefaultView(TreatmentListView.ItemsSource);

            dataView.SortDescriptions.Clear();
            dataView.SortDescriptions.Add(new SortDescription(sortBy, direction));
            dataView.Refresh();

            _lastSortBy = sortBy;
            _lastDirection = direction;
        }

        private void SortTreatmentList(string sortBy, ListSortDirection direction)
        {
            ICollectionView dataView = CollectionViewSource.GetDefaultView(TreatmentListView.ItemsSource);

            dataView.SortDescriptions.Clear();
            dataView.SortDescriptions.Add(new SortDescription(sortBy, direction));
            dataView.Refresh();
        }

        private void LoadTreatmentLists()
        {
            var context = App.ServiceProvider.GetService<ClinicContext>()!;
            // إنشاء جداول التقويم/اللثة/إعادة التأهيل إن لم تكن موجودة (مع أصناف وأسعار افتراضية)
            My_clinic.Helpers.CatalogSchemaHelper.EnsureExtraCatalogs(context);

            // RawName = الاسم الأصلي (قد يحتوي "-" مثل "تقويم ثابت - فكين") و Name = نص العرض
            List1Box.ItemsSource = context.List1s.Select(x => new { x.Id, Name = $"{x.Name} - {x.Price}", RawName = x.Name, x.NameEn, x.Price, x.TreatmentCode }).ToList();
            List2Box.ItemsSource = context.List2s.Select(x => new { x.Id, Name = $"{x.Name} - {x.Price}", RawName = x.Name, x.NameEn, x.Price, x.TreatmentCode }).ToList();
            List3Box.ItemsSource = context.List3s.Select(x => new { x.Id, Name = $"{x.Name} - {x.Price}", RawName = x.Name, x.NameEn, x.Price, x.TreatmentCode }).ToList();
            List4Box.ItemsSource = context.List4s.Select(x => new { x.Id, Name = $"{x.Name} - {x.Price}", RawName = x.Name, x.NameEn, x.Price, x.TreatmentCode }).ToList();
            List5Box.ItemsSource = context.List5s.Select(x => new { x.Id, Name = $"{x.Name} - {x.Price}", RawName = x.Name, x.NameEn, x.Price, x.TreatmentCode }).ToList();
            List6Box.ItemsSource = context.List6s.ToList().Select(x => new { x.Id, Name = $"{x.Name} - {x.Price:N0}", RawName = x.Name, x.NameEn, x.Price, x.TreatmentCode }).ToList();
            List7Box.ItemsSource = context.List7s.ToList().Select(x => new { x.Id, Name = $"{x.Name} - {x.Price:N0}", RawName = x.Name, x.NameEn, x.Price, x.TreatmentCode }).ToList();
            List8Box.ItemsSource = context.List8s.ToList().Select(x => new { x.Id, Name = $"{x.Name} - {x.Price:N0}", RawName = x.Name, x.NameEn, x.Price, x.TreatmentCode }).ToList();
        }

        private void GenerateHorizontalTeethControls()
        {
            allTeethCheckboxes.Clear();

            int[] upperRight = { 11, 12, 13, 14, 15, 16, 17, 18 };
            int[] upperLeft = { 28, 27, 26, 25, 24, 23, 22, 21 };
            int[] lowerLeft = { 38, 37, 36, 35, 34, 33, 32, 31 };
            int[] lowerRight = { 41, 42, 43, 44, 45, 46, 47, 48 };

            UpperRightTeethPanel.Items.Clear();
            UpperLeftTeethPanel.Items.Clear();
            LowerLeftTeethPanel.Items.Clear();
            LowerRightTeethPanel.Items.Clear();

            UpperRightTeethPanel.ItemsPanel = CreateHorizontalStackPanelTemplate();
            UpperLeftTeethPanel.ItemsPanel = CreateHorizontalStackPanelTemplate();
            LowerLeftTeethPanel.ItemsPanel = CreateHorizontalStackPanelTemplate();
            LowerRightTeethPanel.ItemsPanel = CreateHorizontalStackPanelTemplate();

            AddTeethToPanel(UpperRightTeethPanel, upperRight);
            AddTeethToPanel(UpperLeftTeethPanel, upperLeft);
            AddTeethToPanel(LowerLeftTeethPanel, lowerLeft);
            AddTeethToPanel(LowerRightTeethPanel, lowerRight);
        }

        private ItemsPanelTemplate CreateHorizontalStackPanelTemplate()
        {
            ItemsPanelTemplate template = new ItemsPanelTemplate();
            FrameworkElementFactory factory = new FrameworkElementFactory(typeof(StackPanel));
            factory.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
            template.VisualTree = factory;
            return template;
        }

        private void AddTeethToPanel(ItemsControl panel, int[] teethNumbers)
        {
            foreach (var n in teethNumbers)
            {
                var check = new CheckBox
                {
                    Content = n.ToString(),
                    Margin = new Thickness(3),
                    Tag = n,
                    VerticalContentAlignment = VerticalAlignment.Center
                };
                panel.Items.Add(check);
                allTeethCheckboxes.Add(check);
            }
        }

        /// <summary>
        /// مفاتيح وهمية في teethTreatments للمعالجات الشاملة (ليست أرقام أسنان)،
        /// والقيمة هي ما يُحفظ في عمود السن (nchar(10)): الفكين / فك علوي / فك سفلي
        /// </summary>
        private static readonly Dictionary<int, string> JawScopeKeys = new()
        {
            [100] = "الفكين",
            [101] = "فك علوي",
            [102] = "فك سفلي"
        };

        private static string SelectionKeyLabel(int key) =>
            JawScopeKeys.TryGetValue(key, out var jaw) ? $"{jaw}: " : $"سن {key}: ";

        private static (string Name, decimal Price, string Code) ReadCatalogItem(object selected)
        {
            string name = (GetProp(selected, "RawName") as string)?.Trim()
                          ?? GetProp(selected, "Name")?.ToString()?.Split('-')[0].Trim() ?? "";
            decimal.TryParse(GetProp(selected, "Price")?.ToString(), out decimal price);
            string code = GetProp(selected, "TreatmentCode")?.ToString()?.Trim() ?? "";
            return (name, price, code);
        }

        private List<int> GetCheckedTeeth() =>
            allTeethCheckboxes.Where(c => c.IsChecked == true).Select(c => (int)c.Tag).ToList();

        private void ListBox_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (sender is not ListBox { SelectedItem: { } selected }) return;
            var (name, price, code) = ReadCatalogItem(selected);

            var teeth = GetCheckedTeeth();
            if (teeth.Count == 0)
            {
                MessageBox.Show("يرجى تحديد سن واحد على الأقل من \"اختيار الأسنان\" أولاً.", "تنبيه",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            foreach (int tooth in teeth)
                AddTreatmentToSelection(tooth, name, price, code);
        }

        /// <summary>
        /// قوائم التقويم / اللثة / إعادة التأهيل: تُضاف للفكين أو لفك واحد (حسب الاختيار) أو للأسنان المحددة
        /// </summary>
        private void WholeMouthListBox_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (sender is not ListBox { SelectedItem: { } selected }) return;
            var (name, price, code) = ReadCatalogItem(selected);

            string scope = (WholeMouthScopeComboBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "الفكين";
            if (scope == "Teeth")
            {
                ListBox_MouseDoubleClick(sender, e);
                return;
            }

            int key = JawScopeKeys.First(k => k.Value == scope).Key;

            // صنف لفك واحد (مثل "All-on-4 - فك واحد") لا يُطبق على الفكين: نسأل أي فك
            if (key == 100 && IsSingleJawItem(name))
            {
                int? jaw = AskWhichJaw(name);
                if (jaw == null) return;
                key = jaw.Value;
            }

            // جسر كامل على زرعات: نسأل عن عدد الزرعات ونوزعها على كامل الفك
            if (TryParseFullArch(code, out _))
            {
                int? count = AskImplantCount(name, key);
                if (count == null) return;
                code = $"fullarch{count}";
                name = $"{name} ({count} زرعات)";
            }

            AddTreatmentToSelection(key, name, price, code);
        }

        #region جسر كامل على زرعات (عدد زرعات متغير)

        /// <summary>كود الأيقونة fullarch أو fullarch6 ... (العدد = زرعات كل فك؛ بدون رقم = بدون زرعات)</summary>
        private static bool TryParseFullArch(string? code, out int count)
        {
            count = 0;
            var m = System.Text.RegularExpressions.Regex.Match(code?.Trim() ?? "", @"^fullarch(\d*)$",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (!m.Success) return false;
            if (m.Groups[1].Value.Length > 0) count = int.Parse(m.Groups[1].Value);
            return true;
        }

        /// <summary>
        /// توزيع الزرعات بالتساوي وبشكل متناظر على الفك (بدون أرحاء العقل):
        /// نصف العدد لكل جهة، والزائد (عند العدد الفردي) للجهة اليمنى.
        /// 4 → 12، 15 / 22، 25 | 6 → 12، 14، 16 / 22، 24، 26 | 8 → 11، 13، 15، 17 / 21، 23، 25، 27
        /// </summary>
        private static int[] FullArchImplantSites(int count, bool upper)
        {
            count = Math.Clamp(count, 0, 14);
            int right = upper ? 1 : 4, left = upper ? 2 : 3;

            static IEnumerable<int> Digits(int k)
            {
                if (k <= 0) return Array.Empty<int>();
                if (k == 1) return new[] { 3 };
                double lo = k >= 4 ? 1 : 2, hi = k == 2 ? 5 : k == 3 ? 6 : 7;
                return Enumerable.Range(0, k)
                    .Select(i => (int)Math.Round(lo + i * (hi - lo) / (k - 1), MidpointRounding.AwayFromZero))
                    .Distinct();
            }

            return Digits((count + 1) / 2).Select(d => right * 10 + d)
                .Concat(Digits(count / 2).Select(d => left * 10 + d))
                .ToArray();
        }

        /// <summary>اسم مقروء لكود أيقونة (يشمل fullarch6 → "جسر كامل على 6 زرعات")</summary>
        private static string IconLabel(string code)
        {
            if (TryParseFullArch(code, out int n))
                return n > 0 ? $"جسر كامل على {n} زرعات" : "جسر كامل على زرعات";
            return ToothIconLabels.TryGetValue(code, out var ar) ? $"{ar} ({code})" : code;
        }

        /// <summary>
        /// نافذة اختيار عدد الزرعات مع عرض مواقعها على الفك (null = إلغاء)
        /// </summary>
        private int? AskImplantCount(string treatmentName, int jawKey)
        {
            int? result = null;
            bool showUpper = jawKey != 102, showLower = jawKey != 101;
            var win = new Window
            {
                Icon = this.Icon,
                Title = "عدد الزرعات",
                Owner = this,
                SizeToContent = SizeToContent.WidthAndHeight,
                ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                FlowDirection = FlowDirection.RightToLeft,
                ShowInTaskbar = false,
                Background = new SolidColorBrush(Color.FromRgb(0xF5, 0xF7, 0xFA))
            };

            var combo = new ComboBox { Width = 90, Height = 34, FontSize = 16, VerticalContentAlignment = VerticalAlignment.Center };
            for (int i = 2; i <= 14; i++) combo.Items.Add(i);
            combo.SelectedItem = 6;

            var sites = new TextBlock
            {
                FontSize = 13,
                Foreground = new SolidColorBrush(Color.FromRgb(0x0D, 0x47, 0xA1)),
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 380,
                Margin = new Thickness(0, 12, 0, 16)
            };
            void updateSites()
            {
                int n = combo.SelectedItem is int v ? v : 6;
                var lines = new List<string>();
                if (showUpper) lines.Add("الفك العلوي: " + string.Join("، ", FullArchImplantSites(n, true).OrderBy(t => t)));
                if (showLower) lines.Add("الفك السفلي: " + string.Join("، ", FullArchImplantSites(n, false).OrderBy(t => t)));
                sites.Text = "🦷 مواقع الزرعات:\n" + string.Join("\n", lines);
            }
            combo.SelectionChanged += (_, __) => updateSites();
            updateSites();

            var ok = new Button
            {
                Content = "✔ موافق",
                MinWidth = 110,
                Height = 38,
                Margin = new Thickness(5, 0, 5, 0),
                FontSize = 15,
                FontWeight = FontWeights.Bold,
                Foreground = Brushes.White,
                Background = new SolidColorBrush(Color.FromRgb(0x2E, 0x7D, 0x32)),
                BorderThickness = new Thickness(0),
                IsDefault = true
            };
            ok.Click += (_, __) => { result = combo.SelectedItem as int?; win.Close(); };
            var cancel = new Button { Content = "إلغاء", MinWidth = 80, Height = 38, Margin = new Thickness(5, 0, 5, 0), IsCancel = true };
            cancel.Click += (_, __) => win.Close();

            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(new TextBlock
            {
                Text = showUpper && showLower ? "عدد الزرعات في كل فك:" : "عدد الزرعات:",
                FontSize = 15,
                FontWeight = FontWeights.Bold,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 10, 0)
            });
            row.Children.Add(combo);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            buttons.Children.Add(ok);
            buttons.Children.Add(cancel);

            var panel = new StackPanel { Margin = new Thickness(20) };
            panel.Children.Add(new TextBlock
            {
                Text = $"«{treatmentName}»",
                FontSize = 15,
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush(Color.FromRgb(0x15, 0x65, 0xC0)),
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 380,
                Margin = new Thickness(0, 0, 0, 12)
            });
            panel.Children.Add(row);
            panel.Children.Add(sites);
            panel.Children.Add(buttons);
            win.Content = panel;
            win.ShowDialog();
            return result;
        }

        #endregion

        /// <summary>
        /// الصنف مخصص لفك واحد: يحتوي "فك واحد" أو ينتهي بـ "- فك" (مثل "مثبت متحرك (Retainer) - فك")
        /// </summary>
        private static bool IsSingleJawItem(string name) =>
            System.Text.RegularExpressions.Regex.IsMatch(name ?? "", @"فك\s*واحد|[-–]\s*فك\s*$");

        /// <summary>
        /// نافذة صغيرة: هذه المعالجة لفك واحد، أي فك؟ (101 = العلوي، 102 = السفلي، null = إلغاء)
        /// </summary>
        private int? AskWhichJaw(string treatmentName)
        {
            int? result = null;
            var win = new Window
            {
                Icon = this.Icon,
                Title = "اختيار الفك",
                Owner = this,
                SizeToContent = SizeToContent.WidthAndHeight,
                ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                FlowDirection = FlowDirection.RightToLeft,
                ShowInTaskbar = false,
                Background = new SolidColorBrush(Color.FromRgb(0xF5, 0xF7, 0xFA))
            };

            Button MakeButton(string text, Color color, int? value)
            {
                var b = new Button
                {
                    Content = text,
                    MinWidth = 120,
                    Height = 40,
                    Margin = new Thickness(5, 0, 5, 0),
                    Padding = new Thickness(10, 0, 10, 0),
                    FontSize = 15,
                    FontWeight = FontWeights.Bold,
                    Foreground = Brushes.White,
                    Background = new SolidColorBrush(color),
                    BorderThickness = new Thickness(0),
                    IsCancel = value == null
                };
                b.Click += (_, __) => { result = value; win.Close(); };
                return b;
            }

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            buttons.Children.Add(MakeButton("⬆️ الفك العلوي", Color.FromRgb(0x15, 0x65, 0xC0), 101));
            buttons.Children.Add(MakeButton("⬇️ الفك السفلي", Color.FromRgb(0x2E, 0x7D, 0x32), 102));
            var cancel = MakeButton("إلغاء", Color.FromRgb(0x9E, 0x9E, 0x9E), null);
            cancel.MinWidth = 80;
            buttons.Children.Add(cancel);

            var panel = new StackPanel { Margin = new Thickness(20) };
            panel.Children.Add(new TextBlock
            {
                Text = $"«{treatmentName}» معالجة لفك واحد.\nعلى أي فك تريد تطبيقها؟",
                FontSize = 15,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 380,
                Margin = new Thickness(0, 0, 0, 16)
            });
            panel.Children.Add(buttons);
            win.Content = panel;
            win.ShowDialog();
            return result;
        }

        /// <summary>
        /// إضافة معالجة إلى سن (أو فك) في قائمة "المعالجات المختارة"
        /// </summary>
        private void AddTreatmentToSelection(int toothNum, string treatmentName, decimal price, string treatmentCode)
        {
            if (!teethTreatments.ContainsKey(toothNum))
                teethTreatments[toothNum] = new List<SimpleTreatment>();

            if (teethTreatments[toothNum].Any(t => t.Name == treatmentName))
                return;

            teethTreatments[toothNum].Add(new SimpleTreatment { Name = treatmentName, Price = price, Code = treatmentCode ?? "" });
            RenderSelectedTreatments();
        }

        #region تعديل أصناف قوائم الأسعار من صفحة "معالجات جديدة"

        private static readonly string[] CatalogTitles =
        {
            "",
            "🪥 الحشوات والتشخيص",
            "🦷 المعالجات اللبية",
            "👑 التيجان والجسور والأوتاد",
            "✨ التجميل",
            "🔪 الجراحة والقلع والزرع",
            "🦷 تقويم الأسنان والفكين",
            "🩸 معالجة لثوية",
            "🦴 إعادة تأهيل فك كامل"
        };

        /// <summary>
        /// قائمة سياق (الزر الأيمن) لكل قائمة معالجات: تعديل الاسم والسعر والأيقونة، أو إضافة صنف جديد.
        /// الحفظ مباشرة في جداول list1..list8 (نفس ما يُعدّل من "إعدادات النظام")
        /// </summary>
        private void SetupCatalogContextMenus()
        {
            ListBox[] boxes = { List1Box, List2Box, List3Box, List4Box, List5Box, List6Box, List7Box, List8Box };
            for (int i = 0; i < boxes.Length; i++)
            {
                int listNo = i + 1;
                var box = boxes[i];
                box.ToolTip = "انقر مرتين للإضافة إلى المعالجات المختارة\nالزر الأيمن: تعديل الاسم والسعر والأيقونة أو إضافة صنف";

                // الزر الأيمن يحدد الصنف الذي تحت المؤشر
                box.PreviewMouseRightButtonDown += (_, e) =>
                {
                    if (ItemsControl.ContainerFromElement(box, e.OriginalSource as DependencyObject) is ListBoxItem item)
                        item.IsSelected = true;
                };

                var edit = new MenuItem { Header = "✏️ تعديل الاسم والسعر والأيقونة" };
                edit.Click += (_, __) => EditCatalogItem(listNo, box, isNew: false);
                var add = new MenuItem { Header = "➕ إضافة صنف جديد لهذه القائمة" };
                add.Click += (_, __) => EditCatalogItem(listNo, box, isNew: true);

                var menu = new ContextMenu { FlowDirection = FlowDirection.RightToLeft };
                menu.Items.Add(edit);
                menu.Items.Add(add);
                menu.Opened += (_, __) => edit.IsEnabled = box.SelectedItem != null;
                box.ContextMenu = menu;
            }
        }

        private void EditCatalogItem(int listNo, ListBox box, bool isNew)
        {
            object? selected = isNew ? null : box.SelectedItem;
            if (!isNew && selected == null) return;

            int? id = selected != null && GetProp(selected, "Id") is int i ? i : null;
            string name = selected != null ? (GetProp(selected, "RawName") as string)?.Trim() ?? "" : "";
            int price = selected != null && GetProp(selected, "Price") is int p ? p : 0;
            string code = selected != null ? (GetProp(selected, "TreatmentCode") as string)?.Trim() ?? "" : "";
            string? nameEn = selected != null ? (GetProp(selected, "NameEn") as string)?.Trim() : null;

            var options = GetToothIconOptions().ToList();
            if (code.Length > 0 && !options.Any(o => o.Code.Equals(code, StringComparison.OrdinalIgnoreCase)))
                options.Add(new ToothIconOption(code, IconLabel(code)));
            var currentIcon = options.FirstOrDefault(o => o.Code.Equals(code, StringComparison.OrdinalIgnoreCase)) ?? options[0];

            // عمود الاسم: nvarchar(30) في القوائم القديمة و nvarchar(100) في الجديدة
            int maxName = listNo <= 5 ? 30 : 100;
            var dialog = new CatalogItemDialog(CatalogTitles[listNo], isNew, name, price, maxName,
                                               options, currentIcon, CreateIconItemTemplate(16), nameEn) { Owner = this };
            if (dialog.ShowDialog() != true) return;
            string newCode = (dialog.SelectedIcon as ToothIconOption)?.Code ?? "";

            try
            {
                using var context = App.ServiceProvider.GetService<ClinicContext>()!;
                Type type = typeof(List1).Assembly.GetType($"My_clinic.Models.List{listNo}")!;
                object? entity;
                if (isNew)
                {
                    entity = Activator.CreateInstance(type)!;
                    context.Add(entity);
                }
                else
                {
                    entity = id is int key ? context.Find(type, key) : null;
                    if (entity == null)
                    {
                        MessageBox.Show("لم يُعثر على الصنف في قاعدة البيانات (ربما حُذف). سيتم تحديث القائمة.", "تنبيه",
                            MessageBoxButton.OK, MessageBoxImage.Warning);
                        LoadTreatmentLists();
                        return;
                    }
                }

                type.GetProperty("Name")!.SetValue(entity, dialog.ItemName);
                type.GetProperty("NameEn")!.SetValue(entity, dialog.ItemNameEn);
                type.GetProperty("Price")!.SetValue(entity, dialog.Price);
                type.GetProperty("TreatmentCode")!.SetValue(entity, newCode);
                context.SaveChanges();
                // تحديث ترجمة اسم الصنف (أو تعبئتها تلقائياً إن تُركت فارغة)
                My_clinic.Helpers.CatalogSchemaHelper.EnsureEnglishNames(context);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"تعذر حفظ الصنف: {ex.GetBaseException().Message}", "خطأ",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            LoadTreatmentLists();
            // إعادة تحديد الصنف بعد التحديث
            box.SelectedItem = box.Items.Cast<object>()
                .FirstOrDefault(x => (GetProp(x, "RawName") as string)?.Trim() == dialog.ItemName);
            box.ScrollIntoView(box.SelectedItem);
        }

        #endregion

        #region المعالجات المختارة: تعديل الاسم والسعر والأيقونة

        /// <summary>أيقونة معالجة = مجلد داخل treatments/ (مثل fill أو rct) تُرسم صورته فوق صورة السن في الخريطة</summary>
        private sealed record ToothIconOption(string Code, string Label);

        private static readonly Dictionary<string, string> ToothIconLabels = new(StringComparer.OrdinalIgnoreCase)
        {
            ["fill"] = "حشوة",
            ["rct"] = "معالجة لبية",
            ["necrotic"] = "لبية عفنة",
            ["rerct"] = "إعادة معالجة لبية",
            ["ex"] = "قلع",
            ["implants"] = "زرعة",
            ["zircon"] = "تاج زيركون",
            ["metal"] = "تاج معدني",
            ["root"] = "جذر",
            ["doll"] = "دمية (مكان سن مقلوع)",
            ["caries"] = "نخر",
            ["pulpotomy"] = "بتر لب",
            ["post"] = "وتد وقلب",
            ["apico"] = "قطع ذروة",
            ["veneer"] = "فينير (قشرة)",
            ["temp"] = "تاج مؤقت",
            ["ortho"] = "تقويم (براكيت)",
            ["perio"] = "معالجة لثوية",
            ["missing"] = "سن مفقود",
            ["sealant"] = "ختم وقائي (سيلانت)",
            ["whitening"] = "تبييض",
            ["bicusp"] = "تضحيك (فصل جذري الرحى)",
            ["xray"] = "صورة أشعة",
            ["mta"] = "ذروة مفتوحة MTA",
            ["perforation"] = "انثقاب جذر",
            ["screw"] = "برغي",
            ["saddle"] = "سرج",
            ["cement"] = "تثبيت تاج",
            ["decement"] = "نزع تاج",
            ["lengthening"] = "تطويل تاج",
            ["gingivectomy"] = "تشذيب لثة",
            ["curettage"] = "تجريف مفتوح",
            ["implant_metal"] = "زرعة معدنية (جسم + دعامة)",
            ["implant_crown"] = "زرعة معدنية مع تاج",
            ["allon4"] = "All-on-4 (جسر كامل على 4 زرعات)",
            ["allon6"] = "All-on-6 (جسر كامل على 6 زرعات)",
        };

        private List<ToothIconOption>? _toothIconOptions;

        /// <summary>
        /// الأيقونات المتاحة = مجلدات treatments/ (عدا normal)؛ إضافة مجلد صور جديد يضيف أيقونة جديدة تلقائياً
        /// </summary>
        private List<ToothIconOption> GetToothIconOptions()
        {
            if (_toothIconOptions != null) return _toothIconOptions;

            var list = new List<ToothIconOption> { new("", "بدون أيقونة") };
            string root = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "treatments");
            if (Directory.Exists(root))
            {
                foreach (var dir in Directory.GetDirectories(root).Select(Path.GetFileName).OrderBy(d => d))
                {
                    // normal = صورة السن الأساسية، و *_imp مجلدات داخلية (مثل fullarch_imp) لا تُختار مباشرة
                    if (string.IsNullOrEmpty(dir) || dir.Equals("normal", StringComparison.OrdinalIgnoreCase)
                        || dir.EndsWith("_imp", StringComparison.OrdinalIgnoreCase)) continue;
                    list.Add(new(dir, IconLabel(dir)));
                }
            }
            return _toothIconOptions = list;
        }

        private readonly Dictionary<string, BitmapSource?> _iconThumbCache = new();

        /// <summary>صورة مصغرة لأيقونة المعالجة على شكل هذا السن</summary>
        private BitmapSource? GetIconThumbnail(int toothNum, string code)
        {
            string path = string.IsNullOrEmpty(code)
                ? GetDefaultImagePath(toothNum)
                : GetTreatmentSpecificImagePath(toothNum, code);
            if (_iconThumbCache.TryGetValue(path, out var cached)) return cached;

            BitmapSource? img = null;
            try
            {
                if (File.Exists(path))
                {
                    var bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.UriSource = new Uri(path, UriKind.Absolute);
                    bmp.DecodePixelHeight = 80;
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.EndInit();
                    bmp.Freeze();
                    img = bmp;
                }
            }
            catch
            {
                // صورة تالفة: نعرض الاسم فقط
            }
            return _iconThumbCache[path] = img;
        }

        private static string FormatCodes(IEnumerable<SimpleTreatment> items) =>
            string.Join(".", items.Select(x => x.Code?.Trim()).Where(c => !string.IsNullOrEmpty(c)).Distinct());

        /// <summary>
        /// إعادة بناء قائمة "المعالجات المختارة": بطاقة لكل سن/فك، وفيها لكل معالجة:
        /// الاسم والسعر (قابلان للتعديل) وأيقونة الخريطة، مع معاينة صورة السن بالأيقونات المختارة
        /// </summary>
        private void RenderSelectedTreatments()
        {
            SelectedTreatmentsPanel.Children.Clear();

            foreach (var (key, items) in teethTreatments.ToList())
            {
                if (items.Count == 0) continue;
                bool isTooth = !JawScopeKeys.ContainsKey(key);

                var card = new Border
                {
                    Background = Brushes.White,
                    BorderBrush = new SolidColorBrush(Color.FromRgb(0xBB, 0xDE, 0xFB)),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(10),
                    Padding = new Thickness(8),
                    Margin = new Thickness(0, 0, 0, 8)
                };
                var cardPanel = new StackPanel();
                card.Child = cardPanel;

                // رأس البطاقة: معاينة السن + العنوان + حذف الكل
                var header = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
                var removeAll = new Button
                {
                    Content = "🗑️",
                    Width = 28,
                    Height = 26,
                    ToolTip = "حذف كل معالجات " + SelectionKeyLabel(key).TrimEnd(' ', ':'),
                    Background = new SolidColorBrush(Color.FromRgb(0xFF, 0xEB, 0xEE)),
                    BorderThickness = new Thickness(0)
                };
                removeAll.Click += (_, __) =>
                {
                    teethTreatments.Remove(key);
                    RenderSelectedTreatments();
                };
                DockPanel.SetDock(removeAll, Dock.Left);
                header.Children.Add(removeAll);

                Image? preview = null;
                if (isTooth)
                {
                    preview = new Image { Height = 56, Width = 36, Margin = new Thickness(0, 0, 8, 0), ToolTip = "معاينة السن في الخريطة" };
                    DockPanel.SetDock(preview, Dock.Right);
                    header.Children.Add(preview);
                }
                header.Children.Add(new TextBlock
                {
                    Text = isTooth ? $"🦷 السن {key}" : $"😁 {JawScopeKeys[key]}",
                    FontSize = 15,
                    FontWeight = FontWeights.Bold,
                    Foreground = new SolidColorBrush(Color.FromRgb(0x0D, 0x47, 0xA1)),
                    VerticalAlignment = VerticalAlignment.Center
                });
                cardPanel.Children.Add(header);

                void refreshPreview()
                {
                    if (preview == null) return;
                    var codes = items.Select(x => x.Code?.Trim() ?? "").Where(c => c.Length > 0).Distinct().ToList();
                    try { preview.Source = codes.Count > 0 ? CreateLayeredToothImage(key, codes) : GetIconThumbnail(key, ""); }
                    catch { preview.Source = null; }
                    TotalCodeText.Text = FormatCodes(items);
                }
                refreshPreview();

                foreach (var item in items.ToList())
                    cardPanel.Children.Add(CreateSelectedTreatmentRow(key, isTooth, item, items, refreshPreview));

                SelectedTreatmentsPanel.Children.Add(card);
            }

            if (SelectedTreatmentsPanel.Children.Count == 0)
            {
                TotalCodeText.Text = "";
                SelectedTreatmentsPanel.Children.Add(new TextBlock
                {
                    Text = "حدد الأسنان ثم انقر مرتين على المعالجة لإضافتها هنا.\nبعدها يمكنك تعديل الاسم والسعر واختيار أيقونة الخريطة.",
                    Foreground = Brushes.Gray,
                    TextWrapping = TextWrapping.Wrap,
                    TextAlignment = TextAlignment.Center,
                    Margin = new Thickness(0, 20, 0, 0)
                });
            }

            UpdateTotalPrice();
        }

        /// <summary>
        /// سطر معالجة واحدة: [الاسم] ثم [السعر] [الأيقونة] [حذف]
        /// </summary>
        private FrameworkElement CreateSelectedTreatmentRow(int key, bool isTooth, SimpleTreatment item,
                                                            List<SimpleTreatment> owner, Action refreshPreview)
        {
            var row = new Grid { Margin = new Thickness(0, 2, 0, 6) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(100) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.RowDefinitions.Add(new RowDefinition());
            row.RowDefinitions.Add(new RowDefinition());

            // الاسم
            var nameBox = new TextBox
            {
                Text = Localization.Loc.Data(item.Name),
                FontSize = 13,
                Height = 28,
                Padding = new Thickness(4, 2, 4, 2),
                VerticalContentAlignment = VerticalAlignment.Center,
                ToolTip = "اسم المعالجة (قابل للتعديل)"
            };
            nameBox.TextChanged += (_, __) => item.Name = nameBox.Text.Trim();
            Grid.SetColumnSpan(nameBox, 2);
            row.Children.Add(nameBox);

            // حذف هذه المعالجة فقط
            var remove = new Button
            {
                Content = "✕",
                Width = 26,
                Height = 26,
                Margin = new Thickness(4, 0, 0, 0),
                FontWeight = FontWeights.Bold,
                Foreground = Brushes.White,
                Background = Brushes.OrangeRed,
                BorderThickness = new Thickness(0),
                ToolTip = "حذف هذه المعالجة"
            };
            remove.Click += (_, __) =>
            {
                owner.Remove(item);
                if (owner.Count == 0) teethTreatments.Remove(key);
                RenderSelectedTreatments();
            };
            Grid.SetColumn(remove, 2);
            row.Children.Add(remove);

            // السعر
            var priceBox = new TextBox
            {
                Text = item.Price.ToString("N0"),
                FontSize = 13,
                Height = 28,
                Margin = new Thickness(0, 4, 0, 0),
                Padding = new Thickness(4, 2, 4, 2),
                VerticalContentAlignment = VerticalAlignment.Center,
                FlowDirection = FlowDirection.LeftToRight,
                TextAlignment = TextAlignment.Right,
                ToolTip = "السعر (قابل للتعديل)"
            };
            var normalBorder = priceBox.BorderBrush;
            priceBox.TextChanged += (_, __) =>
            {
                string text = priceBox.Text.Trim().Replace(",", "");
                if (text.Length == 0) text = "0";
                if (decimal.TryParse(text, System.Globalization.NumberStyles.Number,
                        System.Globalization.CultureInfo.InvariantCulture, out decimal v) && v >= 0)
                {
                    item.Price = v;
                    priceBox.BorderBrush = normalBorder;
                    UpdateTotalPrice();
                }
                else
                {
                    priceBox.BorderBrush = Brushes.Red;
                }
            };
            priceBox.LostFocus += (_, __) => priceBox.Text = item.Price.ToString("N0");
            Grid.SetRow(priceBox, 1);
            row.Children.Add(priceBox);

            // الأيقونة على الخريطة (للأسنان فقط)
            // الأيقونة على الخريطة: للسن نفسه، أو لكل أسنان الفك في معالجات الفك (مثل حاصرات التقويم)
            {
                int sampleTooth = isTooth ? key : key == 102 ? 46 : 16;
                var iconCombo = new ComboBox
                {
                    Height = 28,
                    Margin = new Thickness(6, 4, 0, 0),
                    ToolTip = isTooth
                        ? "الأيقونة التي تظهر على صورة السن في خريطة الأسنان"
                        : "الأيقونة التي تظهر على كل أسنان " + JawScopeKeys[key] + " في خريطة الأسنان",
                    ItemTemplate = CreateIconItemTemplate(sampleTooth)
                };
                var options = GetToothIconOptions().ToList();
                // كود غير موجود كمجلد (قديم/مخصص) يبقى ظاهراً حتى لا يضيع
                if (!string.IsNullOrEmpty(item.Code) && !options.Any(o => o.Code.Equals(item.Code, StringComparison.OrdinalIgnoreCase)))
                    options.Add(new ToothIconOption(item.Code, IconLabel(item.Code)));
                iconCombo.ItemsSource = options;
                iconCombo.SelectedItem = options.FirstOrDefault(o => o.Code.Equals(item.Code ?? "", StringComparison.OrdinalIgnoreCase)) ?? options[0];
                iconCombo.SelectionChanged += (_, __) =>
                {
                    if (iconCombo.SelectedItem is ToothIconOption opt)
                    {
                        item.Code = opt.Code;
                        refreshPreview();
                    }
                };
                Grid.SetRow(iconCombo, 1);
                Grid.SetColumn(iconCombo, 1);
                Grid.SetColumnSpan(iconCombo, 2);
                row.Children.Add(iconCombo);
            }

            return row;
        }

        /// <summary>قالب عنصر الأيقونة: صورة مصغرة على شكل السن + الاسم</summary>
        private DataTemplate CreateIconItemTemplate(int toothNum)
        {
            var panel = new FrameworkElementFactory(typeof(StackPanel));
            panel.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);

            var img = new FrameworkElementFactory(typeof(Image));
            img.SetValue(FrameworkElement.HeightProperty, 22.0);
            img.SetValue(FrameworkElement.WidthProperty, 16.0);
            img.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 0, 6, 0));
            img.SetBinding(Image.SourceProperty, new Binding("Code") { Converter = new IconThumbConverter(this, toothNum) });
            panel.AppendChild(img);

            var text = new FrameworkElementFactory(typeof(TextBlock));
            text.SetBinding(TextBlock.TextProperty, new Binding("Label"));
            text.SetValue(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center);
            panel.AppendChild(text);

            return new DataTemplate { VisualTree = panel };
        }

        private sealed class IconThumbConverter : IValueConverter
        {
            private readonly PatientDetailsWindow _owner;
            private readonly int _tooth;
            public IconThumbConverter(PatientDetailsWindow owner, int tooth) { _owner = owner; _tooth = tooth; }

            public object? Convert(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture)
                => _owner.GetIconThumbnail(_tooth, value as string ?? "");

            public object ConvertBack(object? value, Type targetType, object? parameter, System.Globalization.CultureInfo culture)
                => throw new NotSupportedException();
        }

        #endregion

        private void ResetButton_Click(object sender, RoutedEventArgs e)
        {
            foreach (var check in allTeethCheckboxes)
                check.IsChecked = false;
            teethTreatments.Clear();
            RenderSelectedTreatments();
        }

        private void UpdateTotalPrice()
        {
            decimal total = 0;
            foreach (var tooth in teethTreatments.Values)
                total += tooth.Sum(t => t.Price);
            TotalPriceText.Text = $"مجموع التكلفة: {total:N0}";
        }

        private void SaveTreatmentsButton_Click(object sender, RoutedEventArgs e)
        {
            if (CycleComboBox.SelectedItem == null)
            {
                MessageBox.Show("يرجى تحديد دورة علاجية!");
                return;
            }

            int cycle = (int)CycleComboBox.SelectedItem;
            if (cycle == 0)
            {
                MessageBox.Show("لا يمكن إضافة معالجة عندما يكون خيار 'كل الدورات' محددًا، يرجى اختيار دورة محددة.");
                return;
            }

            var context = App.ServiceProvider.GetService<ClinicContext>();

            foreach (var kvp in teethTreatments)
            {
                int toothNum = kvp.Key;
                var treatments = kvp.Value;
                if (treatments.Count == 0) continue;

                string names = string.Join(" + ", treatments.Select(x => Localization.Loc.ToStored(x.Name?.Trim())).Where(n => !string.IsNullOrEmpty(n)));
                decimal total = treatments.Sum(x => x.Price);
                string codes = FormatCodes(treatments);
                var treatment = new Treatment
                {
                    Pid = patientInfo.Id,
                    Tooth = JawScopeKeys.TryGetValue(toothNum, out var jaw) ? jaw : toothNum.ToString(),
                    Price = total,
                    Treatment1 = names,
                    TreatmentCode = codes,
                    Cycle = cycle,
                    TreatDate = DateTime.Now.ToString("yyyy-MM-dd")
                };
                context.Treatments.Add(treatment);
            }

            context.SaveChanges();
            MessageBox.Show("تم حفظ جميع المعالجات!", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
            ResetButton_Click(null, null);
            int currentSelectedCycle = (int)CycleComboBox.SelectedItem;
            LoadTreatmentsAndTeethImages(currentSelectedCycle);
            UpdateFinancialSummary();
        }

        private void LoadCycles()
        {
            var context = App.ServiceProvider.GetService<ClinicContext>();

            var patientMaxCycle = context.Infos
                .Where(i => i.Id == patientInfo.Id)
                .Select(i => i.Cycle)
                .FirstOrDefault();

            var treatmentMaxCycle = 0;
            var treatmentExists = context.Treatments.Any(t => t.Pid == patientInfo.Id);
            if (treatmentExists)
            {
                treatmentMaxCycle = context.Treatments
                    .Where(t => t.Pid == patientInfo.Id)
                    .Max(t => t.Cycle);
            }

            var sessionMaxCycle = 0;
            var sessionExists = context.CurrentTreats.Any(c => c.Pid == patientInfo.Id);
            if (sessionExists)
            {
                sessionMaxCycle = context.CurrentTreats
                    .Where(c => c.Pid == patientInfo.Id)
                    .Max(c => c.Cycle);
            }

            int maxCycle = Math.Max(patientMaxCycle, Math.Max(treatmentMaxCycle, sessionMaxCycle));
            if (maxCycle < 1) maxCycle = 1;

            var patientInfo_db = context.Infos.FirstOrDefault(i => i.Id == patientInfo.Id);
            if (patientInfo_db != null && patientInfo_db.Cycle < maxCycle)
            {
                patientInfo_db.Cycle = maxCycle;
                context.SaveChanges();
            }

            var cyclesList = Enumerable.Range(1, maxCycle).ToList();
            cyclesList.Insert(0, 0);

            int currentSelected = CycleComboBox.SelectedItem != null ? (int)CycleComboBox.SelectedItem : 0;

            CycleComboBox.ItemsSource = cyclesList;

            if (cyclesList.Contains(currentSelected))
            {
                CycleComboBox.SelectedItem = currentSelected;
            }
            else
            {
                CycleComboBox.SelectedIndex = 0;
            }
        }

        private void RefreshCyclesComboBox()
        {
            int currentSelection = CycleComboBox.SelectedItem != null ? (int)CycleComboBox.SelectedItem : 0;
            LoadCycles();

            if (CycleComboBox.Items.Contains(currentSelection))
            {
                CycleComboBox.SelectedItem = currentSelection;
            }
            else
            {
                CycleComboBox.SelectedIndex = 0;
            }
        }

        private void CycleComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            int selectedCycle = (int)CycleComboBox.SelectedItem;
            _multiSelectedTeeth.Clear();
            UpdateToothSelectionBar();
            LoadTreatmentsAndTeethImages(selectedCycle);
            UpdateFinancialSummary();
            LoadTreatmentList();
            UpdateFinancialSummary();
            LoadCurrentTreatList();
            UpdateFinancialSummary();
            LoadCurrentTreatList();
        }

        private void LoadTreatmentList()
        {
            var context = App.ServiceProvider.GetService<ClinicContext>();
            if (CycleComboBox.SelectedItem == null) return;

            int selectedCycle = (int)CycleComboBox.SelectedItem;

            var treatmentsQuery = context.Treatments.Where(t => t.Pid == patientInfo.Id);

            if (selectedCycle != 0)
                treatmentsQuery = treatmentsQuery.Where(t => t.Cycle == selectedCycle);

            var treatments = treatmentsQuery
                .OrderBy(t => t.Id)
                .Select(t => new
                {
                    t.Id,
                    t.Tooth,
                    t.Treatment1,
                    t.Price,
                    t.TreatmentCode,
                    t.TreatDate,
                    t.Cycle,
                })
                .ToList();

            TreatmentListView.ItemsSource = treatments;
            ApplyTreatmentView(); // التجميع وإخفاء الأسنان المنتهية
        }

        private void SaveTreatmentButton_Click(object sender, RoutedEventArgs e)
        {
            if (editingTreatmentId == null) return;

            var context = App.ServiceProvider.GetService<ClinicContext>();

            var treatment = context.Treatments.FirstOrDefault(t => t.Id == editingTreatmentId.Value);
            if (treatment == null) return;

            treatment.Tooth = ToothTextBox.Text.Trim();
            treatment.Treatment1 = Localization.Loc.ToStored(SessionNameTextBox.Text.Trim());
            treatment.Price = decimal.TryParse(PayTextBox.Text.Trim(), out decimal pr) ? pr : (decimal?)null;

            context.SaveChanges();

            editingTreatmentId = null;
            AddSessionButton.IsEnabled = true;
            ToothTextBox.Text = "";
            SessionNameTextBox.Text = "";
            EndStageCheckBox.IsChecked = false;
            PayTextBox.Text = "";
            AddSessionDatePicker.SetNow();

            LoadTreatmentList();
            UpdateFinancialSummary();
        }

        private void TreatmentListView_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (TreatmentListView.SelectedItem == null) return;
            dynamic selected = TreatmentListView.SelectedItem;
            editingTreatmentId = selected.Id;

            EditToothTextBox.Text = selected.Tooth ?? "";
            EditTreatmentNameTextBox.Text = Localization.Loc.Data(selected.Treatment1);
            EditPriceTextBox.Text = selected.Price?.ToString() ?? "";

            TreatmentEditPanel.Visibility = Visibility.Visible;
        }

        private void CurrentTreatListView_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (CurrentTreatListView.SelectedItem == null) return;

            dynamic selected = CurrentTreatListView.SelectedItem;
            editingSessionId = selected.Id;

            // ملء بيانات التعديل
            EditSessionToothTextBox.Text = Helpers.JawSession.Label((int?)selected.ToothNumber);
            EditSessionNameTextBox.Text = Localization.Loc.Data(selected.CurrentTreat1);
            EditSessionPayTextBox.Text = selected.PaidAmount?.ToString() ?? "";
            EditSessionDatePicker.SetStamp(selected.TreatDate);

            // إظهار قسم التعديل فقط عند النقر مرتين
            SessionEditPanel.Visibility = Visibility.Visible;
        }

        private void UpdateFinancialSummary()
        {
            var context = App.ServiceProvider.GetService<ClinicContext>();
            if (CycleComboBox.SelectedItem == null) return;
            int selectedCycle = (int)CycleComboBox.SelectedItem;

            decimal totalCost = 0;
            decimal totalPaid = 0;

            if (selectedCycle == 0)
            {
                totalCost = context.Treatments.Where(t => t.Pid == patientInfo.Id).Sum(t => (decimal?)t.Price) ?? 0;
                totalPaid = context.CurrentTreats.Where(c => c.Pid == patientInfo.Id).Sum(c => (decimal?)c.PaidAmount) ?? 0;
            }
            else
            {
                totalCost = context.Treatments.Where(t => t.Pid == patientInfo.Id && t.Cycle == selectedCycle).Sum(t => (decimal?)t.Price) ?? 0;
                totalPaid = context.CurrentTreats.Where(c => c.Pid == patientInfo.Id && c.Cycle == selectedCycle).Sum(c => (decimal?)c.PaidAmount) ?? 0;
            }

            decimal remain = totalCost - totalPaid;

            // عند إخفاء الأسنان المنتهية: الحساب من البطاقات الظاهرة فقط، مع إبقاء الإجمالي الكامل للمرجع
            if (HideFinishedTeethCheckBox?.IsChecked == true)
            {
                var hidden = GetHideableTeeth(); // منتهية ومسددة بعد توزيع الدفعات

                // بعد التوزيع رصيد كل سن مخفي = 0 بالضبط، أي أن المدفوع المنسوب له = تكلفته.
                // لذلك نطرح تكلفة الأسنان المخفية من المجموع ومن المدفوع، ويبقى المتبقي كما هو.
                decimal hiddenCost = context.Treatments
                    .Where(t => t.Pid == patientInfo.Id && (selectedCycle == 0 || t.Cycle == selectedCycle))
                    .Select(t => new { t.Tooth, t.Cycle, t.Price })
                    .ToList()
                    .Where(t => int.TryParse(t.Tooth?.Trim(), out int tooth) && hidden.Contains((tooth, t.Cycle)))
                    .Sum(t => t.Price ?? 0);

                decimal visibleCost = totalCost - hiddenCost;
                decimal visiblePaid = totalPaid - hiddenCost;
                decimal visibleRemain = visibleCost - visiblePaid;

                FinancialSummaryTextBlock.Inlines.Clear();
                FinancialSummaryTextBlock.Inlines.Add(new System.Windows.Documents.Run(
                    $"بدون المنتهية ← مجموع العلاج: {visibleCost:N0} | المدفوع: {visiblePaid:N0} | المتبقي: {visibleRemain:N0}"));
                FinancialSummaryTextBlock.Inlines.Add(new System.Windows.Documents.LineBreak());
                FinancialSummaryTextBlock.Inlines.Add(new System.Windows.Documents.Run(
                    $"الإجمالي الكامل ← مجموع العلاج: {totalCost:N0} | المدفوع: {totalPaid:N0} | المتبقي: {remain:N0}")
                {
                    FontSize = 14,
                    FontWeight = FontWeights.Normal
                });
                return;
            }

            FinancialSummaryTextBlock.Text = $"مجموع العلاج: {totalCost:N0} | المدفوع: {totalPaid:N0} | المتبقي: {remain:N0}";
        }

        private void AddSessionButton_Click(object sender, RoutedEventArgs e)
        {
            var context = App.ServiceProvider.GetService<ClinicContext>();
            if (CycleComboBox.SelectedItem == null) return;
            int selectedCycle = (int)CycleComboBox.SelectedItem;
            if (selectedCycle == 0) return;

            int? toothNumber = Helpers.JawSession.TryParse(ToothTextBox.Text, out int tn) ? tn : (int?)null;
            string sessionName = Localization.Loc.ToStored(SessionNameTextBox.Text.Trim());
            // خيار end stage: إضافة العبارة إلى آخر اسم الجلسة (مثلاً "حشوة تجميلية end stage")
            if (EndStageCheckBox.IsChecked == true)
                sessionName = AddEndStage(sessionName);
            int? paidAmount = int.TryParse(PayTextBox.Text, out int payVal) ? payVal : (int?)null;
            // التاريخ والساعة من أداة الاختيار (افتراضياً الآن، ويمكن اختيار تاريخ سابق)
            if (!AddSessionDatePicker.TryGetStamp(out string treatDate)) return;
            AddSessionNextVisit.CommitText();

            var newSession = new CurrentTreat
            {
                Pid = patientInfo.Id,
                Cycle = selectedCycle,
                ToothNumber = toothNumber,
                CurrentTreat1 = sessionName,
                PaidAmount = paidAmount,
                TreatDate = treatDate,
                NextVisit = SessionNextVisitValue(AddSessionNextVisit.SelectedDate)
            };

            context.CurrentTreats.Add(newSession);
            context.SaveChanges();

            // إخفاء قسم التعديل بعد الإضافة
            SessionEditPanel.Visibility = Visibility.Collapsed;
            editingSessionId = null;

            // تحديث الجدول والملخص المالي
            LoadCurrentTreatListByCycle(selectedCycle);
            RefreshTeethChart(); // خريطة الأسنان تتأثر بالجلسات (end stage / باقي الحساب / التلميح)
            UpdateFinancialSummary();

            // إعادة تعيين الحقول
            ToothTextBox.Text = "";
            SessionNameTextBox.Text = "";
            EndStageCheckBox.IsChecked = false;
            PayTextBox.Text = "";
            AddSessionDatePicker.SetNow();

            // رسالة نجاح
            MessageBox.Show("✅ تم إضافة الجلسة بنجاح وتحديث الجدول", "نجاح العملية",
                          MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void LoadCurrentTreatList()
        {
            var context = App.ServiceProvider.GetService<ClinicContext>();
            if (CycleComboBox.SelectedItem == null) return;

            int selectedCycle = (int)CycleComboBox.SelectedItem;

            var sessionsQuery = context.CurrentTreats.Where(s => s.Pid == patientInfo.Id);
            if (selectedCycle != 0)
                sessionsQuery = sessionsQuery.Where(s => s.Cycle == selectedCycle);

            var sessions = sessionsQuery
                .Select(s => new
                {
                    s.Id,
                    s.ToothNumber,
                    s.CurrentTreat1,
                    s.Cycle,
                    s.PaidAmount,
                    s.TreatDate,
                    s.NextVisit
                })
                .ToList();

            CurrentTreatListView.ItemsSource = sessions;
            ApplyTreatmentView(); // التجميع وإخفاء الأسنان المنتهية

            // تطبيق التجميع المحدد حالياً
            if (GroupingComboBox.SelectedItem != null)
            {
                var selectedItem = GroupingComboBox.SelectedItem as ComboBoxItem;
                string groupingType = selectedItem.Tag?.ToString();
                ApplyGrouping(groupingType);
            }
        }

        private void SaveTreatmentEditButton_Click(object sender, RoutedEventArgs e)
        {
            if (editingTreatmentId == null) return;

            var context = App.ServiceProvider.GetService<ClinicContext>();
            var treatment = context.Treatments.FirstOrDefault(t => t.Id == editingTreatmentId.Value);
            if (treatment == null) return;

            treatment.Tooth = EditToothTextBox.Text.Trim();
            treatment.Treatment1 = Localization.Loc.ToStored(EditTreatmentNameTextBox.Text.Trim());
            treatment.Price = decimal.TryParse(EditPriceTextBox.Text, out decimal pr) ? pr : (decimal?)null;

            context.SaveChanges();

            editingTreatmentId = null;
            TreatmentEditPanel.Visibility = Visibility.Collapsed;
            LoadTreatmentList();
            UpdateFinancialSummary();
        }

        private void SaveSessionEditButton_Click(object sender, RoutedEventArgs e)
        {
            if (editingSessionId == null) return;

            var context = App.ServiceProvider.GetService<ClinicContext>();
            var session = context.CurrentTreats.FirstOrDefault(c => c.Id == editingSessionId.Value);
            if (session == null) return;

            // التاريخ: جلسة قديمة بدون تاريخ تبقى كذلك ما لم يُختر لها تاريخ
            string? newDate = session.TreatDate;
            if (EditSessionDatePicker.HasDate)
            {
                if (!EditSessionDatePicker.TryGetStamp(out string stamp)) return;
                newDate = stamp;
            }

            // حفظ التعديلات
            session.ToothNumber = Helpers.JawSession.TryParse(EditSessionToothTextBox.Text, out int tn) ? tn : (int?)null;
            session.CurrentTreat1 = Localization.Loc.ToStored(EditSessionNameTextBox.Text.Trim());
            session.PaidAmount = int.TryParse(EditSessionPayTextBox.Text.Trim(), out int payVal) ? payVal : (int?)null;
            session.TreatDate = newDate;

            context.SaveChanges();

            // إعادة تعيين المتغيرات وإخفاء قسم التعديل
            editingSessionId = null;
            SessionEditPanel.Visibility = Visibility.Collapsed;

            // تحديث الجدول والملخص المالي
            int selectedCycle = (int)CycleComboBox.SelectedItem;
            LoadCurrentTreatListByCycle(selectedCycle);
            RefreshTeethChart(); // خريطة الأسنان تتأثر بالجلسات (end stage / باقي الحساب / التلميح)
            UpdateFinancialSummary();

            // رسالة نجاح
            MessageBox.Show("✅ تم حفظ التعديلات بنجاح وتحديث الجدول", "نجاح العملية",
                          MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void DeleteSessionMenuItem_Click(object sender, RoutedEventArgs e)
        {
            if (CurrentTreatListView.SelectedItem == null) return;

            dynamic selected = CurrentTreatListView.SelectedItem;
            int id = selected.Id;

            var result = MessageBox.Show("هل أنت متأكد من حذف هذه الجلسة؟", "تأكيد الحذف",
                                       MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (result != MessageBoxResult.Yes)
                return;

            var context = App.ServiceProvider.GetService<ClinicContext>();
            var session = context.CurrentTreats.FirstOrDefault(s => s.Id == id);
            if (session != null)
            {
                context.CurrentTreats.Remove(session);
                context.SaveChanges();

                // إخفاء قسم التعديل إذا كان مفتوحاً
                SessionEditPanel.Visibility = Visibility.Collapsed;
                editingSessionId = null;

                // تحديث الجدول والملخص المالي
                int selectedCycle = (int)CycleComboBox.SelectedItem;
                LoadCurrentTreatListByCycle(selectedCycle);
                RefreshTeethChart(); // خريطة الأسنان تتأثر بالجلسات (end stage / باقي الحساب / التلميح)
                UpdateFinancialSummary();

                CancelNextVisit();

                // رسالة نجاح
                MessageBox.Show("✅ تم حذف الجلسة بنجاح وتحديث الجدول", "نجاح العملية",
                              MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        private void CurrentTreatListView_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (CurrentTreatListView.SelectedItem == null) return;
            dynamic selected = CurrentTreatListView.SelectedItem;
            ToothTextBox.Text = Helpers.JawSession.Label((int?)selected.ToothNumber);
            SelectedCycleTextBox.Text = selected.Cycle?.ToString() ?? "";
        }

        private void CancelTreatmentEditButton_Click(object sender, RoutedEventArgs e)
        {
            editingTreatmentId = null;
            TreatmentEditPanel.Visibility = Visibility.Collapsed;
        }

        private void CancelSessionEditButton_Click(object sender, RoutedEventArgs e)
        {
            // إعادة تعيين المتغيرات
            editingSessionId = null;

            // مسح الحقول
            EditSessionToothTextBox.Text = "";
            EditSessionNameTextBox.Text = "";
            EditSessionPayTextBox.Text = "";
            EditSessionDatePicker.SetStamp(null);

            // إخفاء قسم التعديل
            SessionEditPanel.Visibility = Visibility.Collapsed;
        }

        private void CloseCycleButton_Click(object sender, RoutedEventArgs e)
        {
            var context = App.ServiceProvider.GetService<ClinicContext>();

            var patient = context.Infos.FirstOrDefault(i => i.Id == patientInfo.Id);
            if (patient == null)
            {
                MessageBox.Show("لا يوجد بيانات للمريض.");
                return;
            }

            patient.Cycle = (patient.Cycle < 1 ? 1 : patient.Cycle) + 1;
            context.SaveChanges();

            LoadCycles();
            CycleComboBox.SelectedIndex = patient.Cycle;

            LoadTreatmentList();
            LoadCurrentTreatList();
            UpdateFinancialSummary();

            MessageBox.Show("تم إغلاق الدورة العلاجية وفتح دورة جديدة.", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void TreatmentListView_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (TreatmentListView.SelectedItem == null) return;
            dynamic selected = TreatmentListView.SelectedItem;
            ToothTextBox.Text = selected.Tooth ?? "";
            if (selected.Cycle != null)
                CycleComboBox.SelectedItem = selected.Cycle;
            SelectedCycleTextBox.Text = selected.Cycle?.ToString() ?? "";
        }

        private void EditTreatmentMenuItem_Click(object sender, RoutedEventArgs e)
        {
            if (TreatmentListView.SelectedItem == null) return;
            dynamic selected = TreatmentListView.SelectedItem;
            editingTreatmentId = selected.Id;

            EditToothTextBox.Text = selected.Tooth ?? "";
            EditTreatmentNameTextBox.Text = Localization.Loc.Data(selected.Treatment1);
            EditPriceTextBox.Text = selected.Price?.ToString() ?? "";

            TreatmentEditPanel.Visibility = Visibility.Visible;
        }

        private void DeleteTreatmentMenuItem_Click(object sender, RoutedEventArgs e)
        {
            if (TreatmentListView.SelectedItem == null) return;

            dynamic selected = TreatmentListView.SelectedItem;
            int id = selected.Id;

            var result = MessageBox.Show("هل أنت متأكد من حذف هذه المعالجة؟", "تأكيد الحذف", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (result != MessageBoxResult.Yes)
                return;

            var context = App.ServiceProvider.GetService<ClinicContext>();
            var treatment = context.Treatments.FirstOrDefault(t => t.Id == id);
            if (treatment != null)
            {
                context.Treatments.Remove(treatment);
                context.SaveChanges();
                LoadTreatmentList();
                UpdateFinancialSummary();
            }
        }

        private void PatientTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            // SelectionChanged حدث متصاعد: تحديد عنصر في قائمة/معرض داخل التبويب يصل هنا أيضاً.
            // نتجاهله وإلا أُعيد تحميل القائمة فوراً وضاع التحديد (فلا يعمل الحذف/التعديل/العرض)
            if (!ReferenceEquals(e.OriginalSource, PatientTabs)) return;

            if (PatientTabs.SelectedItem is TabItem selectedTab)
            {
                if (selectedTab.Header.ToString() == "المعالجات الجارية")
                {
                    LoadTreatmentList();
                    LoadCurrentTreatList();
                    UpdateFinancialSummary();
                }
                else if (ReferenceEquals(selectedTab, XrayTab))
                {
                    RefreshFilesList();
                }
            }
        }

        #region صور الأشعة: المعرض، السحب والإفلات، العارض

        /// <summary>بطاقة صورة في المعرض</summary>
        private sealed class XrayCard
        {
            public PatientFile File { get; init; } = null!;
            public string Path { get; init; } = "";
            public BitmapSource? Thumb { get; init; }
            public string Placeholder { get; init; } = "";
            public string Name => File.FileName ?? "";
            public string TypeText => string.IsNullOrWhiteSpace(File.FileType) ? "صورة" : File.FileType!;
            public string ToothText => string.IsNullOrWhiteSpace(File.Tooth) ? "" : $"🦷 {File.Tooth}";
            public string DateText => "📅 " + File.UploadDate.ToString("yyyy/MM/dd  HH:mm", System.Globalization.CultureInfo.InvariantCulture);
        }

        private List<PatientFile> _allXrays = new();
        private readonly Dictionary<string, BitmapSource?> _xrayThumbCache = new();
        private Dictionary<int, int> _xrayCountByTooth = new();

        private void RefreshFilesList()
        {
            try
            {
                _allXrays = filesManager.GetAllFiles();
            }
            catch (Exception ex)
            {
                _allXrays = new List<PatientFile>();
                MessageBox.Show("تعذر تحميل صور الأشعة: " + ex.GetBaseException().Message, "خطأ",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }

            // خيارات تصفية النوع: الكل + الأنواع الموجودة فعلاً
            if (XrayTypeFilter.ItemsSource == null || XrayTypeFilter.Items.Count != 1 + PatientFilesManager.XrayTypes.Length)
            {
                XrayTypeFilter.SelectionChanged -= XrayFilter_Changed;
                XrayTypeFilter.ItemsSource = new[] { "الكل" }.Concat(PatientFilesManager.XrayTypes).ToList();
                XrayTypeFilter.SelectedIndex = 0;
                XrayTypeFilter.SelectionChanged += XrayFilter_Changed;
            }

            ApplyXrayFilter();
        }

        private void XrayFilter_Changed(object sender, EventArgs e) => ApplyXrayFilter();

        private void ApplyXrayFilter()
        {
            if (PatientFilesListView == null || XrayTypeFilter == null) return;

            string type = XrayTypeFilter.SelectedItem as string ?? "الكل";
            string tooth = XrayToothFilter.Text.Trim();

            var cards = _allXrays
                .Where(f => type == "الكل" || f.FileType == type)
                .Where(f => tooth.Length == 0 ||
                            (f.Tooth ?? "").Split(',').Any(t => t.Trim() == tooth))
                .Select(MakeXrayCard)
                .ToList();

            PatientFilesListView.ItemsSource = cards;
            XrayCountText.Text = cards.Count == _allXrays.Count
                ? $"{_allXrays.Count} صورة"
                : $"{cards.Count} من {_allXrays.Count} صورة";
            XrayEmptyText.Visibility = _allXrays.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private XrayCard MakeXrayCard(PatientFile f)
        {
            string path = PatientFilesManager.ResolvePath(f);
            bool exists = System.IO.File.Exists(path);
            BitmapSource? thumb = null;
            if (exists && PatientFilesManager.IsImage(path))
            {
                string key = path + "|" + System.IO.File.GetLastWriteTimeUtc(path).Ticks;
                if (!_xrayThumbCache.TryGetValue(key, out thumb))
                    _xrayThumbCache[key] = thumb = XrayViewerWindow.LoadBitmap(path, 260);
            }
            return new XrayCard
            {
                File = f,
                Path = path,
                Thumb = thumb,
                Placeholder = !exists ? "⚠️ الملف غير موجود"
                            : thumb == null ? "📄 " + System.IO.Path.GetExtension(path).ToUpperInvariant().TrimStart('.')
                            : ""
            };
        }

        private XrayCard? SelectedXray => PatientFilesListView.SelectedItem as XrayCard;

        private void AddImageButton_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Title = Localization.Loc.T("اختر صور الأشعة"),
                Multiselect = true,
                Filter = Localization.Loc.T("صور الأشعة|") + string.Join(";", PatientFilesManager.AcceptedExtensions.Select(x => "*" + x)) + Localization.Loc.T("|كل الملفات|*.*")
            };
            if (dialog.ShowDialog() == true)
                ImportXrays(dialog.FileNames, tooth: null);
        }

        /// <summary>اسم مقروء لصورة جديدة: "صورة ذروية - السن 16 - 2026-12-01 18-40"</summary>
        private static string XrayDisplayName(string type, string? tooth) =>
            string.Join(" - ", new[] { type, string.IsNullOrWhiteSpace(tooth) ? null : $"السن {tooth}",
                                       DateTime.Now.ToString("yyyy-MM-dd HH-mm", System.Globalization.CultureInfo.InvariantCulture) }
                .Where(x => x != null));

        /// <summary>
        /// التقاط من السنسور: رقم السن والنوع ← مراقبة مجلد السنسور ← تحويل .iosb ← إضافة للمريض ← عرضها
        /// </summary>
        private void SensorCaptureButton_Click(object sender, RoutedEventArgs e) => CaptureFromSensor(tooth: null);

        private void CaptureFromSensor(string? tooth) => CaptureFromSensor(tooth, this, openInTab: true);

        /// <param name="owner">النافذة التي تظهر فوقها نوافذ الالتقاط (صفحة المريض أو مخطط الأسنان المصورة)</param>
        /// <param name="openInTab">عرض الصورة في تبويب الأشعة وفتح العارض بعد الالتقاط</param>
        /// <returns>الصورة المضافة، أو null عند الإلغاء/الفشل</returns>
        internal PatientFile? CaptureFromSensor(string? tooth, Window owner, bool openInTab)
        {
            var info = new XrayInfoDialog(1, "صورة ذروية", tooth) { Owner = owner };
            info.Title = "التقاط صورة من السنسور";
            if (info.ShowDialog() != true) return null;

            string label = string.IsNullOrWhiteSpace(info.Tooth) ? info.FileType : $"🦷 السن {info.Tooth} - {info.FileType}";
            var capture = new SensorCaptureWindow(label, XrayDisplayName(info.FileType, info.Tooth),
                tooth: OrientationSettings.FirstTooth(info.Tooth)) { Owner = owner };
            if (capture.ShowDialog() != true || capture.ResultPng == null) return null;

            PatientFile? added = null;
            try
            {
                added = filesManager.AddFile(capture.ResultPng, info.FileType, info.Tooth);
            }
            catch (Exception ex)
            {
                MessageBox.Show("تعذر حفظ الصورة في ملف المريض: " + ex.GetBaseException().Message, "خطأ",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                IosbConverter.DeleteTemp(capture.ResultPng);
            }

            if (!openInTab)
            {
                RefreshFilesList();
                RefreshTeethChart();
                return added;
            }

            PatientTabs.SelectedItem = XrayTab;
            RefreshFilesList();
            RefreshTeethChart();

            // عرض الصورة الملتقطة مباشرة
            if (added != null)
            {
                var card = PatientFilesListView.Items.OfType<XrayCard>().FirstOrDefault(c => c.File.Id == added.Id);
                if (card != null)
                {
                    PatientFilesListView.SelectedItem = card;
                    OpenXrayViewer(card);
                }
            }
            return added;
        }

        // زر "إضافة ملف" القديم (إن بقي مستخدماً) يتصرف مثل إضافة صور
        private void AddFileButton_Click(object sender, RoutedEventArgs e) => AddImageButton_Click(sender, e);

        /// <summary>
        /// إضافة صور (من الإفلات أو الاختيار): نافذة النوع والسن ثم النسخ إلى مجلد المريض
        /// </summary>
        private void ImportXrays(IEnumerable<string> paths, string? tooth, bool fromDrop = false, bool forceAsk = false)
        {
            var all = paths.Where(System.IO.File.Exists).ToList();
            var accepted = all.Where(f => PatientFilesManager.AcceptedExtensions
                .Contains(System.IO.Path.GetExtension(f).ToLowerInvariant())).ToList();
            var rejected = all.Except(accepted).ToList();

            if (accepted.Count == 0)
            {
                MessageBox.Show("لم يتم العثور على صور صالحة.\nالأنواع المقبولة: " +
                                string.Join(" ", PatientFilesManager.AcceptedExtensions), "تنبيه",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            var info = new XrayInfoDialog(accepted.Count, null, tooth) { Owner = this };
            if (info.ShowDialog() != true) return;

            var errors = new List<string>();
            var imported = new List<string>(); // الأصول التي نُسخت بنجاح (لعرض حذفها بعد الإفلات)
            Mouse.OverrideCursor = Cursors.Wait;
            try
            {
                foreach (string path in accepted)
                {
                    string? tempPng = null;
                    try
                    {
                        string source = path;
                        // صورة السنسور المضغوطة (.iosb): تحويل إلى PNG أولاً
                        if (System.IO.Path.GetExtension(path).Equals(".iosb", StringComparison.OrdinalIgnoreCase))
                            source = tempPng = IosbConverter.ConvertToTempPng(path, XrayDisplayName(info.FileType, info.Tooth),
                                OrientationSettings.FirstTooth(info.Tooth)); // اتجاه محفوظ لموقع السن (إن وُجد)
                        filesManager.AddFile(source, info.FileType, info.Tooth);
                        imported.Add(path);
                    }
                    catch (Exception ex)
                    {
                        errors.Add($"{System.IO.Path.GetFileName(path)}: {ex.GetBaseException().Message}");
                    }
                    finally
                    {
                        if (tempPng != null) IosbConverter.DeleteTemp(tempPng);
                    }
                }
            }
            finally
            {
                Mouse.OverrideCursor = null;
            }

            PatientTabs.SelectedItem = XrayTab;
            RefreshFilesList();
            RefreshTeethChart(); // عدد صور الأشعة في تلميح السن

            if (errors.Count > 0 || rejected.Count > 0)
            {
                string msg = "";
                if (errors.Count > 0) msg += "تعذر إضافة:\n" + string.Join("\n", errors) + "\n\n";
                if (rejected.Count > 0) msg += "تم تجاهل ملفات ليست صوراً:\n" + string.Join("\n", rejected.Select(System.IO.Path.GetFileName));
                MessageBox.Show(msg.Trim(), "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
            }

            // بعد الإفلات (كل أنواع الصور): عرض حذف الصور الأصلية (إلى سلة المحذوفات) مع تأكيد
            if (fromDrop)
                OfferDeleteOriginals(imported, forceAsk);
        }

        /// <summary>
        /// حذف الملفات الأصلية بعد نسخها إلى مجلد المريض (إلى سلة المحذوفات): بتأكيد المستخدم،
        /// أو حسب القرار المحفوظ ("لا تسألني مجدداً"). forceAsk (Shift) يتجاهل القرار المحفوظ.
        /// ملفات القرص المضغوط (CD/DVD) أو للقراءة فقط لا يمكن حذفها فتُستثنى.
        /// </summary>
        private void OfferDeleteOriginals(List<string> originals, bool forceAsk)
        {
            // لا نحذف أبداً ملفاً من داخل مجلد ملفات المرضى نفسه (مثلاً سحب من معرض الصور)
            string storage = System.IO.Path.GetFullPath(PatientFilesManager.StorageRoot)
                .TrimEnd(System.IO.Path.DirectorySeparatorChar) + System.IO.Path.DirectorySeparatorChar;
            var existing = originals
                .Where(System.IO.File.Exists)
                .Where(p => !System.IO.Path.GetFullPath(p).StartsWith(storage, StringComparison.OrdinalIgnoreCase))
                .ToList();
            var targets = existing.Where(DeleteOriginalsSettings.CanDelete).ToList();
            int skipped = existing.Count - targets.Count;
            if (targets.Count == 0) return; // كلها من CD (أو للقراءة فقط): لا سؤال

            var remembered = forceAsk ? null : DeleteOriginalsSettings.Remembered;
            if (remembered == DeleteOriginalsSettings.Choice.Keep) return;
            if (remembered == null)
            {
                var dlg = new DeleteOriginalsDialog(targets, skipped) { Owner = this };
                if (dlg.ShowDialog() != true) return; // إغلاق النافذة = احتفظ دون حفظ القرار
                if (dlg.DontAskAgain)
                    DeleteOriginalsSettings.Remembered = dlg.DeleteChosen
                        ? DeleteOriginalsSettings.Choice.Delete
                        : DeleteOriginalsSettings.Choice.Keep;
                if (!dlg.DeleteChosen) return;
            }

            var failed = new List<string>();
            foreach (string p in targets)
            {
                try
                {
                    Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(p,
                        Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                        Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                }
                catch (Exception ex)
                {
                    failed.Add($"{System.IO.Path.GetFileName(p)}: {ex.GetBaseException().Message}");
                }
            }

            if (failed.Count > 0)
                MessageBox.Show("تعذر حذف:\n" + string.Join("\n", failed), "تنبيه",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
        }

        private void DeleteFileButton_Click(object sender, RoutedEventArgs e)
        {
            var selected = PatientFilesListView.SelectedItems.OfType<XrayCard>().ToList();
            if (selected.Count == 0) return;

            string question = selected.Count == 1
                ? $"هل تريد حذف الصورة «{selected[0].Name}» نهائياً؟"
                : $"هل تريد حذف {selected.Count} صور نهائياً؟";
            if (MessageBox.Show(question, "تأكيد الحذف", MessageBoxButton.YesNo, MessageBoxImage.Warning,
                    MessageBoxResult.No, MessageBoxOptions.RtlReading) != MessageBoxResult.Yes)
                return;

            foreach (var card in selected)
            {
                try
                {
                    filesManager.DeleteFile(card.File.Id);
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"تعذر حذف {card.Name}: {ex.GetBaseException().Message}", "خطأ",
                        MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
            RefreshFilesList();
            RefreshTeethChart();
        }

        /// <summary>تعديل بيانات الصورة: الاسم والنوع والسن</summary>
        private void RenameFileButton_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedXray is not XrayCard card) return;

            var dialog = new XrayInfoDialog(0, card.File.FileType, card.File.Tooth, card.File.FileName) { Owner = this };
            if (dialog.ShowDialog() != true) return;
            try
            {
                filesManager.UpdateFile(card.File.Id, dialog.FileName, dialog.FileType, dialog.Tooth);
            }
            catch (Exception ex)
            {
                MessageBox.Show("تعذر تعديل الصورة: " + ex.GetBaseException().Message, "خطأ",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
            RefreshFilesList();
            RefreshTeethChart();
        }

        private void BrowseFilesButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                System.Diagnostics.Process.Start("explorer.exe", $"\"{filesManager.GetPatientFolderPath()}\"");
            }
            catch (Exception ex)
            {
                MessageBox.Show("تعذر فتح المجلد: " + ex.Message);
            }
        }

        /// <summary>مخطط الأسنان المصورة (بشكل خريطة الأسنان)؛ يبدأ بسن الصورة المحددة إن وُجد</summary>
        private void XrayChartButton_Click(object sender, RoutedEventArgs e)
        {
            if (_allXrays.Count == 0) RefreshFilesList();
            int? tooth = OrientationSettings.FirstTooth(SelectedXray?.File.Tooth);
            new XrayChartWindow(filesManager, PatientNameText.Text, tooth,
                captureForTooth: (t, owner) => CaptureFromSensor(t.ToString(), owner, openInTab: false),
                onChanged: () => { RefreshFilesList(); RefreshTeethChart(); })
            { Owner = this }.Show();
        }

        private void ViewXrayButton_Click(object sender, RoutedEventArgs e) => OpenXrayViewer(SelectedXray);

        private void PatientFilesListView_MouseDoubleClick(object sender, MouseButtonEventArgs e) => OpenXrayViewer(SelectedXray);

        /// <summary>
        /// نقرة واحدة على الصورة المصغرة تفتح العارض (Ctrl/Shift للتحديد المتعدد فقط)
        /// </summary>
        private void XrayThumb_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if ((Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift)) != 0) return;
            if (sender is FrameworkElement { DataContext: XrayCard card })
            {
                e.Handled = true; // حتى لا يفتح مرة ثانية مع النقر المزدوج
                PatientFilesListView.SelectedItem = card;
                OpenXrayViewer(card);
            }
        }

        private void PatientFilesListView_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter) { OpenXrayViewer(SelectedXray); e.Handled = true; }
            else if (e.Key == Key.Delete) { DeleteFileButton_Click(sender, e); e.Handled = true; }
        }

        /// <summary>العارض الداخلي للصور، والبرنامج الافتراضي لغير الصور (DICOM/PDF)</summary>
        private void OpenXrayViewer(XrayCard? card)
        {
            if (card == null) return;
            if (!System.IO.File.Exists(card.Path))
            {
                MessageBox.Show("لم يتم العثور على الملف:\n" + card.Path, "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            if (!PatientFilesManager.IsImage(card.Path))
            {
                OpenXrayExternal(card);
                return;
            }

            // العارض يعرض الصور الظاهرة حالياً (حسب التصفية) بنفس الترتيب
            var files = PatientFilesListView.Items.OfType<XrayCard>().Select(c => c.File).ToList();
            new XrayViewerWindow(files, card.File.Id, PatientNameText.Text) { Owner = this }.Show();
        }

        private void OpenXrayExternal_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedXray is XrayCard card) OpenXrayExternal(card);
        }

        private static void OpenXrayExternal(XrayCard card)
        {
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo { FileName = card.Path, UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show("تعذر فتح الملف: " + ex.Message);
            }
        }

        private void ShowXrayInFolder_Click(object sender, RoutedEventArgs e)
        {
            if (SelectedXray is not XrayCard card || !System.IO.File.Exists(card.Path)) return;
            System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{card.Path}\"");
        }

        #region السحب والإفلات على كامل صفحة المريض

        private void SetupXrayDragDrop()
        {
            AllowDrop = true;
            // Preview: حتى لا تبتلع مربعات النص (TextBox) إفلات الملفات
            PreviewDragEnter += XrayPreviewDragOver;
            PreviewDragOver += XrayPreviewDragOver;
            PreviewDragLeave += (_, e) =>
            {
                // DragLeave يصل أيضاً عند الانتقال بين العناصر: نخفي الطبقة فقط عند الخروج من النافذة
                var pos = e.GetPosition(this);
                if (pos.X <= 0 || pos.Y <= 0 || pos.X >= ActualWidth || pos.Y >= ActualHeight)
                    DropOverlay.Visibility = Visibility.Collapsed;
            };
            PreviewDrop += XrayPreviewDrop;
        }

        private static bool HasDroppedFiles(DragEventArgs e) => e.Data.GetDataPresent(DataFormats.FileDrop);

        private void XrayPreviewDragOver(object sender, DragEventArgs e)
        {
            if (!HasDroppedFiles(e)) return;
            e.Effects = DragDropEffects.Copy;
            e.Handled = true;

            int? tooth = ToothUnderPointer(e);
            DropOverlayText.Text = tooth is int t
                ? $"أفلت لإضافة الصور وربطها بالسن {t}"
                : "أفلت الصور هنا لإضافتها إلى صور الأشعة";
            // فوق خريطة الأسنان تبقى الأسنان ظاهرة (طبقة شفافة) ليرى المستخدم السن المستهدف
            DropOverlay.Opacity = tooth != null ? 0.55 : 1.0;
            DropOverlay.Visibility = Visibility.Visible;
        }

        private void XrayPreviewDrop(object sender, DragEventArgs e)
        {
            DropOverlay.Visibility = Visibility.Collapsed;
            if (!HasDroppedFiles(e) || e.Data.GetData(DataFormats.FileDrop) is not string[] paths) return;
            e.Handled = true;

            // مجلد كامل: نأخذ الصور التي بداخله
            var files = paths.SelectMany(p => System.IO.Directory.Exists(p)
                    ? System.IO.Directory.GetFiles(p)
                    : new[] { p })
                .ToList();

            int? tooth = ToothUnderPointer(e);
            // Shift أثناء الإفلات: إظهار سؤال حذف الأصل حتى لو اختار "لا تسألني مجدداً"
            bool forceAsk = (e.KeyStates & DragDropKeyStates.ShiftKey) != 0;
            // ننتظر انتهاء عملية السحب في مستكشف Windows قبل فتح النافذة
            Dispatcher.BeginInvoke(new Action(() => ImportXrays(files, tooth?.ToString(), fromDrop: true, forceAsk: forceAsk)),
                System.Windows.Threading.DispatcherPriority.Background);
        }

        /// <summary>السن الذي تحت المؤشر في خريطة الأسنان (خلية السن تحمل رقمها في Tag)</summary>
        private int? ToothUnderPointer(DragEventArgs e)
        {
            // طبقة الإفلات IsHitTestVisible=False فلا تحجب الأسنان
            var hit = VisualTreeHelper.HitTest(this, e.GetPosition(this));
            DependencyObject? d = hit?.VisualHit;
            while (d != null)
            {
                if (d is FrameworkElement { Tag: int n } fe && n is >= 11 and <= 48 &&
                    (UpperTeethGrid.Children.Contains(fe) || LowerTeethGrid.Children.Contains(fe)))
                    return n;
                d = VisualTreeHelper.GetParent(d);
            }
            return null;
        }

        #endregion

        #endregion
    }
}