using Microsoft.Extensions.DependencyInjection;
using My_clinic.Models;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Markup;
using System.Windows.Media;

namespace My_clinic
{
    /// <summary>
    /// كشف حساب مريض قابل للطباعة: المعالجات حسب السن + الدفعات والتواريخ + ملخص لكل دورة
    /// تصميم مضغوط بعرض صفحة A4 (المعاينة = الطباعة)
    /// </summary>
    public partial class AccountStatementWindow : Window
    {
        private readonly int _patientId;
        private Info? _patient;
        private List<Treatment> _treatments = new();
        private List<CurrentTreat> _sessions = new();
        private bool _loaded;

        // A4 بدقة 96: 794 × 1123 بكسل
        private const double A4Width = 794;
        private const double A4Height = 1123;
        private const double PageMargin = 36;

        private static readonly Brush Accent = Frozen(0x1E, 0x40, 0xAF);
        private static readonly Brush HeaderRowBg = Frozen(0xE8, 0xEE, 0xF9);
        private static readonly Brush AltRowBg = Frozen(0xF8, 0xFA, 0xFC);
        private static readonly Brush TotalRowBg = Frozen(0xF1, 0xF5, 0xF9);
        private static readonly Brush GridLine = Frozen(0xCB, 0xD5, 0xE1);
        private static readonly Brush Muted = Frozen(0x64, 0x74, 0x8B);
        private static readonly Brush Done = Frozen(0x15, 0x80, 0x3D);
        private static readonly Brush Owing = Frozen(0xB9, 0x1C, 0x1C);

        private static Brush Frozen(byte r, byte g, byte b)
        {
            var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
            brush.Freeze();
            return brush;
        }

        public AccountStatementWindow(int patientId)
        {
            InitializeComponent();
            _patientId = patientId;
            LoadData();

            var cycles = _treatments.Select(t => t.Cycle)
                .Concat(_sessions.Select(s => s.Cycle))
                .Distinct().OrderBy(c => c).ToList();
            CycleFilterCombo.Items.Add(new ComboBoxItem { Content = "كل الدورات", Tag = 0 });
            foreach (var c in cycles)
                CycleFilterCombo.Items.Add(new ComboBoxItem { Content = $"الدورة {c}", Tag = c });
            CycleFilterCombo.SelectedIndex = 0;

            _loaded = true;
            Rebuild();
        }

        private void LoadData()
        {
            using var context = App.ServiceProvider.GetService<ClinicContext>()!;
            _patient = context.Infos.FirstOrDefault(i => i.Id == _patientId);
            _treatments = context.Treatments.Where(t => t.Pid == _patientId).ToList();
            _sessions = context.CurrentTreats.Where(c => c.Pid == _patientId).ToList();
        }

        private void Options_Changed(object sender, RoutedEventArgs e)
        {
            if (_loaded) Rebuild();
        }

        private void Rebuild()
        {
            var doc = BuildDocument();
            // المعاينة بعرض صفحة A4 حتى تطابق الطباعة
            doc.PageWidth = A4Width;
            Viewer.Document = doc;
        }

        #region بناء المستند

        private FlowDocument BuildDocument()
        {
            var doc = BuildDocumentCore();
            Localization.Loc.Apply(doc); // ترجمة الكشف في الوضع الإنجليزي
            return doc;
        }

        private FlowDocument BuildDocumentCore()
        {
            int selectedCycle = (CycleFilterCombo.SelectedItem as ComboBoxItem)?.Tag is int c ? c : 0;
            bool finishedOnly = FinishedOnlyCheck.IsChecked == true;
            bool showPayments = ShowPaymentsCheck.IsChecked == true;

            var doc = new FlowDocument
            {
                FlowDirection = FlowDirection.RightToLeft,
                FontFamily = new FontFamily("Segoe UI, Tahoma, Arial"),
                FontSize = 12,
                LineHeight = 16,
                PagePadding = new Thickness(PageMargin),
                ColumnWidth = double.PositiveInfinity,
                Background = Brushes.White,
                Foreground = Brushes.Black
            };

            AddHeader(doc, selectedCycle, finishedOnly);

            var cycles = _treatments.Select(t => t.Cycle)
                .Concat(_sessions.Select(s => s.Cycle))
                .Distinct()
                .Where(cy => selectedCycle == 0 || cy == selectedCycle)
                .OrderBy(cy => cy)
                .ToList();

            if (cycles.Count == 0)
            {
                doc.Blocks.Add(Text("لا توجد معالجات أو دفعات لهذا المريض.", foreground: Muted, margin: new Thickness(0, 12, 0, 0)));
                return doc;
            }

            decimal grandCost = 0, grandPaid = 0;
            foreach (int cycle in cycles)
            {
                var (cost, paid) = AddCycleSection(doc, cycle, finishedOnly, showPayments);
                grandCost += cost;
                grandPaid += paid;
            }

            if (cycles.Count > 1)
                doc.Blocks.Add(SummaryBar("الإجمالي العام", grandCost, grandPaid, strong: true));

            return doc;
        }

