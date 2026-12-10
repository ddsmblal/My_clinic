using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Extensions.DependencyInjection;
using My_clinic.Helpers;
using My_clinic.Models;
using My_clinic.Utils;

namespace My_clinic
{
    /// <summary>
    /// ربط صور بانوراما موجودة في مجلد بأصحابها: يقترح المريض من اسم الملف (أو اسم المريض داخل DICOM)
    /// عبر PanoramaMatcher، ويعرض كل صورة مع درجة الثقة للمراجعة، ثم ينسخ المحدد إلى ملفات المرضى
    /// بنفس طريقة الإضافة اليدوية (PatientFilesManager). الصور الأصلية لا تُمس.
    /// </summary>
    public partial class PanoramaLinkWindow : Window
    {
        private readonly ObservableCollection<Row> _rows = new();
        private List<PanoramaMatcher.Patient> _patients = new();
        private Dictionary<int, PanoramaMatcher.Patient> _byId = new();
        private bool _busy;
        /// <summary>المجلد الذي جرى البحث فيه (يُنشأ فيه مجلد الصور المربوطة)</summary>
        private string _root = "";
        /// <summary>ملفات كل مريض المسجلة في البرنامج</summary>
        private Dictionary<int, List<PatientFile>> _linked = new();
        /// <summary>أوقات تصوير صور كل مريض الموجودة (تُحسب عند الحاجة)</summary>
        private readonly Dictionary<int, List<(string Name, DateTime Time)>> _captureTimes = new();
        private readonly object _captureLock = new();

        /// <summary>تُنقل إليه الصور الأصلية بعد ربطها، ولا يُبحث فيه مرة أخرى</summary>
        public const string LinkedFolderName = "صور تم ربطها مع البرنامج - احذفها إن لم تعد تحتاجها";

        /// <summary>ماذا يحدث للصورة الأصلية بعد ربطها (يُحفظ آخر اختيار)</summary>
        public enum AfterLink { Move, Delete, Keep }

        private static string AfterLinkFile => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "MyClinic", "panorama_after_link.txt");

        private AfterLink Mode => ((AfterLinkCombo?.SelectedItem as ComboBoxItem)?.Tag as string) switch
        {
            "delete" => AfterLink.Delete,
            "keep" => AfterLink.Keep,
            _ => AfterLink.Move
        };

        /// <summary>فرق الثواني المسموح لاعتبار صورتين بنفس وقت التصوير</summary>
        private const double SameCaptureSeconds = 2;

        public PanoramaLinkWindow()
        {
            InitializeComponent();
            RowsGrid.ItemsSource = _rows;
            CollectionViewSource.GetDefaultView(_rows).Filter = FilterRow;

            foreach (var t in PatientFilesManager.XrayTypes) TypeCombo.Items.Add(t);
            TypeCombo.SelectedItem = "بانوراما";

            string saved = "move";
            try { if (File.Exists(AfterLinkFile)) saved = File.ReadAllText(AfterLinkFile).Trim(); } catch { }
            AfterLinkCombo.SelectedItem = AfterLinkCombo.Items.OfType<ComboBoxItem>().FirstOrDefault(i => i.Tag as string == saved)
                                          ?? AfterLinkCombo.Items[0];
            UpdateCounts();
        }

        #region الصف

        public enum RowState { Sure, Unsure, None, AlreadyLinked, Linked, Failed }

