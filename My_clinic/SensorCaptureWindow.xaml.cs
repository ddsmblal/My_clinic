using Microsoft.Win32;
using My_clinic.Utils;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace My_clinic
{
    /// <summary>
    /// مراقبة مجلد السنسور (C:\PatientData\&lt;رقم&gt;\*.iosb).
    /// برنامج السنسور قد يكتب الصورة ثم ينقلها أو يحذفها خلال ثوانٍ، لذلك:
    /// 1) فور ظهور الملف نأخذ "لقطة" منه في الذاكرة، ونعيد المحاولة كل 150 مللي ثانية
    ///    حتى يكتمل (فك ضغط zstd ينجح) — ولا يهم بعدها إن نُقل الملف أو حُذف.
    /// 2) الملف المقفل مؤقتاً يُعاد فحصه ولا يُعتبر تالفاً.
    /// 3) كل خطوة تُسجل في المستندات\Clinic Logs\sensor.log للتشخيص.
    /// المراقبة = FileSystemWatcher على كل الملفات + فحص دوري كل ثانية (احتياطاً).
    /// </summary>
    public partial class SensorCaptureWindow : Window
    {
        /// <summary>صورة PNG مؤقتة جاهزة للإضافة إلى ملف المريض</summary>
        public string? ResultPng { get; private set; }
        public string? SourceFile { get; private set; }

        private readonly string _displayName;
        private readonly DateTime _startedAt = DateTime.Now;
        private readonly ConcurrentDictionary<string, byte> _existing = new(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentDictionary<string, byte> _inProgress = new(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentDictionary<string, byte> _failed = new(StringComparer.OrdinalIgnoreCase);
        private readonly DispatcherTimer _poll = new() { Interval = TimeSpan.FromSeconds(1) };
        private readonly CancellationTokenSource _cts = new();
        private FileSystemWatcher? _watcher;
        private string _folder;
        private int _done; // 1 = تم الحصول على صورة (أو قيد التحويل)
        private int _iosbSeen; // 1 = ظهر ملف .iosb جديد (له الأولوية على الصور العادية)
        private CaptureImage.CaptureFormat _format = CaptureImage.SelectedFormat; // نوع الملف المنتظر
        private bool _initializingFormat;
        private readonly ConcurrentDictionary<string, byte> _otherFormat = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// مهلة انتظار ملف .iosb بعد اكتمال صورة عادية: برنامج السنسور يحفظ مصغرة (jpg/png...)
        /// بجانب الملف الأصلي، فلا نأخذ الصورة العادية إلا إن لم يظهر .iosb خلال هذه المدة
        /// </summary>
        private static readonly TimeSpan IosbPriorityWait = TimeSpan.FromSeconds(6);
        private bool _askSmoothing; // اختيار درجة النعومة مع هذه الصورة
        private bool _askOrientation; // ضبط اتجاه الصورة مع هذه الصورة
        private readonly int? _tooth;
        private readonly string? _locationKey; // موقع السن في الفم (لاتجاه الصورة)

        /// <param name="toothLabel">النص المعروض، مثل "السن 16"</param>
        /// <param name="displayName">اسم الصورة الناتجة</param>
        /// <param name="folder">مجلد بديل للمراقبة (افتراضياً المجلد المحفوظ في الإعدادات)</param>
        /// <param name="tooth">رقم السن (لتدوير/عكس الصورة حسب موقعه في الفم)</param>
        public SensorCaptureWindow(string toothLabel, string displayName, string? folder = null, int? tooth = null)
        {
            InitializeComponent();
            _displayName = displayName;
            _tooth = tooth;
            _locationKey = OrientationSettings.LocationKey(tooth);
            ToothText.Text = toothLabel;
            _folder = folder ?? SensorSettings.Folder;
            _poll.Tick += (_, __) => PollFolder();
            Loaded += (_, __) =>
            {
                _initializingFormat = true;
                FormatCombo.ItemsSource = CaptureImage.Formats;
                FormatCombo.SelectedItem = CaptureImage.Formats.First(f => f.Key == _format.Key);
                _initializingFormat = false;
                UpdateSmoothingText();
                UpdateOrientationText();
                StartWatching();
            };
            Closed += (_, __) => { _cts.Cancel(); StopWatching(); };
        }

        private void StartWatching()
        {
            StopWatching();
            FolderText.Text = _folder;
            IosbConverter.Log($"--- بدء الانتظار. المجلد: {_folder} (موجود: {Directory.Exists(_folder)})");

            if (!Directory.Exists(_folder))
            {
                StatusText.Text = "⚠️ مجلد السنسور غير موجود. اضغط \"تغيير...\" واختر المجلد الذي يحفظ فيه برنامج السنسور الصور.";
                Progress.IsIndeterminate = false;
                return;
            }

            // الصور الموجودة قبل البدء لا تُعتبر جديدة
            _existing.Clear();
            foreach (var f in SafeEnumerate(_folder)) _existing.TryAdd(f, 0);
            IosbConverter.Log($"صور موجودة مسبقاً: {_existing.Count}");

            try
            {
                // كل الملفات (وليس *.iosb فقط): السنسور قد يكتب باسم مؤقت ثم يعيد التسمية
                _watcher = new FileSystemWatcher(_folder)
                {
                    IncludeSubdirectories = true,
                    InternalBufferSize = 64 * 1024,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.DirectoryName
                };
                _watcher.Created += (_, e) => OnFileEvent("إنشاء", e.FullPath);
                _watcher.Changed += (_, e) => OnFileEvent("تعديل", e.FullPath);
                _watcher.Renamed += (_, e) => { IosbConverter.Log($"إعادة تسمية: {e.OldFullPath} → {e.FullPath}"); OnFileEvent("إعادة تسمية", e.FullPath); };
                _watcher.Deleted += (_, e) => { if (IsSensorFile(e.FullPath)) IosbConverter.Log($"حُذف/نُقل: {e.FullPath}"); };
                _watcher.Error += (_, e) => IosbConverter.Log("خطأ في المراقبة: " + e.GetException().Message);
                _watcher.EnableRaisingEvents = true;
            }
            catch (Exception ex)
            {
                _watcher = null; // الفحص الدوري يكفي
                IosbConverter.Log("تعذر تشغيل المراقبة الفورية: " + ex.Message);
            }

            Progress.IsIndeterminate = true;
            StatusText.Text = "التقط الصورة الآن ببرنامج السنسور، وستُضاف تلقائياً إلى ملف المريض.";
            _poll.Start();
        }

        private void StopWatching()
        {
            _poll.Stop();
            if (_watcher != null)
            {
                _watcher.EnableRaisingEvents = false;
                _watcher.Dispose();
                _watcher = null;
            }
        }

        /// <summary>.iosb وكل صيغ الصور المعروفة و DICOM</summary>
        private static bool IsSensorFile(string path) => CaptureImage.IsCandidate(path);

        private static List<string> SafeEnumerate(string folder)
        {
            try
            {
                return Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
                    .Where(CaptureImage.IsCandidate)
                    .ToList();
            }
            catch
            {
                return new List<string>();
            }
        }

        /// <summary>حدث من المراقب (على خيط خلفي): نبدأ أخذ اللقطة فوراً</summary>
        private void OnFileEvent(string kind, string path)
        {
            if (_done == 1 || !IsSensorFile(path)) return;
            if (_existing.ContainsKey(path) || _failed.ContainsKey(path)) return;
            if (!_format.Matches(path)) { NoteOtherFormat(path); return; } // ليس النوع المختار
            if (!_inProgress.TryAdd(path, 0)) return; // قيد المعالجة
            if (CaptureImage.KindOf(path) == CaptureImage.Kind.Iosb) Interlocked.Exchange(ref _iosbSeen, 1);
            IosbConverter.Log($"{kind}: {path}");
            _ = CaptureAsync(path);
        }

        /// <summary>فحص دوري احتياطي (إن فات المراقبَ حدثٌ)</summary>
        private void PollFolder()
        {
            if (_done == 1) return;
            foreach (var f in SafeEnumerate(_folder))
            {
                if (_existing.ContainsKey(f) || _failed.ContainsKey(f) || _inProgress.ContainsKey(f)) continue;
                DateTime t;
                try { t = File.GetLastWriteTime(f); } catch { continue; }
                if (t < _startedAt.AddSeconds(-5)) { _existing.TryAdd(f, 0); continue; }
                OnFileEvent("فحص دوري", f);
            }
        }

        /// <summary>
        /// أخذ لقطة مكتملة من الملف ثم تحويلها. نعيد المحاولة حتى 20 ثانية
        /// (الملف ما زال يُكتب، أو مقفل مؤقتاً).
        /// </summary>
        private async Task CaptureAsync(string path)
        {
            Dispatcher.Invoke(() => StatusText.Text = "📥 وصلت صورة جديدة، جارٍ قراءتها...");
            byte[]? snapshot = null;
            string lastProblem = "";
            var kind = CaptureImage.KindOf(path);
            long lastLength = -1;
            var deadline = DateTime.Now.AddSeconds(20);
            DateTime? missingSince = null;

            try
            {
                while (DateTime.Now < deadline && !_cts.IsCancellationRequested)
                {
                    try
                    {
                        byte[] bytes = IosbConverter.ReadShared(path);
                        missingSince = null;
                        // مكتمل: zstd يُفك بنجاح، أو صورة حجمها ثابت ويمكن فكها، أو DICOM حجمه ثابت
                        bool sizeStable = bytes.Length > 0 && bytes.Length == lastLength;
                        lastLength = bytes.Length;
                        bool complete = kind switch
                        {
                            CaptureImage.Kind.Iosb => IosbConverter.IsCompleteZstd(bytes),
                            CaptureImage.Kind.Image => sizeStable && CaptureImage.TryDecode(bytes) != null,
                            _ => sizeStable
                        };
                        if (complete)
                        {
                            snapshot = bytes;
                            break;
                        }
                        lastProblem = $"الملف غير مكتمل بعد ({bytes.Length:N0} بايت)";
                    }
                    catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
                    {
                        missingSince ??= DateTime.Now;
                        lastProblem = "اختفى الملف (نقله أو حذفه برنامج السنسور قبل قراءته)";
                        if (DateTime.Now - missingSince > TimeSpan.FromSeconds(3)) break;
                    }
                    catch (IOException ex)
                    {
                        lastProblem = "الملف مقفل من برنامج السنسور: " + ex.Message; // نعيد المحاولة
                    }
                    catch (UnauthorizedAccessException ex)
                    {
                        lastProblem = "لا توجد صلاحية لقراءة الملف: " + ex.Message;
                    }

                    await Task.Delay(150, _cts.Token);
                }

                if (snapshot == null)
                {
                    IosbConverter.Log($"فشل أخذ لقطة من {path}: {lastProblem}");
                    _failed.TryAdd(path, 0);
                    Dispatcher.Invoke(() => StatusText.Text =
                        $"⚠️ تعذر قراءة الصورة: {lastProblem}\nما زال البرنامج ينتظر... يمكنك الالتقاط مرة أخرى.");
                    return;
                }

                IosbConverter.Log($"لقطة مكتملة: {snapshot.Length:N0} بايت");

                // الأولوية لملف السنسور الأصلي (.iosb): الصورة العادية قد تكون مصغرة يحفظها برنامج السنسور
                // (في الوضع التلقائي فقط؛ عند اختيار نوع محدد يُؤخذ الملف فوراً)
                if (kind != CaptureImage.Kind.Iosb && _format.IsAuto && !await WaitForNoIosb(path))
                {
                    _existing.TryAdd(path, 0); // مصغرة: لا نعيد فحصها
                    IosbConverter.Log($"تجاهل (يوجد ملف .iosb له الأولوية - غالباً مصغرة): {path}");
                    return;
                }

                if (Interlocked.CompareExchange(ref _done, 1, 0) != 0)
                    return; // صورة أخرى سبقتها

                string png;
                try
                {
                    Dispatcher.Invoke(() => StatusText.Text = "🔄 جارٍ تحويل الصورة...");

                    if (kind == CaptureImage.Kind.Raw)
                    {
                        // DICOM: يُحفظ كما هو بدون تحويل
                        png = CaptureImage.SaveTempRaw(snapshot, path, _displayName);
                        IosbConverter.Log("ملف بدون تحويل: " + png);
                    }
                    else
                    {
                        // صورة السنسور (.iosb) أو صورة عادية (jpg/png/bmp/tif...)
                        CaptureImage.Decoded image;
                        if (kind == CaptureImage.Kind.Iosb)
                        {
                            var (px, iw, ih) = IosbConverter.Decode(snapshot);
                            image = new CaptureImage.Decoded { Width = iw, Height = ih, Gray = px, Preview = px };
                        }
                        else
                        {
                            image = CaptureImage.TryDecode(snapshot)
                                    ?? throw new InvalidDataException("تعذر قراءة الصورة.");
                        }
                        int w = image.Width, h = image.Height;
                        IosbConverter.Log($"صورة {w}×{h} {(image.IsColor ? "ملونة" : "رمادية")}");

                        // درجة النعومة (للصور الرمادية فقط): المحفوظة، أو يختارها المستخدم (أول مرة أو بطلبه)
                        int level = image.IsColor ? 0 : await Dispatcher.InvokeAsync(() => ChooseSmoothingLevel(image.Preview, w, h));
                        IosbConverter.Log($"درجة النعومة: {level}");

                        // اتجاه الصورة حسب موقع السن: المحفوظ، أو يضبطه المستخدم (أول مرة لهذا الموقع أو بطلبه)
                        var orientation = await Dispatcher.InvokeAsync(() => ChooseOrientation(image.Preview, w, h));
                        IosbConverter.Log($"الاتجاه ({_locationKey ?? "بدون سن"}): {orientation}");

                        png = await Task.Run(() => CaptureImage.SaveTempPng(image, level, orientation, _displayName));
                        IosbConverter.Log("تم التحويل: " + png);
                    }
                }
                catch
                {
                    Interlocked.Exchange(ref _done, 0); // نسمح بصورة أخرى
                    throw;
                }

                await Dispatcher.InvokeAsync(() =>
                {
                    if (!IsVisible)
                    {
                        IosbConverter.DeleteTemp(png); // أُغلقت النافذة أثناء التحويل
                        return;
                    }
                    ResultPng = png;
                    SourceFile = path;
                    StopWatching();
                    DialogResult = true;
                });
            }
            catch (OperationCanceledException)
            {
                // أُغلقت النافذة
            }
            catch (Exception ex)
            {
                _failed.TryAdd(path, 0);
                IosbConverter.Log($"فشل تحويل {path}: {ex}");
                Dispatcher.Invoke(() => StatusText.Text =
                    "⚠️ تعذر تحويل الصورة: " + ex.GetBaseException().Message + "\nما زال البرنامج ينتظر صورة جديدة...");
            }
            finally
            {
                _inProgress.TryRemove(path, out _);
            }
        }

        /// <summary>
        /// الدرجة المحفوظة، وإلا (أول مرة أو بطلب المستخدم) نافذة مقارنة الدرجات على هذه الصورة
        /// </summary>
        private int ChooseSmoothingLevel(ushort[] pixels, int w, int h)
        {
            int? saved = SmoothingSettings.Level;
            if (saved != null && !_askSmoothing) return saved.Value;

            StatusText.Text = "🎚️ اختر درجة النعومة المناسبة...";
            var chooser = new SmoothingChooserWindow(pixels, w, h, saved) { Owner = this };
            if (chooser.ShowDialog() == true && chooser.SelectedLevel >= 0)
            {
                _askSmoothing = false;
                UpdateSmoothingText();
                return chooser.SelectedLevel;
            }
            // أُغلقت النافذة بدون حفظ: نستخدم الدرجة الحالية ونسأل مرة أخرى في الالتقاط القادم
            return saved ?? SmoothingSettings.FallbackLevel;
        }

        private ImageOrientation ChooseOrientation(ushort[] pixels, int w, int h)
        {
            if (_locationKey == null) return ImageOrientation.Identity; // بدون سن (بانوراما...)
            var saved = OrientationSettings.Get(_locationKey);
            if (saved != null && !_askOrientation) return saved.Value;

            StatusText.Text = "🔄 اضبط اتجاه الصورة لهذا الموقع...";
            var chooser = new OrientationChooserWindow(pixels, w, h, _locationKey, saved) { Owner = this };
            if (chooser.ShowDialog() == true)
            {
                _askOrientation = false;
                UpdateOrientationText();
                return chooser.Orientation;
            }
            return saved ?? ImageOrientation.Identity;
        }

        private void UpdateOrientationText()
        {
            if (_locationKey == null)
            {
                OrientationText.Text = "بدون (لم يُحدد سن)";
                OrientationButton.IsEnabled = false;
                return;
            }
            var saved = OrientationSettings.Get(_locationKey);
            OrientationText.Text = _askOrientation || saved == null
                ? "ستضبطه عند وصول الصورة (أول مرة لهذا الموقع)"
                : DescribeOrientation(saved.Value);
            OrientationText.ToolTip = OrientationSettings.LocationName(_locationKey);
        }

        private static string DescribeOrientation(ImageOrientation o)
        {
            if (o == ImageOrientation.Identity) return "بدون تغيير (محفوظ)";
            var parts = new List<string>();
            if (o.Flip) parts.Add("عكس أفقي");
            if (o.Rotation != 0) parts.Add($"تدوير {o.Rotation}°");
            return string.Join(" + ", parts) + " (محفوظ)";
        }

        private void ChangeOrientation_Click(object sender, RoutedEventArgs e)
        {
            _askOrientation = true;
            UpdateOrientationText();
        }

        private void UpdateSmoothingText()
        {
            int? level = SmoothingSettings.Level;
            SmoothingText.Text = _askSmoothing || level == null
                ? "ستختار درجة النعومة عند وصول الصورة"
                : $"{level} - {IosbConverter.SmoothingNames[level.Value]}";
        }

        private void ChangeSmoothing_Click(object sender, RoutedEventArgs e)
        {
            _askSmoothing = true;
            UpdateSmoothingText();
        }

        /// <summary>
        /// بعد اكتمال صورة عادية: ننتظر مهلة قصيرة فإن ظهر ملف .iosb جديد (أو أُخذت صورة أخرى) نعيد false
        /// ونتجاهل هذه الصورة؛ وإن لم يظهر نعيد true ونأخذها (برنامج سنسور يحفظ صوراً عادية فقط)
        /// </summary>
        private async Task<bool> WaitForNoIosb(string imagePath)
        {
            var until = DateTime.Now + IosbPriorityWait;
            bool announced = false;
            while (DateTime.Now < until)
            {
                if (_iosbSeen == 1 || _done == 1) return false;
                // فحص مباشر (احتياطاً إن تأخر حدث المراقبة)
                if (SafeEnumerate(_folder).Any(f => CaptureImage.KindOf(f) == CaptureImage.Kind.Iosb &&
                                                    !_existing.ContainsKey(f) && !_failed.ContainsKey(f)))
                    return false;
                if (!announced)
                {
                    announced = true;
                    Dispatcher.Invoke(() => StatusText.Text = "🔎 وصلت صورة عادية، جارٍ التأكد من عدم وجود ملف السنسور الأصلي (.iosb)...");
                    IosbConverter.Log($"انتظار .iosb قبل أخذ الصورة العادية: {imagePath}");
                }
                await Task.Delay(250, _cts.Token);
            }
            return _iosbSeen == 0 && _done == 0;
        }

        /// <summary>
        /// وصل ملف صورة من نوع غير المختار: لا نأخذه، وإن لم يصل النوع المختار خلال مهلة قصيرة
        /// ننبّه المستخدم (قد يكون اختار نوعاً لا يحفظه برنامج السنسور).
        /// المهلة تتجنب التنبيه الخاطئ عند وصول المصغرة قبل ملف .iosb.
        /// </summary>
        private void NoteOtherFormat(string path)
        {
            if (!_otherFormat.TryAdd(path, 0)) return;
            string ext = Path.GetExtension(path).ToLowerInvariant();
            IosbConverter.Log($"تجاهل ({ext} ليس النوع المختار: {_format.Label}): {path}");
            _ = Task.Run(async () =>
            {
                try { await Task.Delay(IosbPriorityWait, _cts.Token); } catch { return; }
                if (_done == 1 || !_inProgress.IsEmpty) return; // وصل النوع المختار
                await Dispatcher.InvokeAsync(() =>
                {
                    if (_done == 1 || !IsVisible) return;
                    StatusText.Text = $"⚠️ وصل ملف {ext} لكنه ليس النوع المختار ({_format.ExtensionsText}).\n" +
                                      "إن كان برنامج السنسور يحفظ هذا النوع فغيّر \"نوع الملف المنتظر\" أو اختر \"تلقائي\".";
                });
            });
        }

        private void FormatCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_initializingFormat || FormatCombo.SelectedItem is not CaptureImage.CaptureFormat f) return;
            _format = f;
            CaptureImage.SelectedFormat = f;
            IosbConverter.Log("نوع الملف المنتظر: " + f.Label);
            _otherFormat.Clear();
            if (_done == 0 && _inProgress.IsEmpty && Directory.Exists(_folder))
                StatusText.Text = "التقط الصورة الآن ببرنامج السنسور، وستُضاف تلقائياً إلى ملف المريض.";
        }

        private void ChangeFolder_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFolderDialog
            {
                Title = Localization.Loc.T("اختر مجلد صور السنسور"),
                InitialDirectory = Directory.Exists(_folder) ? _folder : @"C:\"
            };
            if (dialog.ShowDialog(this) != true) return;
            _folder = dialog.FolderName;
            SensorSettings.Folder = _folder;
            StartWatching();
        }

        private void Cancel_Click(object sender, RoutedEventArgs e)
        {
            IosbConverter.Log("أُلغي الانتظار من المستخدم");
            StopWatching();
            DialogResult = false;
        }
    }
}