        /// <summary>
        /// ترويسة مضغوطة: العنوان + سطر واحد للمريض والهاتف والتاريخ
        /// </summary>
        private void AddHeader(FlowDocument doc, int selectedCycle, bool finishedOnly)
        {
            doc.Blocks.Add(new Paragraph(new Run("كشف حساب مريض"))
            {
                FontSize = 18,
                FontWeight = FontWeights.Bold,
                Foreground = Accent,
                Margin = new Thickness(0, 0, 0, 4)
            });

            string fullName = _patient == null ? "" :
                string.Join(" ", new[] { _patient.Fname, _patient.Midname, _patient.Lastname }
                    .Where(s => !string.IsNullOrWhiteSpace(s)));

            var line = new Paragraph
            {
                Margin = new Thickness(0, 0, 0, 10),
                Padding = new Thickness(0, 0, 0, 6),
                BorderBrush = Accent,
                BorderThickness = new Thickness(0, 0, 0, 1.5)
            };
            AddLabelValue(line, "المريض", fullName);
            if (!string.IsNullOrWhiteSpace(_patient?.Mobile))
                AddLabelValue(line, "الهاتف", _patient!.Mobile!);
            AddLabelValue(line, "التاريخ", DateTime.Now.ToString("yyyy/MM/dd"));
            AddLabelValue(line, "الدورة", selectedCycle == 0 ? "كل الدورات" : selectedCycle.ToString());
            if (finishedOnly)
                line.Inlines.Add(new Run("(المنجزة فقط)") { Foreground = Done });
            doc.Blocks.Add(line);
        }

        private static void AddLabelValue(Paragraph p, string label, string value)
        {
            p.Inlines.Add(new Run(label + ": ") { Foreground = Muted });
            p.Inlines.Add(new Run(value) { FontWeight = FontWeights.SemiBold });
            p.Inlines.Add(new Run("     "));
        }