        public sealed class Row : INotifyPropertyChanged
        {
            private string _path = "";
            public string Path { get => _path; set { _path = value; OnChanged(); OnChanged(nameof(FileName)); } }
            public DateTime? CaptureTime { get; set; }
            public string CaptureText => CaptureTime is DateTime t ? "🕒 " + t.ToString("yyyy/MM/dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture) : "";
            /// <summary>اسم صورة المريض الموجودة سابقاً بنفس وقت التصوير</summary>
            public string? DuplicateOf { get; set; }
            /// <summary>نُقل الأصل إلى مجلد الصور المربوطة</summary>
            public bool Moved { get; set; }
            /// <summary>حُذف الأصل إلى سلة المحذوفات</summary>
            public bool Deleted { get; set; }
            public string FileName => System.IO.Path.GetFileName(Path);
            public string SubFolder { get; init; } = "";
            public DateTime? ImageDate { get; set; }
            public ObservableCollection<PanoramaMatcher.Candidate> Candidates { get; } = new();

            private PanoramaMatcher.Candidate? _selected;
            public PanoramaMatcher.Candidate? Selected
            {
                get => _selected;
                set
                {
                    if (_selected == value) return;
                    _selected = value;
                    OnChanged();
                    // اختيار مريض يدوياً لصورة بدون تطابق يحددها للربط
                    if (value != null && State is RowState.None or RowState.Unsure && !IsChecked) IsChecked = true;
                    OnChanged(nameof(Reason));
                }
            }

            private bool _checked;
            public bool IsChecked { get => _checked; set { _checked = value; OnChanged(); } }

            private RowState _state;
            public RowState State
            {
                get => _state;
                set
                {
                    _state = value;
                    OnChanged(); OnChanged(nameof(StatusLabel)); OnChanged(nameof(StatusBackground));
                    OnChanged(nameof(CanLink)); OnChanged(nameof(CanSearch));
                }
            }

            private string _note = "";
            public string Note { get => _note; set { _note = value; OnChanged(nameof(Reason)); } }

            public string Reason
            {
                get
                {
                    var parts = new List<string>();
                    if (Selected?.Reason is { Length: > 0 } r) parts.Add(Localization.Loc.T(r));
                    if (Note.Length > 0) parts.Add(Note);
                    return parts.Count > 0 ? string.Join("\n", parts) : null!;
                }
            }

            public bool CanLink => State is RowState.Sure or RowState.Unsure or RowState.None;
            public bool CanSearch => CanLink;

            public string StatusLabel => Localization.Loc.T(State switch
            {
                RowState.Sure => "🟢 مؤكد",
                RowState.Unsure => "🟡 راجعه",
                RowState.None => "🔴 بدون تطابق",
                RowState.AlreadyLinked => "⚪ مرتبطة سابقاً",
                RowState.Linked => "✔ تم الربط",
                _ => "⚠ فشل"
            });

            public Brush StatusBackground => new SolidColorBrush(State switch
            {
                RowState.Sure => Color.FromRgb(0xD1, 0xFA, 0xE5),
                RowState.Unsure => Color.FromRgb(0xFE, 0xF3, 0xC7),
                RowState.None => Color.FromRgb(0xFE, 0xE2, 0xE2),
                RowState.Linked => Color.FromRgb(0xDB, 0xEA, 0xFE),
                RowState.Failed => Color.FromRgb(0xFE, 0xCA, 0xCA),
                _ => Color.FromRgb(0xF3, 0xF4, 0xF6)
            });

            private ImageSource? _thumb;
            public ImageSource? Thumb { get => _thumb; set { _thumb = value; OnChanged(); } }

            public event PropertyChangedEventHandler? PropertyChanged;
            private void OnChanged([CallerMemberName] string? name = null) =>
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }

        #endregion

        #region البحث والمطابقة

        private void Browse_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new Microsoft.Win32.OpenFolderDialog
            {
                Title = Localization.Loc.T("اختر مجلد صور البانوراما")
            };
            if (Directory.Exists(FolderBox.Text.Trim())) dialog.InitialDirectory = FolderBox.Text.Trim();
            if (dialog.ShowDialog(this) == true)
            {
                FolderBox.Text = dialog.FolderName;
                Match_Click(sender, e);
            }
        }

