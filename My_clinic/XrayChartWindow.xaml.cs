using My_clinic.Models;
using My_clinic.Utils;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace My_clinic
{
    /// <summary>
    /// مخطط الأسنان المصورة: نفس ترتيب خريطة الأسنان، السن الذي له صور أشعة ملوّن مع عدد صوره.
    /// النقر على سن يعرض صوره في الأسفل، والنقر المزدوج يفتحها في العارض،
    /// والزر الأيمن على أي سن يلتقط له صورة جديدة من السنسور. حذف الصور من الشريط السفلي.
    /// </summary>
    public partial class XrayChartWindow : Window
    {
        public sealed class ThumbItem
        {
            public PatientFile File { get; init; } = null!;
            public BitmapSource? Thumb { get; init; }
            public string Caption { get; init; } = "";
            public string DateText { get; init; } = "";
        }

        // نفس ترتيب خريطة الأسنان في صفحة المريض (النافذة من اليمين لليسار)
        private static readonly int[] UpperTeeth = { 28, 27, 26, 25, 24, 23, 22, 21, 11, 12, 13, 14, 15, 16, 17, 18 };
        private static readonly int[] LowerTeeth = { 38, 37, 36, 35, 34, 33, 32, 31, 41, 42, 43, 44, 45, 46, 47, 48 };

        private readonly PatientFilesManager _manager;
        private readonly string _patientName;
        private readonly Func<int, Window, PatientFile?>? _captureForTooth;
        private readonly Action? _onChanged;

        private readonly Dictionary<int, List<PatientFile>> _byTooth = new();
        private readonly List<PatientFile> _noTooth = new();
        private readonly Dictionary<int, Border> _cells = new();
        private readonly Dictionary<string, BitmapSource?> _thumbCache = new();
        private List<PatientFile> _shown = new();
        private int? _selectedTooth;
        private bool _showingNoTooth;

        /// <param name="captureForTooth">التقاط صورة جديدة لسن (من صفحة المريض)؛ يعيد الصورة المضافة أو null</param>
        /// <param name="onChanged">بعد حذف/إضافة صورة: تحديث معرض الأشعة وخريطة الأسنان في صفحة المريض</param>
        public XrayChartWindow(PatientFilesManager manager, string patientName, int? selectTooth = null,
                               Func<int, Window, PatientFile?>? captureForTooth = null, Action? onChanged = null)
        {
            InitializeComponent();
            WindowSizing.FitToScreen(this); // لا تتجاوز الشاشة (يبقى زر الإغلاق ظاهراً)
            _manager = manager;
            _patientName = patientName;
            _captureForTooth = captureForTooth;
            _onChanged = onChanged;
            Title = $"مخطط الأسنان المصورة - {patientName}";
            TitleText.Text = $"🦷 مخطط الأسنان المصورة - {patientName}";

            Reload();
            if (selectTooth is int st && _byTooth.ContainsKey(st)) SelectTooth(st);
            else if (_byTooth.Count > 0) SelectTooth(_byTooth.OrderByDescending(kv => kv.Value.Max(f => f.UploadDate)).First().Key);
            else ShowNoTooth();
        }

        #region البيانات والمخطط

        /// <summary>إعادة قراءة الصور من قاعدة البيانات وإعادة بناء المخطط</summary>
        private void Reload()
        {
            List<PatientFile> files;
            try
            {
                files = _manager.GetAllFiles();
            }
            catch (Exception ex)
            {
                files = new List<PatientFile>();
                MessageBox.Show("تعذر تحميل صور الأشعة: " + ex.GetBaseException().Message, "خطأ",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }

            _byTooth.Clear();
            _noTooth.Clear();
            foreach (var f in files.OrderByDescending(f => f.UploadDate))
            {
                var teeth = ParseTeeth(f.Tooth);
                if (teeth.Count == 0) _noTooth.Add(f);
                foreach (int t in teeth)
                {
                    if (!_byTooth.TryGetValue(t, out var list)) _byTooth[t] = list = new List<PatientFile>();
                    list.Add(f);
                }
            }

            _cells.Clear();
            UpperRow.Children.Clear();
            LowerRow.Children.Clear();
            foreach (int t in UpperTeeth) UpperRow.Children.Add(CreateCell(t, numberOnTop: false));
            foreach (int t in LowerTeeth) LowerRow.Children.Add(CreateCell(t, numberOnTop: true));

            SummaryText.Text = $"{files.Count} صورة: {_byTooth.Count} سن مصوَّر، و{_noTooth.Count} صورة بدون سن (بانوراما أو غيرها)";
            NoToothButton.Content = $"🖼 صور بدون سن ({_noTooth.Count})";
            NoToothButton.IsEnabled = _noTooth.Count > 0;
        }

        private static List<int> ParseTeeth(string? tooth) =>
            (tooth ?? "")
                .Split(new[] { ',', '،', ' ' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(t => int.TryParse(t, out int n) ? n : 0)
                .Where(n => n / 10 is >= 1 and <= 4 && n % 10 is >= 1 and <= 8)
                .Distinct()
                .ToList();

        /// <summary>إعادة البناء مع الإبقاء على السن المعروض</summary>
        private void ReloadKeepingSelection()
        {
            int? tooth = _selectedTooth;
            bool noTooth = _showingNoTooth;
            Reload();
            if (!noTooth && tooth is int t) SelectTooth(t);
            else ShowNoTooth();
        }

        private static string ToothImagePath(int tooth)
        {
            int d = tooth % 10;
            string group = d <= 2 ? "1" : d <= 5 ? "3" : "6";
            string jaw = tooth / 10 <= 2 ? "1" : "4";
            return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "treatments", "normal", $"{jaw}{group}.png");
        }

        private FrameworkElement CreateCell(int tooth, bool numberOnTop)
        {
            var list = _byTooth.TryGetValue(tooth, out var l) ? l : null;
            int count = list?.Count ?? 0;
            bool has = count > 0;

            var img = new Image
            {
                Height = 96,
                Margin = new Thickness(2),
                Stretch = Stretch.Uniform,
                Source = XrayViewerWindow.LoadBitmap(ToothImagePath(tooth), 120),
                Opacity = has ? 1.0 : 0.30
            };

            var number = new Border
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(8, 1, 8, 1),
                Margin = new Thickness(0, 2, 0, 2),
                Background = has ? new SolidColorBrush(Color.FromRgb(0x6A, 0x1B, 0x9A)) : Brushes.Transparent,
                Child = new TextBlock
                {
                    Text = has ? $"{tooth}  ({count})" : tooth.ToString(),
                    FontWeight = FontWeights.Bold,
                    FontSize = 13,
                    Foreground = has ? Brushes.White : new SolidColorBrush(Color.FromRgb(0x90, 0xA4, 0xAE))
                }
            };

            var stack = new StackPanel();
            if (numberOnTop) { stack.Children.Add(number); stack.Children.Add(img); }
            else { stack.Children.Add(img); stack.Children.Add(number); }

            var cell = new Border
            {
                Child = stack,
                Margin = new Thickness(2),
                Padding = new Thickness(2),
                CornerRadius = new CornerRadius(8),
                BorderThickness = new Thickness(2),
                BorderBrush = Brushes.Transparent,
                // خلفية شفافة (وليست null) حتى تستقبل الخلية النقر على كامل مساحتها
                Background = has ? new SolidColorBrush(Color.FromRgb(0xF3, 0xE5, 0xF5)) : Brushes.Transparent,
                Cursor = Cursors.Hand,
                ToolTip = (has ? BuildTooltip(tooth, list!) : $"السن {tooth} - لا توجد صور") +
                          (_captureForTooth != null ? "\nالزر الأيمن: التقاط صورة جديدة لهذا السن" : "")
            };

            if (has)
            {
                cell.MouseLeftButtonDown += (_, e) =>
                {
                    if (e.ClickCount == 2) OpenViewer(list![0], list);
                };
                cell.MouseLeftButtonUp += (_, e) =>
                {
                    if (e.ClickCount < 2) SelectTooth(tooth);
                };
            }

            // الزر الأيمن: التقاط صورة جديدة لهذا السن
            var menu = new ContextMenu { FlowDirection = FlowDirection.RightToLeft };
            var capture = new MenuItem
            {
                Header = $"📸 التقاط صورة جديدة للسن {tooth}",
                FontWeight = FontWeights.Bold,
                IsEnabled = _captureForTooth != null
            };
            capture.Click += (_, __) => CaptureForTooth(tooth);
            menu.Items.Add(capture);
            if (has)
            {
                var view = new MenuItem { Header = $"🔍 عرض صور السن {tooth} ({count})" };
                view.Click += (_, __) => OpenViewer(list![0], list);
                menu.Items.Add(view);
            }
            cell.ContextMenu = menu;

            _cells[tooth] = cell;
            return cell;
        }

        private static string BuildTooltip(int tooth, List<PatientFile> files) =>
            $"السن {tooth} - {files.Count} صورة\n" + string.Join("\n", files.Take(8).Select(f =>
                $"• {f.FileType ?? "صورة"}   {f.UploadDate:yyyy/MM/dd HH:mm}")) +
            (files.Count > 8 ? $"\n… و{files.Count - 8} أخرى" : "");

        private void HighlightCell(int? tooth)
        {
            foreach (var (t, cell) in _cells)
                cell.BorderBrush = t == tooth ? new SolidColorBrush(Color.FromRgb(0x2E, 0x7D, 0x32)) : Brushes.Transparent;
        }

        private void SelectTooth(int tooth)
        {
            _selectedTooth = tooth;
            _showingNoTooth = false;
            HighlightCell(tooth);
            var files = _byTooth.TryGetValue(tooth, out var list) ? list : new List<PatientFile>();
            ShowFiles(files, $"🦷 صور السن {tooth} ({files.Count})");
        }

        private void ShowNoTooth()
        {
            _selectedTooth = null;
            _showingNoTooth = true;
            HighlightCell(null);
            ShowFiles(_noTooth, _noTooth.Count > 0 || _byTooth.Count > 0
                ? $"🖼 صور بدون سن ({_noTooth.Count})"
                : "لا توجد صور أشعة لهذا المريض بعد — انقر بالزر الأيمن على سن لالتقاط صورة له");
        }

        private void NoToothButton_Click(object sender, RoutedEventArgs e) => ShowNoTooth();

        private void ShowFiles(List<PatientFile> files, string title)
        {
            _shown = files;
            SelectedTitle.Text = title;
            ThumbsList.ItemsSource = files.Select(f =>
            {
                string path = PatientFilesManager.ResolvePath(f);
                if (!_thumbCache.TryGetValue(path, out var thumb))
                    _thumbCache[path] = thumb = PatientFilesManager.IsImage(path) && File.Exists(path)
                        ? XrayViewerWindow.LoadBitmap(path, 260) : null;
                return new ThumbItem
                {
                    File = f,
                    Thumb = thumb,
                    Caption = f.FileType ?? "صورة",
                    DateText = $"📅 {f.UploadDate:yyyy/MM/dd HH:mm}"
                };
            }).ToList();
            EmptyText.Text = files.Count == 0 ? "لا توجد صور" : "";
            DeleteButton.IsEnabled = false;
        }

        #endregion

        #region العرض

        private void Thumb_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            // Ctrl/Shift للتحديد المتعدد (للحذف) بدون فتح العارض
            if ((Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift)) != 0) return;
            if (sender is FrameworkElement { DataContext: ThumbItem item }) OpenViewer(item.File, _shown);
        }

        private void ThumbsList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (ThumbsList.SelectedItem is ThumbItem item) OpenViewer(item.File, _shown);
        }

        private void ViewSelected_Click(object sender, RoutedEventArgs e)
        {
            if (ThumbsList.SelectedItem is ThumbItem item) OpenViewer(item.File, _shown);
        }

        private void OpenViewer(PatientFile start, List<PatientFile> files)
        {
            string path = PatientFilesManager.ResolvePath(start);
            if (!PatientFilesManager.IsImage(path))
            {
                try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo { FileName = path, UseShellExecute = true }); }
                catch (Exception ex) { MessageBox.Show("تعذر فتح الملف: " + ex.Message); }
                return;
            }
            new XrayViewerWindow(files, start.Id, _patientName) { Owner = this }.Show();
        }

        #endregion

        #region الحذف والالتقاط

        private void ThumbsList_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
            DeleteButton.IsEnabled = ThumbsList.SelectedItems.Count > 0;

        private void ThumbsList_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Delete) { Delete_Click(sender, e); e.Handled = true; }
            else if (e.Key == Key.Enter) { ViewSelected_Click(sender, e); e.Handled = true; }
        }

        private void Delete_Click(object sender, RoutedEventArgs e)
        {
            var selected = ThumbsList.SelectedItems.OfType<ThumbItem>().ToList();
            if (selected.Count == 0)
            {
                MessageBox.Show("حدد صورة من الصور في الأسفل أولاً.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            // صورة مربوطة بعدة أسنان تُحذف نهائياً من كل الأسنان
            bool multiTooth = selected.Any(s => ParseTeeth(s.File.Tooth).Count > 1);
            string question = (selected.Count == 1
                    ? $"هل تريد حذف هذه الصورة ({selected[0].Caption} - {selected[0].File.UploadDate:yyyy/MM/dd HH:mm}) نهائياً؟"
                    : $"هل تريد حذف {selected.Count} صور نهائياً؟")
                + (multiTooth ? "\n\nملاحظة: بعض الصور مربوطة بأكثر من سن وستُحذف من كل الأسنان." : "");
            if (MessageBox.Show(question, "تأكيد الحذف", MessageBoxButton.YesNo, MessageBoxImage.Warning,
                    MessageBoxResult.No, MessageBoxOptions.RtlReading) != MessageBoxResult.Yes)
                return;

            foreach (var item in selected)
            {
                try
                {
                    _manager.DeleteFile(item.File.Id);
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"تعذر حذف الصورة: {ex.GetBaseException().Message}", "خطأ",
                        MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }

            ReloadKeepingSelection();
            _onChanged?.Invoke();
        }

        private void CaptureForTooth(int tooth)
        {
            if (_captureForTooth == null) return;
            PatientFile? added = _captureForTooth(tooth, this);
            if (added == null) return;

            // إظهار السن الملتقط وصورته الجديدة (رقم السن قد يُعدَّل في نافذة البيانات)
            Reload();
            int shownTooth = ParseTeeth(added.Tooth).FirstOrDefault();
            if (shownTooth != 0) SelectTooth(shownTooth);
            else ShowNoTooth();
            ThumbsList.SelectedItem = ThumbsList.Items.OfType<ThumbItem>().FirstOrDefault(i => i.File.Id == added.Id);
        }

        #endregion
    }
}