        /// <summary>
        /// قسم دورة: المعالجات حسب السن + الدفعات + شريط الملخص. يرجع (التكلفة، المدفوع) للدورة كاملة.
        /// </summary>
        private (decimal Cost, decimal Paid) AddCycleSection(FlowDocument doc, int cycle, bool finishedOnly, bool showPayments)
        {
            var cycleTreatments = _treatments.Where(t => t.Cycle == cycle).ToList();
            var cycleSessions = _sessions.Where(s => s.Cycle == cycle).ToList();
            var finishedTeeth = GetFinishedTeeth(cycleTreatments, cycleSessions);

            doc.Blocks.Add(new Paragraph(new Run($"الدورة العلاجية {cycle}"))
            {
                FontSize = 14,
                FontWeight = FontWeights.Bold,
                Foreground = Accent,
                Margin = new Thickness(0, 8, 0, 4)
            });

            // ---------- المعالجات حسب السن ----------
            var shownTreatments = cycleTreatments
                .Where(t => !finishedOnly || (ToothNumber(t.Tooth) is int tn && finishedTeeth.Contains(tn)))
                .ToList();

            if (shownTreatments.Count == 0)
            {
                doc.Blocks.Add(Text(finishedOnly ? "لا توجد معالجات منجزة في هذه الدورة." : "لا توجد معالجات في هذه الدورة.",
                    foreground: Muted, margin: new Thickness(0, 0, 0, 6)));
            }
            else
            {
                // السن | المعالجة (الباقي) | التاريخ | الحالة | التكلفة
                var table = CreateTable(
                    new[] { Star(0.6), Star(4), Star(1.2), Star(1.1), Star(1.2) }, textColumn: 1,
                    "السن", "المعالجة", "التاريخ", "الحالة", "التكلفة");
                var body = new TableRowGroup();

                var byTooth = shownTreatments
                    .GroupBy(t => ToothNumber(t.Tooth))
                    .OrderBy(g => g.Key ?? int.MaxValue);

                bool alt = false;
                foreach (var group in byTooth)
                {
                    bool finished = group.Key is int k && finishedTeeth.Contains(k);
                    var items = group.OrderBy(t => ParseDate(t.TreatDate)).ThenBy(t => t.Id).ToList();
                    var rowBg = alt ? AltRowBg : Brushes.White;
                    alt = !alt;

                    for (int i = 0; i < items.Count; i++)
                    {
                        var t = items[i];
                        var row = new TableRow { Background = rowBg };
                        row.Cells.Add(Cell(i == 0 ? (group.Key?.ToString() ?? "-") : "", bold: true, center: true));
                        row.Cells.Add(Cell(CleanName(t.Treatment1, "-")));
                        row.Cells.Add(Cell(FormatDate(t.TreatDate), center: true));
                        row.Cells.Add(Cell(i == 0 ? (finished ? "منجزة ✓" : "قيد العلاج") : "",
                            center: true, foreground: finished ? Done : Muted));
                        row.Cells.Add(Cell($"{t.Price ?? 0:N0}", center: true));
                        body.Rows.Add(row);
                    }

                    // مجموع السن فقط عند وجود أكثر من معالجة
                    if (items.Count > 1)
                    {
                        var sub = new TableRow { Background = rowBg };
                        sub.Cells.Add(Cell(""));
                        sub.Cells.Add(SpanCell($"مجموع السن {group.Key}", 3, foreground: Muted));
                        sub.Cells.Add(Cell($"{items.Sum(x => x.Price ?? 0):N0}", bold: true, center: true));
                        body.Rows.Add(sub);
                    }
                }

                var total = new TableRow { Background = TotalRowBg };
                total.Cells.Add(SpanCell(finishedOnly ? "مجموع المعالجات المنجزة" : "مجموع المعالجات", 4, bold: true));
                total.Cells.Add(Cell($"{shownTreatments.Sum(t => t.Price ?? 0):N0}", bold: true, center: true));
                body.Rows.Add(total);

                table.RowGroups.Add(body);
                doc.Blocks.Add(table);
            }

            // ---------- الدفعات والجلسات ----------
            if (showPayments)
            {
                var sessions = cycleSessions
                    .Where(s => !finishedOnly || s.ToothNumber == null || finishedTeeth.Contains(s.ToothNumber.Value))
                    .OrderBy(s => ParseDate(s.TreatDate)).ThenBy(s => s.Id)
                    .ToList();

                if (sessions.Count > 0)
                {
                    // التاريخ | السن | الجلسة (الباقي) | المدفوع
                    var table = CreateTable(
                        new[] { Star(1.2), Star(0.6), Star(4.6), Star(1.2) }, textColumn: 2,
                        "التاريخ", "السن", "الجلسة / الدفعة", "المدفوع");
                    var body = new TableRowGroup();

                    bool alt = false;
                    foreach (var s in sessions)
                    {
                        var row = new TableRow { Background = alt ? AltRowBg : Brushes.White };
                        alt = !alt;
                        bool endStage = PatientDetailsWindow.IsEndStage(s.CurrentTreat1);
                        row.Cells.Add(Cell(FormatDate(s.TreatDate), center: true));
                        row.Cells.Add(Cell(s.ToothNumber == null ? "-" : Helpers.JawSession.Label(s.ToothNumber), center: true));
                        row.Cells.Add(Cell(CleanName(s.CurrentTreat1, "دفعة") + (endStage ? "  (إنهاء ✓)" : ""),
                            foreground: endStage ? Done : null));
                        row.Cells.Add(Cell($"{s.PaidAmount ?? 0:N0}", center: true));
                        body.Rows.Add(row);
                    }

                    var total = new TableRow { Background = TotalRowBg };
                    total.Cells.Add(SpanCell("مجموع الدفعات", 3, bold: true));
                    total.Cells.Add(Cell($"{sessions.Sum(s => (decimal)(s.PaidAmount ?? 0)):N0}", bold: true, center: true));
                    body.Rows.Add(total);

                    table.RowGroups.Add(body);
                    doc.Blocks.Add(table);
                }
            }

            // ---------- ملخص الدورة (دائماً للدورة كاملة) ----------
            decimal cost = cycleTreatments.Sum(t => t.Price ?? 0);
            decimal paid = cycleSessions.Sum(s => (decimal)(s.PaidAmount ?? 0));
            doc.Blocks.Add(SummaryBar($"ملخص الدورة {cycle}", cost, paid, strong: false));

            return (cost, paid);
        }