        private async void Match_Click(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            string folder = FolderBox.Text.Trim();
            if (!Directory.Exists(folder))
            {
                MessageBox.Show("اختر مجلداً موجوداً أولاً.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            SetBusy(true);
            _rows.Clear();
            StatusText.Text = Localization.Loc.T("جاري قراءة المرضى والصور…");
            bool recursive = SubfoldersCheck.IsChecked == true;

            try
            {
                var (patients, linked) = await Task.Run(LoadPatients);
                _root = folder;
                _linked = linked;
                lock (_captureLock) _captureTimes.Clear();
                _patients = patients;
                _byId = patients.ToDictionary(p => p.Id);

                var files = await Task.Run(() => FindImages(folder, recursive));
                if (files.Count == 0)
                {
                    StatusText.Text = Localization.Loc.T("لا توجد صور في هذا المجلد.");
                    return;
                }

                int done = 0;
                var progress = new Progress<int>(n => StatusText.Text = Localization.Loc.T($"جاري المطابقة… {n} من {files.Count}"));
                var rows = await Task.Run(() =>
                {
                    var list = new List<(Row Row, PanoramaMatcher.Result Res)>();
                    foreach (var path in files)
                    {
                        list.Add(MatchFile(folder, path));
                        if (++done % 20 == 0) ((IProgress<int>)progress).Report(done);
                    }
                    return list;
                });

                foreach (var (row, _) in rows.OrderBy(r => r.Row.State).ThenBy(r => r.Row.FileName))
                    _rows.Add(row);
                UpdateCounts();
                StatusText.Text = Localization.Loc.T($"تمت مطابقة {files.Count} صورة. راجع الصور الصفراء والحمراء، ثم اضغط «ربط المحدد».");
                _ = LoadThumbnailsAsync(_rows.ToList());
            }
            catch (Exception ex)
            {
                StatusText.Text = Localization.Loc.T("");
                MessageBox.Show($"تعذرت المطابقة: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                SetBusy(false);
            }
        }

        /// <summary>
        /// المرضى بأسمائهم الموحدة وأيام زياراتهم (للترجيح بتاريخ الصورة)،
        /// والملفات المرتبطة سابقاً لكل مريض (لعدم تكرار الربط عند إعادة التشغيل على نفس المجلد)
        /// </summary>
        private static (List<PanoramaMatcher.Patient>, Dictionary<int, List<PatientFile>>) LoadPatients()
        {
            using var context = App.ServiceProvider.GetRequiredService<ClinicContext>();
            PatientFilesManager.EnsureSchema(context);

            var patients = context.Infos
                .Select(i => new { i.Id, i.Fname, i.Midname, i.Lastname, i.VisitDate })
                .ToList()
                .Select(i =>
                {
                    var p = PanoramaMatcher.MakePatient(i.Id, i.Fname, i.Midname, i.Lastname);
                    if (TryDay(i.VisitDate, out var d)) p.VisitDays.Add(d);
                    return p;
                })
                .Where(p => p.Tokens.Length > 0)
                .ToList();

            var byId = patients.ToDictionary(p => p.Id);
            foreach (var s in context.CurrentTreats.Select(c => new { c.Pid, c.TreatDate }).ToList())
                if (byId.TryGetValue(s.Pid, out var p) && TryDay(s.TreatDate, out var d))
                    p.VisitDays.Add(d);

            var linked = context.PatientFiles.ToList()
                .GroupBy(f => f.Pid)
                .ToDictionary(g => g.Key, g => g.ToList());
            return (patients, linked);
        }

        private static bool TryDay(string? text, out DateTime day)
        {
            day = default;
            if (string.IsNullOrWhiteSpace(text)) return false;
            string t = text.Trim();
            if (t.Length > 10) t = t[..10];
            if (!DateTime.TryParse(t, out var d)) return false;
            day = d.Date;
            return true;
        }

        private static List<string> FindImages(string folder, bool recursive)
        {
            var exts = PatientFilesManager.ImageExtensions.Concat(new[] { ".dcm" })
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            var options = new EnumerationOptions
            {
                RecurseSubdirectories = recursive,
                IgnoreInaccessible = true,
                AttributesToSkip = FileAttributes.Hidden | FileAttributes.System
            };
            string linkedDir = Path.Combine(folder, LinkedFolderName) + Path.DirectorySeparatorChar;
            return Directory.EnumerateFiles(folder, "*", options)
                .Where(f => exts.Contains(Path.GetExtension(f)))
                .Where(f => !f.StartsWith(linkedDir, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        private (Row, PanoramaMatcher.Result) MatchFile(string root, string path)
        {
            string name = Path.GetFileName(path);
            string? dicomName = null;
            DateTime? date = PanoramaMatcher.DateFromName(name);
            if (DicomReader.IsDicomPath(path))
            {
                try
                {
                    DicomReader.Read(path, out var info);
                    dicomName = info.PatientName;
                    if (date == null && DateTime.TryParseExact(info.StudyDate, "yyyyMMdd",
                            System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var sd))
                        date = sd;
                }
                catch { }
            }
            if (date == null)
            {
                try { date = File.GetLastWriteTime(path).Date; } catch { }
            }

            var result = PanoramaMatcher.Match(name, dicomName, date, _patients, _byId);
            string sub = Path.GetDirectoryName(Path.GetRelativePath(root, path)) ?? "";
            var row = new Row { Path = path, SubFolder = sub, ImageDate = date, CaptureTime = GetCaptureTime(path) };
            foreach (var c in result.Candidates) row.Candidates.Add(c);
            row.Selected = result.Candidates.FirstOrDefault();

            if (row.Selected != null && FindDuplicate(row, row.Selected.Patient.Id) is string existing)
            {
                MarkDuplicate(row, existing);
            }
            else
            {
                row.State = result.Level switch
                {
                    PanoramaMatcher.Level.Sure => RowState.Sure,
                    PanoramaMatcher.Level.Unsure => RowState.Unsure,
                    _ => RowState.None
                };
                // فقط المؤكد يُحدد تلقائياً
                row.IsChecked = row.State == RowState.Sure;
            }
            return (row, result);
        }

        private static void MarkDuplicate(Row row, string existing)
        {
            row.State = RowState.AlreadyLinked;
            row.DuplicateOf = existing;
            row.Note = Localization.Loc.T($"يوجد للمريض صورة سابقة بنفس وقت التصوير: {existing}");
            row.IsChecked = false;
        }

        /// <summary>
        /// وقت التصوير: من اسم الملف (تاريخ + ساعة)، وإلا من بيانات EXIF، وإلا تاريخ تعديل الملف
        /// (النسخ إلى ملف المريض يحافظ على تاريخ التعديل، فتبقى المقارنة صحيحة)
        /// </summary>
        private static DateTime? GetCaptureTime(string path)
        {
            if (PanoramaMatcher.DateTimeFromName(Path.GetFileName(path)) is DateTime fromName) return fromName;
            try
            {
                string ext = Path.GetExtension(path).ToLowerInvariant();
                if (ext is ".jpg" or ".jpeg" or ".tif" or ".tiff")
                {
                    using var stream = File.OpenRead(path);
                    var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile,
                                                       BitmapCacheOption.None);
                    if (decoder.Frames[0].Metadata is BitmapMetadata meta && DateTime.TryParse(meta.DateTaken, out var taken))
                        return taken;
                }
            }
            catch { }
            try { return File.GetLastWriteTime(path); } catch { return null; }
        }

        /// <summary>
        /// اسم صورة موجودة عند المريض بنفس وقت التصوير (فرق ثانيتين على الأكثر)، وإلا null.
        /// صورة بنفس الاسم لكن بوقت تصوير مختلف تُعد صورة جديدة.
        /// </summary>
        private string? FindDuplicate(Row row, int patientId)
        {
            if (row.CaptureTime is not DateTime time) return null;
            List<(string Name, DateTime Time)> times;
            lock (_captureLock)
            {
                if (!_captureTimes.TryGetValue(patientId, out times!))
                {
                    times = new List<(string, DateTime)>();
                    if (_linked.TryGetValue(patientId, out var files))
                    {
                        foreach (var f in files)
                        {
                            try
                            {
                                string stored = PatientFilesManager.ResolvePath(f);
                                if (!File.Exists(stored)) continue;
                                if (GetCaptureTime(stored) is DateTime t)
                                    times.Add((f.FileName ?? Path.GetFileName(stored), t));
                            }
                            catch { }
                        }
                    }
                    _captureTimes[patientId] = times;
                }
            }
            foreach (var (name, t) in times)
                if (Math.Abs((t - time).TotalSeconds) <= SameCaptureSeconds)
                    return $"{name} ({t:yyyy/MM/dd HH:mm:ss})";
            return null;
        }

        /// <summary>نقل الصورة الأصلية إلى مجلد الصور المربوطة مع الحفاظ على المجلدات الفرعية. يُرجع رسالة الخطأ أو null</summary>
        /// <summary>
        /// حذف الصورة الأصلية إلى سلة المحذوفات (يمكن استرجاعها منها). يُستدعى فقط بعد التأكد
        /// أن نسخة منها محفوظة في ملف المريض. يُرجع رسالة الخطأ أو null
        /// </summary>
        private static string? DeleteOriginal(Row row)
        {
            try
            {
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(row.Path,
                    Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                    Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                row.Deleted = true;
                return null;
            }
            catch (Exception ex)
            {
                return ex.GetBaseException().Message;
            }
        }

        /// <summary>نقل أو حذف الأصل حسب الاختيار. يُرجع رسالة الخطأ أو null</summary>
        private string? HandleOriginal(Row row, AfterLink mode) => mode switch
        {
            AfterLink.Move => MoveOriginal(row),
            AfterLink.Delete => DeleteOriginal(row),
            _ => null
        };

        private string? MoveOriginal(Row row)
        {
            try
            {
                string dir = Path.Combine(_root, LinkedFolderName, row.SubFolder);
                Directory.CreateDirectory(dir);
                string dest = Path.Combine(dir, row.FileName);
                string stem = Path.GetFileNameWithoutExtension(row.FileName), ext = Path.GetExtension(row.FileName);
                for (int n = 2; File.Exists(dest); n++)
                    dest = Path.Combine(dir, $"{stem} ({n}){ext}");
                File.Move(row.Path, dest);
                row.Path = dest;
                row.Moved = true;
                return null;
            }
            catch (Exception ex)
            {
                return ex.Message;
            }
        }

        private async Task LoadThumbnailsAsync(List<Row> rows)
        {
            foreach (var row in rows)
            {
                if (!IsLoaded) return;
                var bmp = await Task.Run(() =>
                {
                    var b = XrayViewerWindow.LoadBitmap(row.Path, 240);
                    if (b != null && !b.IsFrozen && b.CanFreeze) b.Freeze();
                    return b;
                });
                row.Thumb = bmp;
            }
        }

        #endregion

        #region العرض والتحديد

        private bool FilterRow(object o)
        {
            if (o is not Row row) return false;
            string tag = (FilterCombo?.SelectedItem as ComboBoxItem)?.Tag as string ?? "all";
            return tag switch
            {
                "sure" => row.State == RowState.Sure,
                "unsure" => row.State == RowState.Unsure,
                "none" => row.State is RowState.None or RowState.Failed,
                "done" => row.State is RowState.AlreadyLinked or RowState.Linked,
                _ => true
            };
        }

        private void Filter_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (!IsLoaded) return;
            CollectionViewSource.GetDefaultView(_rows).Refresh();
        }

        private void UpdateCounts()
        {
            int sure = _rows.Count(r => r.State == RowState.Sure);
            int unsure = _rows.Count(r => r.State == RowState.Unsure);
            int none = _rows.Count(r => r.State is RowState.None or RowState.Failed);
            int done = _rows.Count(r => r.State is RowState.AlreadyLinked or RowState.Linked);
            CountsText.Text = _rows.Count == 0 ? ""
                : $"🟢 {sure}   🟡 {unsure}   🔴 {none}   ⚪ {done}";
            UpdateLinkButton();
        }

        private IEnumerable<Row> DuplicatesToMove() =>
            Mode != AfterLink.Keep
                ? _rows.Where(r => r.State == RowState.AlreadyLinked && !r.Moved && !r.Deleted && File.Exists(r.Path))
                : Enumerable.Empty<Row>();

        private void UpdateLinkButton()
        {
            int n = _rows.Count(r => r.IsChecked && r.CanLink && r.Selected != null);
            int dups = DuplicatesToMove().Count();
            LinkButton.Content = Localization.Loc.T($"🔗 ربط المحدد ({n})");
            LinkButton.IsEnabled = (n > 0 || dups > 0) && !_busy;
        }

        private void AfterLink_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (!IsLoaded) return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(AfterLinkFile)!);
                File.WriteAllText(AfterLinkFile, (AfterLinkCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "move");
            }
            catch { }
            UpdateLinkButton();
        }

        private void SelectSure_Click(object sender, RoutedEventArgs e)
        {
            foreach (var r in _rows) r.IsChecked = r.State == RowState.Sure;
            UpdateLinkButton();
        }

        private void SelectNone_Click(object sender, RoutedEventArgs e)
        {
            foreach (var r in _rows) r.IsChecked = false;
            UpdateLinkButton();
        }

        protected override void OnPreviewMouseUp(MouseButtonEventArgs e)
        {
            base.OnPreviewMouseUp(e);
            // تحديث عدد المحدد بعد النقر على مربع الاختيار أو تغيير المريض
            Dispatcher.BeginInvoke(new Action(UpdateLinkButton), System.Windows.Threading.DispatcherPriority.Background);
        }

        protected override void OnPreviewKeyUp(KeyEventArgs e)
        {
            base.OnPreviewKeyUp(e);
            Dispatcher.BeginInvoke(new Action(UpdateLinkButton), System.Windows.Threading.DispatcherPriority.Background);
        }

        /// <summary>نقرتان على الصف: فتح الصورة بالبرنامج الافتراضي</summary>
        private void RowsGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (e.OriginalSource is DependencyObject src && FindParent<ComboBox>(src) == null && FindParent<Button>(src) == null
                && RowsGrid.SelectedItem is Row row && File.Exists(row.Path))
            {
                try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(row.Path) { UseShellExecute = true }); }
                catch (Exception ex)
                {
                    MessageBox.Show($"تعذر فتح الصورة: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }

        private static T? FindParent<T>(DependencyObject? d) where T : DependencyObject
        {
            while (d != null && d is not T)
                d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
            return d as T;
        }

        /// <summary>اختيار مريض غير موجود في الاقتراحات: بحث بالاسم أو رقم الإضبارة</summary>
        private void SearchPatient_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is not Row row) return;
            var picked = PickPatient(row);
            if (picked == null) return;

            var existing = row.Candidates.FirstOrDefault(c => c.Patient.Id == picked.Id);
            if (existing == null)
            {
                existing = new PanoramaMatcher.Candidate { Patient = picked, Score = 1, Reason = "اختيار يدوي" };
                row.Candidates.Insert(0, existing);
            }
            row.Selected = existing;
            row.IsChecked = true;
            UpdateLinkButton();
        }

        private PanoramaMatcher.Patient? PickPatient(Row row)
        {
            var box = new TextBox { Height = 34, FontSize = 15, Margin = new Thickness(0, 0, 0, 8), VerticalContentAlignment = VerticalAlignment.Center };
            var list = new ListBox { FontSize = 14, Height = 360 };
            var ok = new Button { Content = "✔ اختيار", Width = 110, Height = 34, IsDefault = true, Margin = new Thickness(0, 8, 0, 0) };
            var panel = new DockPanel { Margin = new Thickness(14) };
            var hint = new TextBlock
            {
                Text = Localization.Loc.T("اكتب جزءاً من الاسم أو رقم الإضبارة"),
                Foreground = Brushes.Gray, Margin = new Thickness(0, 0, 0, 6)
            };
            DockPanel.SetDock(hint, Dock.Top);
            DockPanel.SetDock(box, Dock.Top);
            DockPanel.SetDock(ok, Dock.Bottom);
            panel.Children.Add(hint);
            panel.Children.Add(box);
            panel.Children.Add(ok);
            panel.Children.Add(list);

            var win = new Window
            {
                Title = Localization.Loc.T("اختيار المريض") + " — " + row.FileName,
                Width = 520, SizeToContent = SizeToContent.Height, Owner = this,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                FlowDirection = FlowDirection.RightToLeft, ResizeMode = ResizeMode.NoResize,
                ShowInTaskbar = false, Content = panel, Background = new SolidColorBrush(Color.FromRgb(0xF5, 0xF7, 0xFA))
            };

            void Refresh()
            {
                string q = PanoramaMatcher.NormalizeLetters(box.Text).Trim().TrimStart('#');
                IEnumerable<PanoramaMatcher.Patient> found;
                if (q.Length == 0)
                    found = row.Candidates.Select(c => c.Patient);
                else if (q.All(char.IsDigit))
                    found = _patients.Where(p => p.Id.ToString().StartsWith(q)).OrderBy(p => p.Id);
                else
                {
                    var parts = PanoramaMatcher.Tokenize(q);
                    found = _patients.Where(p => parts.All(t => p.SearchKey.Contains(t)) ||
                                                 PanoramaMatcher.NormalizeLetters(p.Display).Contains(q));
                }
                list.ItemsSource = found.Take(200).Select(p => new ListBoxItem { Content = $"#{p.Id}   {p.Display}", Tag = p }).ToList();
                if (list.Items.Count > 0) list.SelectedIndex = 0;
            }

            PanoramaMatcher.Patient? result = null;
            box.TextChanged += (_, __) => Refresh();
            ok.Click += (_, __) =>
            {
                result = (list.SelectedItem as ListBoxItem)?.Tag as PanoramaMatcher.Patient;
                if (result != null) win.DialogResult = true;
            };
            list.MouseDoubleClick += (_, __) => ok.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            box.PreviewKeyDown += (_, k) =>
            {
                if (k.Key == Key.Down && list.Items.Count > 0) { list.SelectedIndex = Math.Min(list.SelectedIndex + 1, list.Items.Count - 1); k.Handled = true; }
                if (k.Key == Key.Up && list.Items.Count > 0) { list.SelectedIndex = Math.Max(list.SelectedIndex - 1, 0); k.Handled = true; }
            };
            win.Loaded += (_, __) => { Refresh(); box.Focus(); };
            return win.ShowDialog() == true ? result : null;
        }

        #endregion

        #region الربط

        private async void Link_Click(object sender, RoutedEventArgs e)
        {
            if (_busy) return;
            var toLink = _rows.Where(r => r.IsChecked && r.CanLink && r.Selected != null).ToList();
            var dups = DuplicatesToMove().ToList();
            if (toLink.Count == 0 && dups.Count == 0) return;

            string type = TypeCombo.SelectedItem as string ?? "بانوراما";
            var mode = Mode;
            bool move = mode != AfterLink.Keep;

            // تأكيد المستخدم: قائمة بكل صورة وصاحبها (والمكررة التي ستُنقل فقط)، مع إمكانية استبعاد أي صورة،
            // وزر التأكيد لا يعمل إلا بعد التأشير على "راجعت…"
            (toLink, dups) = ConfirmLinks(toLink, dups, type, mode);
            if (toLink.Count == 0 && dups.Count == 0) return;

            SetBusy(true);
            int ok = 0, failed = 0, skipped = 0, moved = 0, deleted = 0, moveFailed = 0;
            try
            {
                // الملفات المرتبطة حالياً (تُقرأ من جديد: ربما أُضيف شيء منذ المطابقة)
                _linked = await Task.Run(() =>
                {
                    using var context = App.ServiceProvider.GetRequiredService<ClinicContext>();
                    return context.PatientFiles.ToList().GroupBy(f => f.Pid).ToDictionary(g => g.Key, g => g.ToList());
                });
                lock (_captureLock) _captureTimes.Clear();

                int i = 0;
                foreach (var row in toLink)
                {
                    StatusText.Text = Localization.Loc.T($"جاري الربط… {++i} من {toLink.Count}");
                    int pid = row.Selected!.Patient.Id;
                    try
                    {
                        string? existing = await Task.Run(() => FindDuplicate(row, pid));
                        if (existing != null)
                        {
                            MarkDuplicate(row, existing);
                            skipped++;
                            if (move) dups.Add(row);
                        }
                        else
                        {
                            var added = await Task.Run(() => new PatientFilesManager(pid).AddFile(row.Path, type));
                            if (!_linked.TryGetValue(pid, out var list)) _linked[pid] = list = new List<PatientFile>();
                            list.Add(added);
                            lock (_captureLock)
                            {
                                if (_captureTimes.TryGetValue(pid, out var times) && row.CaptureTime is DateTime ct)
                                    times.Add((added.FileName ?? row.FileName, ct));
                            }
                            row.State = RowState.Linked;
                            row.Note = Localization.Loc.T($"رُبطت بالمريض #{pid}");
                            ok++;

                            if (move)
                            {
                                if (await Task.Run(() => HandleOriginal(row, mode)) is string error)
                                {
                                    row.Note += "\n" + Localization.Loc.T(mode == AfterLink.Delete
                                        ? $"تعذر حذف الصورة الأصلية: {error}" : $"تعذر نقل الصورة الأصلية: {error}");
                                    moveFailed++;
                                }
                                else if (mode == AfterLink.Delete) deleted++;
                                else moved++;
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        row.State = RowState.Failed;
                        row.Note = ex.Message;
                        failed++;
                    }
                    row.IsChecked = false;
                }

                // المكررة (موجودة سابقاً عند المريض): تُنقل أو تُحذف فقط بدون إضافة
                foreach (var row in dups.Distinct())
                {
                    if (row.Moved || row.Deleted || !File.Exists(row.Path)) continue;
                    if (await Task.Run(() => HandleOriginal(row, mode)) is string error)
                    {
                        row.Note += "\n" + Localization.Loc.T(mode == AfterLink.Delete
                            ? $"تعذر حذف الصورة الأصلية: {error}" : $"تعذر نقل الصورة الأصلية: {error}");
                        moveFailed++;
                    }
                    else if (mode == AfterLink.Delete) deleted++;
                    else moved++;
                }
            }
            finally
            {
                SetBusy(false);
                UpdateCounts();
            }

            string summary = $"تم ربط {ok} صورة";
            if (skipped > 0) summary += $"، وتُركت {skipped} لها صورة سابقة بنفس وقت التصوير";
            if (failed > 0) summary += $"، وفشلت {failed} (انظر الحالة ⚠)";
            if (moved > 0) summary += $"\nنُقلت {moved} صورة أصلية إلى المجلد «{LinkedFolderName}»";
            if (deleted > 0) summary += $"\nحُذفت {deleted} صورة أصلية إلى سلة المحذوفات";
            if (moveFailed > 0) summary += mode == AfterLink.Delete
                ? $"\nتعذر حذف {moveFailed} صورة أصلية (ربما مفتوحة في برنامج آخر)"
                : $"\nتعذر نقل {moveFailed} صورة أصلية (ربما مفتوحة في برنامج آخر)";
            StatusText.Text = Localization.Loc.T(summary.Replace("\n", " — "));

            var icon = failed > 0 || moveFailed > 0 ? MessageBoxImage.Warning : MessageBoxImage.Information;
            if (moved > 0)
            {
                if (MessageBox.Show(summary + "\n\nهل تريد فتح هذا المجلد؟", "ربط الصور", MessageBoxButton.YesNo, icon) == MessageBoxResult.Yes)
                {
                    try
                    {
                        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                            Path.Combine(_root, LinkedFolderName)) { UseShellExecute = true });
                    }
                    catch { }
                }
            }
            else
            {
                MessageBox.Show(summary, "ربط الصور", MessageBoxButton.OK, icon);
            }
        }

        /// <summary>
        /// نافذة تأكيد الربط: صورة مصغرة + اسم الملف ← المريض لكل صورة، مع مربع لاستبعادها،
        /// ثم الصور الموجودة سابقاً عند أصحابها (بنفس وقت التصوير) التي ستُنقل فقط.
        /// تُرجع ما أكده المستخدم (قائمتان فارغتان = إلغاء)
        /// </summary>
        private (List<Row> Link, List<Row> MoveOnly) ConfirmLinks(List<Row> rows, List<Row> dups, string type, AfterLink mode)
        {
            var include = rows.Concat(dups).Distinct().ToDictionary(r => r, _ => true);
            int unsure = rows.Count(r => r.State != RowState.Sure);

            var title = new TextBlock
            {
                Text = Localization.Loc.T($"سيتم ربط {rows.Count} صورة بأصحابها كنوع «{type}»"),
                FontSize = 17, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 4)
            };
            var subtitle = new TextBlock
            {
                Text = Localization.Loc.T(mode switch
                {
                    AfterLink.Move => $"تأكد أن كل صورة بجانب صاحبها الصحيح. أزل التأشير عن أي صورة لاستبعادها. بعد الربط تُنقل الصور الأصلية إلى المجلد «{LinkedFolderName}».",
                    AfterLink.Delete => "تأكد أن كل صورة بجانب صاحبها الصحيح. أزل التأشير عن أي صورة لاستبعادها. بعد الربط تُحذف الصور الأصلية إلى سلة المحذوفات (يمكن استرجاعها منها).",
                    _ => "تأكد أن كل صورة بجانب صاحبها الصحيح. أزل التأشير عن أي صورة لاستبعادها. الصور الأصلية تبقى في مكانها."
                }),
                Foreground = mode == AfterLink.Delete ? new SolidColorBrush(Color.FromRgb(0xB9, 0x1C, 0x1C)) : Brushes.Gray,
                FontWeight = mode == AfterLink.Delete ? FontWeights.SemiBold : FontWeights.Normal,
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8)
            };
            var warning = new TextBlock
            {
                Text = Localization.Loc.T($"⚠ منها {unsure} غير مؤكدة (🟡/🔴): راجعها بعناية."),
                Foreground = new SolidColorBrush(Color.FromRgb(0xB4, 0x53, 0x09)), FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 0, 0, 8), Visibility = unsure > 0 ? Visibility.Visible : Visibility.Collapsed
            };