        /// <summary>
        /// شريط ملخص في سطر واحد: العنوان | المجموع | المدفوع | المتبقي
        /// </summary>
        private static Paragraph SummaryBar(string title, decimal cost, decimal paid, bool strong)
        {
            decimal remaining = cost - paid;
            var p = new Paragraph
            {
                Margin = new Thickness(0, 4, 0, strong ? 0 : 10),
                Padding = new Thickness(8, 5, 8, 5),
                Background = strong ? Accent : TotalRowBg,
                Foreground = strong ? Brushes.White : Brushes.Black,
                BorderBrush = strong ? Accent : GridLine,
                BorderThickness = new Thickness(1),
                FontSize = strong ? 13 : 12
            };

            p.Inlines.Add(new Run(title + ":    ") { FontWeight = FontWeights.Bold });
            p.Inlines.Add(new Run("المجموع "));
            p.Inlines.Add(new Run($"{cost:N0}") { FontWeight = FontWeights.Bold });
            p.Inlines.Add(new Run("    |    المدفوع "));
            p.Inlines.Add(new Run($"{paid:N0}") { FontWeight = FontWeights.Bold, Foreground = strong ? Brushes.White : Done });
            p.Inlines.Add(new Run(remaining >= 0 ? "    |    المتبقي " : "    |    رصيد للمريض "));
            p.Inlines.Add(new Run($"{Math.Abs(remaining):N0}")
            {
                FontWeight = FontWeights.Bold,
                Foreground = strong ? Brushes.White : (remaining > 0 ? Owing : Done)
            });
            if (remaining <= 0)
                p.Inlines.Add(new Run("   ✓ مسدد") { FontWeight = FontWeights.Bold, Foreground = strong ? Brushes.White : Done });
            return p;
        }

        private static Table CreateTable(GridLength[] widths, int textColumn, params string[] headers)
        {
            var table = new Table
            {
                CellSpacing = 0,
                BorderBrush = GridLine,
                BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 0, 0, 6)
            };
            foreach (var w in widths)
                table.Columns.Add(new TableColumn { Width = w });

            var head = new TableRowGroup();
            var row = new TableRow { Background = HeaderRowBg };
            // كل العناوين في المنتصف ما عدا عمود النص (العمود الذي يأخذ العرض الباقي)
            for (int i = 0; i < headers.Length; i++)
                row.Cells.Add(Cell(headers[i], bold: true, center: i != textColumn, foreground: Accent));
            head.Rows.Add(row);
            table.RowGroups.Add(head);
            return table;
        }

        private static TableCell Cell(string text, bool bold = false, bool center = false, Brush? foreground = null)
        {
            var p = new Paragraph(new Run(text))
            {
                Margin = new Thickness(0),
                FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal
            };
            // المحاذاة الافتراضية = بداية السطر (اليمين في RTL)؛ نستخدم Center فقط لتجنب انعكاس Left/Right
            if (center) p.TextAlignment = TextAlignment.Center;
            if (foreground != null) p.Foreground = foreground;
            return new TableCell(p)
            {
                Padding = new Thickness(5, 2, 5, 2),
                BorderBrush = GridLine,
                BorderThickness = new Thickness(0, 0, 0, 0.5)
            };
        }

        private static TableCell SpanCell(string text, int span, bool bold = false, Brush? foreground = null)
        {
            var cell = Cell(text, bold: bold, foreground: foreground);
            cell.ColumnSpan = span;
            return cell;
        }

        private static Paragraph Text(string text, Brush? foreground = null, Thickness? margin = null)
        {
            var p = new Paragraph(new Run(text)) { Margin = margin ?? new Thickness(0) };
            if (foreground != null) p.Foreground = foreground;
            return p;
        }

        // كل الأعمدة نسبية: خلط Pixel مع Star في جداول FlowDocument يجعل عمود Star ينكمش
        private static GridLength Star(double w) => new(w, GridUnitType.Star);

        #endregion

        #region أدوات مساعدة

        /// <summary>
        /// الأسنان المنتهية في الدورة: end stage في اسم معالجة مقترحة أو جلسة لنفس السن
        /// </summary>
        private static HashSet<int> GetFinishedTeeth(List<Treatment> treatments, List<CurrentTreat> sessions)
        {
            var set = new HashSet<int>();
            foreach (var t in treatments.Where(t => PatientDetailsWindow.IsEndStage(t.Treatment1)))
                if (ToothNumber(t.Tooth) is int tn) set.Add(tn);
            foreach (var s in sessions.Where(s => s.ToothNumber != null && PatientDetailsWindow.IsEndStage(s.CurrentTreat1)))
                set.Add(s.ToothNumber!.Value);
            return set;
        }

        // الاسم بدون "end stage" (الحالة تظهر في عمودها)
        private static string CleanName(string? name, string fallback)
        {
            string cleaned = PatientDetailsWindow.RemoveEndStage(name);
            return string.IsNullOrWhiteSpace(cleaned) ? fallback : cleaned;
        }

        private static int? ToothNumber(string? tooth) => int.TryParse(tooth?.Trim(), out int n) ? n : null;

        private static DateTime ParseDate(string? date) => DateTime.TryParse(date, out var d) ? d : DateTime.MaxValue;

        private static string FormatDate(string? date) =>
            DateTime.TryParse(date, out var d)
                // الجلسات تحمل الساعة أيضاً: تُعرض إن وُجدت
                ? d.ToString(d.TimeOfDay == TimeSpan.Zero ? "yyyy/MM/dd" : "yyyy/MM/dd HH:mm", System.Globalization.CultureInfo.InvariantCulture)
                : (string.IsNullOrWhiteSpace(date) ? "-" : date!);

        #endregion

        #region الطباعة

        private void Print_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new PrintDialog();
            if (dialog.ShowDialog() != true) return;

            // نسخة مستقلة للطباعة حتى لا يتأثر العرض على الشاشة
            var copy = (FlowDocument)XamlReader.Parse(XamlWriter.Save(BuildDocument()));
            copy.PageWidth = dialog.PrintableAreaWidth > 0 ? dialog.PrintableAreaWidth : A4Width;
            copy.PageHeight = dialog.PrintableAreaHeight > 0 ? dialog.PrintableAreaHeight : A4Height;
            copy.ColumnWidth = copy.PageWidth;
            copy.PagePadding = new Thickness(PageMargin);