            var listPanel = new StackPanel();
            var confirmButton = new Button
            {
                MinWidth = 170, Height = 38, FontSize = 15, FontWeight = FontWeights.Bold, IsEnabled = false, Padding = new Thickness(12, 0, 12, 0),
                Foreground = Brushes.White, Background = new SolidColorBrush(Color.FromRgb(0x05, 0x96, 0x69)),
                BorderThickness = new Thickness(0), Margin = new Thickness(0, 0, 8, 0)
            };
            var reviewed = new CheckBox
            {
                Content = Localization.Loc.T("راجعت القائمة وأؤكد أن كل صورة لصاحبها"),
                FontSize = 14, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 10)
            };

            void UpdateConfirm()
            {
                int n = rows.Count(r => include[r]);
                int m = dups.Count(r => include[r]);
                string text = n > 0 ? $"🔗 تأكيد ربط {n} صورة"
                    : mode == AfterLink.Delete ? $"🗑 تأكيد حذف {m} صورة" : $"📁 تأكيد نقل {m} صورة";
                confirmButton.Content = Localization.Loc.T(text);
                confirmButton.IsEnabled = reviewed.IsChecked == true && n + m > 0;
            }

            void AddHeader(string text)
            {
                listPanel.Children.Add(new TextBlock
                {
                    Text = Localization.Loc.T(text), FontSize = 15, FontWeight = FontWeights.Bold,
                    Margin = new Thickness(0, 10, 0, 6), TextWrapping = TextWrapping.Wrap
                });
            }

            void AddRow(Row row, bool duplicate)
            {
                var check = new CheckBox { IsChecked = true, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
                check.Checked += (_, __) => { include[row] = true; UpdateConfirm(); };
                check.Unchecked += (_, __) => { include[row] = false; UpdateConfirm(); };

                var image = new Image { Source = row.Thumb, Width = 120, Height = 64, Stretch = Stretch.Uniform, Margin = new Thickness(0, 0, 10, 0) };
                var file = new TextBlock { Text = row.FileName, FontSize = 13, TextWrapping = TextWrapping.Wrap };
                Localization.Loc.SetRaw(file, true);
                var when = new TextBlock { Text = row.CaptureText, FontSize = 11, Foreground = Brushes.Gray };
                var arrow = new TextBlock { Text = "⬅", FontSize = 16, Margin = new Thickness(10, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
                var patientCell = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                var patient = new TextBlock
                {
                    Text = row.Selected != null ? $"#{row.Selected.Patient.Id}   {row.Selected.Patient.Display}" : "",
                    FontSize = 15, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap
                };
                Localization.Loc.SetRaw(patient, true);
                patientCell.Children.Add(patient);
                if (duplicate && row.DuplicateOf != null)
                {
                    patientCell.Children.Add(new TextBlock
                    {
                        Text = Localization.Loc.T($"الصورة السابقة: {row.DuplicateOf}"),
                        FontSize = 12, Foreground = new SolidColorBrush(Color.FromRgb(0x4B, 0x55, 0x63)), TextWrapping = TextWrapping.Wrap
                    });
                }
                var status = new Border
                {
                    Background = row.StatusBackground, CornerRadius = new CornerRadius(10), Padding = new Thickness(6, 2, 6, 2),
                    Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
                    Child = new TextBlock { Text = row.StatusLabel, FontSize = 12 }
                };

                var grid = new Grid { Margin = new Thickness(0, 3, 0, 3) };
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.3, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                var fileCell = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                fileCell.Children.Add(file);
                fileCell.Children.Add(when);
                UIElement[] cells = { check, image, fileCell, arrow, patientCell, status };
                for (int i = 0; i < cells.Length; i++)
                {
                    Grid.SetColumn(cells[i], i);
                    grid.Children.Add(cells[i]);
                }
                listPanel.Children.Add(new Border
                {
                    Child = grid, Padding = new Thickness(8, 4, 8, 4), Margin = new Thickness(0, 0, 0, 4),
                    Background = duplicate ? new SolidColorBrush(Color.FromRgb(0xF9, 0xFA, 0xFB)) : Brushes.White,
                    CornerRadius = new CornerRadius(6),
                    BorderBrush = new SolidColorBrush(Color.FromRgb(0xE5, 0xE7, 0xEB)), BorderThickness = new Thickness(1)
                });
            }

            if (rows.Count > 0)
            {
                if (dups.Count > 0) AddHeader($"🔗 صور جديدة ستُربط ({rows.Count})");
                foreach (var row in rows) AddRow(row, false);
            }
            if (dups.Count > 0)
            {
                AddHeader(mode == AfterLink.Delete
                    ? $"⚪ موجودة سابقاً عند المريض بنفس وقت التصوير ({dups.Count}): لن تُضاف مرة أخرى، تُحذف فقط إلى سلة المحذوفات"
                    : $"⚪ موجودة سابقاً عند المريض بنفس وقت التصوير ({dups.Count}): لن تُضاف مرة أخرى، تُنقل فقط إلى مجلد الصور المربوطة");
                foreach (var row in dups) AddRow(row, true);
            }
            if (rows.Count == 0)
                title.Text = Localization.Loc.T(mode == AfterLink.Delete
                    ? $"حذف {dups.Count} صورة موجودة سابقاً عند أصحابها"
                    : $"نقل {dups.Count} صورة موجودة سابقاً عند أصحابها");

            var cancel = new Button { Content = "↩ رجوع للمراجعة", Width = 150, Height = 38, FontSize = 14, IsCancel = true };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
            buttons.Children.Add(confirmButton);
            buttons.Children.Add(cancel);

            var top = new StackPanel();
            top.Children.Add(title);
            top.Children.Add(subtitle);
            top.Children.Add(warning);
            var bottom = new StackPanel();
            bottom.Children.Add(reviewed);
            bottom.Children.Add(buttons);

            var root = new DockPanel { Margin = new Thickness(16) };
            DockPanel.SetDock(top, Dock.Top);
            DockPanel.SetDock(bottom, Dock.Bottom);
            root.Children.Add(top);
            root.Children.Add(bottom);
            root.Children.Add(new ScrollViewer { Content = listPanel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });

            var win = new Window
            {
                Title = Localization.Loc.T("تأكيد الربط"), Width = 920, Height = 660, MinHeight = 360, Owner = this,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, FlowDirection = FlowDirection.RightToLeft,
                ShowInTaskbar = false, Content = root, Background = new SolidColorBrush(Color.FromRgb(0xF5, 0xF7, 0xFA))
            };
            reviewed.Checked += (_, __) => UpdateConfirm();
            reviewed.Unchecked += (_, __) => UpdateConfirm();
            confirmButton.Click += (_, __) => win.DialogResult = true;
            UpdateConfirm();

            if (win.ShowDialog() != true) return (new List<Row>(), new List<Row>());

            // الصور المستبعدة تبقى في الجدول بدون تحديد
            foreach (var row in rows.Where(r => !include[r])) row.IsChecked = false;
            UpdateLinkButton();
            return (rows.Where(r => include[r]).ToList(), dups.Where(r => include[r]).ToList());
        }

        private void SetBusy(bool busy)
        {
            _busy = busy;
            MatchButton.IsEnabled = !busy;
            Cursor = busy ? Cursors.Wait : null;
            UpdateLinkButton();
        }

        #endregion
    }
}