            dialog.PrintDocument(((IDocumentPaginatorSource)copy).DocumentPaginator, StatementFileName());
        }

        #endregion

        #region الحفظ كملف PDF باسم المريض

        private const string PdfPrinterName = "Microsoft Print to PDF";

        /// <summary>
        /// اسم الملف: "كشف حساب - الاسم الثلاثي - التاريخ" بدون أحرف غير مسموحة في أسماء الملفات
        /// </summary>
        private string StatementFileName()
        {
            string fullName = _patient == null ? "مريض" :
                string.Join(" ", new[] { _patient.Fname, _patient.Midname, _patient.Lastname }
                    .Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s!.Trim()));
            string name = $"كشف حساب - {fullName} - {DateTime.Now:yyyy-MM-dd}";
            foreach (char ch in System.IO.Path.GetInvalidFileNameChars())
                name = name.Replace(ch, '_');
            return name;
        }

        private void SavePdf_Click(object sender, RoutedEventArgs e)
        {
            // طابعة PDF المدمجة في ويندوز 10/11
            bool hasPdfPrinter = System.Drawing.Printing.PrinterSettings.InstalledPrinters
                .Cast<string>().Any(p => p.Equals(PdfPrinterName, StringComparison.OrdinalIgnoreCase));
            if (!hasPdfPrinter)
            {
                MessageBox.Show("طابعة «Microsoft Print to PDF» غير مثبتة على هذا الجهاز.\n" +
                                "يمكن تفعيلها من: لوحة التحكم ← تشغيل ميزات Windows أو إيقاف تشغيلها.",
                    "حفظ PDF", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string folder = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Clinic Statements");
            System.IO.Directory.CreateDirectory(folder);

            var save = new Microsoft.Win32.SaveFileDialog
            {
                Title = Localization.Loc.T("حفظ كشف الحساب"),
                InitialDirectory = folder,
                FileName = StatementFileName() + ".pdf",
                DefaultExt = ".pdf",
                Filter = Localization.Loc.T("ملف PDF (*.pdf)|*.pdf"),
                AddExtension = true,
                OverwritePrompt = true
            };
            if (save.ShowDialog(this) != true) return;

            try
            {
                Cursor = System.Windows.Input.Cursors.Wait;
                if (System.IO.File.Exists(save.FileName))
                    System.IO.File.Delete(save.FileName);

                var pages = RenderPagesForPdf();
                PrintPagesToPdf(pages, save.FileName);
                foreach (var page in pages) page.Dispose();
            }
            finally
            {
                Cursor = null;
            }

            // انتظار قصير حتى تنهي طابعة PDF كتابة الملف
            for (int i = 0; i < 50 && !System.IO.File.Exists(save.FileName); i++)
                System.Threading.Thread.Sleep(100);

            var open = MessageBox.Show($"تم حفظ كشف الحساب:\n{save.FileName}\n\nهل تريد فتح الملف؟",
                "حفظ PDF", MessageBoxButton.YesNo, MessageBoxImage.Information, MessageBoxResult.Yes,
                MessageBoxOptions.RtlReading);
            if (open == MessageBoxResult.Yes && System.IO.File.Exists(save.FileName))
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(save.FileName) { UseShellExecute = true });
        }

        /// <summary>
        /// تقسيم الكشف إلى صفحات A4 ورسم كل صفحة كصورة بدقة 300 نقطة/إنش
        /// </summary>
        private List<System.Drawing.Bitmap> RenderPagesForPdf()
        {
            const double dpi = 300;
            var doc = BuildDocument();
            doc.PageWidth = A4Width;
            doc.PageHeight = A4Height;
            doc.ColumnWidth = A4Width;
            doc.PagePadding = new Thickness(PageMargin);

            var paginator = ((IDocumentPaginatorSource)doc).DocumentPaginator;
            paginator.PageSize = new Size(A4Width, A4Height);
            paginator.ComputePageCount();

            var result = new List<System.Drawing.Bitmap>();
            for (int i = 0; i < paginator.PageCount; i++)
            {
                using var page = paginator.GetPage(i);
                var rect = new Rect(0, 0, A4Width, A4Height);

                // رسم الصفحة عبر VisualBrush مع خلفية بيضاء
                var visual = new DrawingVisual();
                using (var dc = visual.RenderOpen())
                {
                    dc.DrawRectangle(Brushes.White, null, rect);
                    dc.DrawRectangle(new VisualBrush(page.Visual) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, rect);
                }

                var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap(
                    (int)(A4Width * dpi / 96), (int)(A4Height * dpi / 96), dpi, dpi, PixelFormats.Pbgra32);
                bmp.Render(visual);

                var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
                encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
                var stream = new System.IO.MemoryStream();
                encoder.Save(stream);
                stream.Position = 0;
                result.Add(new System.Drawing.Bitmap(stream));
            }
            return result;
        }

        /// <summary>
        /// طباعة الصفحات على "Microsoft Print to PDF" مع تحديد اسم الملف مباشرة (بدون نافذة الحفظ الخاصة بالطابعة)
        /// </summary>
        private void PrintPagesToPdf(List<System.Drawing.Bitmap> pages, string filePath)
        {
            using var pd = new System.Drawing.Printing.PrintDocument();
            pd.DocumentName = System.IO.Path.GetFileNameWithoutExtension(filePath);
            pd.PrinterSettings.PrinterName = PdfPrinterName;
            pd.PrinterSettings.PrintToFile = true;
            pd.PrinterSettings.PrintFileName = filePath;
            pd.PrintController = new System.Drawing.Printing.StandardPrintController(); // بدون نافذة "جاري الطباعة"

            var a4 = pd.PrinterSettings.PaperSizes.Cast<System.Drawing.Printing.PaperSize>()
                .FirstOrDefault(p => p.Kind == System.Drawing.Printing.PaperKind.A4);
            if (a4 != null) pd.DefaultPageSettings.PaperSize = a4;
            pd.DefaultPageSettings.Margins = new System.Drawing.Printing.Margins(0, 0, 0, 0);
            pd.OriginAtMargins = false;

            int index = 0;
            pd.PrintPage += (_, args) =>
            {
                args.Graphics!.DrawImage(pages[index], args.PageBounds);
                index++;
                args.HasMorePages = index < pages.Count;
            };
            pd.Print();
        }

        #endregion
    }
}
