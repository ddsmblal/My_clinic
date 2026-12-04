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
using System.Windows.Threading;

namespace My_clinic
{
    /// <summary>
    /// عارض صور الأشعة: تكبير بعجلة الفأرة، سحب، تدوير، سطوع/تباين، عكس الألوان، والتنقل بين صور المريض.
    /// التعديلات للعرض فقط ولا تغيّر الملف الأصلي.
    /// </summary>
    public partial class XrayViewerWindow : Window
    {
        public sealed class ViewerItem
        {
            public PatientFile File { get; init; } = null!;
            public string Path { get; init; } = "";
            public BitmapSource? Thumb { get; init; }
            public string Caption { get; init; } = "";
        }

        private readonly List<ViewerItem> _items;
        private BitmapSource? _original;     // الصورة الأصلية بصيغة Bgra32
        private byte[]? _originalPixels;
        private byte[]? _smoothedPixels;     // بعد النعومة (أساس السطوع/التباين)
        private int _smoothToken;
        private bool _inverted;
        private bool _flipped; // قلب أفقي للعرض
        private Point? _dragStart;
        private Vector _dragOrigin;
        private readonly DispatcherTimer _adjustTimer;

        public XrayViewerWindow(IEnumerable<PatientFile> files, int startFileId, string patientName)
        {
            InitializeComponent();
            Title = $"🖼 صور الأشعة - {patientName}";

            _items = files
                .Select(f => new { File = f, Path = PatientFilesManager.ResolvePath(f) })
                .Where(x => PatientFilesManager.IsImage(x.Path) && File.Exists(x.Path))
                .Select(x => new ViewerItem
                {
                    File = x.File,
                    Path = x.Path,
                    Thumb = LoadBitmap(x.Path, 140),
                    Caption = Describe(x.File, shortForm: true)
                })
                .ToList();

            _adjustTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
            _adjustTimer.Tick += (_, __) => { _adjustTimer.Stop(); ApplyAdjustments(); };

            ThumbsList.ItemsSource = _items;
            int start = Math.Max(0, _items.FindIndex(i => i.File.Id == startFileId));
            if (_items.Count > 0)
                ThumbsList.SelectedIndex = start;
            else
                ShowMessage("لا توجد صور لعرضها");

            KeyDown += Window_KeyDown;
        }

        public static string Describe(PatientFile f, bool shortForm)
        {
            string type = string.IsNullOrWhiteSpace(f.FileType) ? "صورة" : f.FileType!;
            string tooth = string.IsNullOrWhiteSpace(f.Tooth) ? "" : $"السن {f.Tooth}";
            string date = f.UploadDate.ToString("yyyy/MM/dd", System.Globalization.CultureInfo.InvariantCulture);
            if (shortForm)
                return string.Join(" • ", new[] { tooth.Length > 0 ? tooth : type, date });
            return string.Join("   |   ", new[] { $"🖼 {type}", tooth.Length > 0 ? $"🦷 {tooth}" : null, $"📅 {date}", $"📄 {f.FileName}" }
                .Where(s => !string.IsNullOrEmpty(s)));
        }

        /// <summary>سبب آخر فشل في تحميل صورة (مثل ضغط DICOM غير مدعوم)</summary>
        public static string? LastLoadError { get; private set; }

        /// <summary>تحميل صورة بدون قفل الملف (OnLoad)، مع تصغير اختياري للمصغرات. DICOM بالقارئ الداخلي</summary>
        public static BitmapSource? LoadBitmap(string path, int decodeWidth = 0)
        {
            LastLoadError = null;
            if (DicomReader.IsDicomPath(path)) return LoadDicom(path, decodeWidth);
            try
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.UriSource = new Uri(path, UriKind.Absolute);
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                if (decodeWidth > 0) bmp.DecodePixelWidth = decodeWidth;
                bmp.EndInit();
                bmp.Freeze();
                return bmp;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>DICOM: القارئ الداخلي، مع تصغير اختياري (نسخة مستقلة لا تحتفظ بالصورة الكاملة)</summary>
        private static BitmapSource? LoadDicom(string path, int decodeWidth)
        {
            try
            {
                BitmapSource bmp = DicomReader.Read(path);
                if (decodeWidth > 0 && bmp.PixelWidth > decodeWidth)
                {
                    double k = (double)decodeWidth / bmp.PixelWidth;
                    var scaled = new TransformedBitmap(bmp, new ScaleTransform(k, k));
                    var conv = new FormatConvertedBitmap(scaled, PixelFormats.Bgra32, null, 0);
                    var px = new byte[conv.PixelWidth * conv.PixelHeight * 4];
                    conv.CopyPixels(px, conv.PixelWidth * 4, 0);
                    bmp = BitmapSource.Create(conv.PixelWidth, conv.PixelHeight, 96, 96, PixelFormats.Bgra32, null, px, conv.PixelWidth * 4);
                    bmp.Freeze();
                }
                return bmp;
            }
            catch (Exception ex)
            {
                LastLoadError = ex.GetBaseException().Message;
                return null;
            }
        }

        private void ShowMessage(string text)
        {
            MainImage.Source = null;
            NoImageText.Text = text;
            NoImageText.Visibility = Visibility.Visible;
        }

        private void ThumbsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (ThumbsList.SelectedItem is not ViewerItem item) return;
            ThumbsList.ScrollIntoView(item);
            InfoText.Text = $"{ThumbsList.SelectedIndex + 1} / {_items.Count}     {Describe(item.File, shortForm: false)}";

            var bmp = LoadBitmap(item.Path);
            if (bmp == null)
            {
                _original = null;
                _originalPixels = null;
                ShowMessage("تعذر فتح الصورة\n" + item.Path + (LastLoadError != null ? "\n\n" + LastLoadError : ""));
                return;
            }

            NoImageText.Visibility = Visibility.Collapsed;
            var conv = new FormatConvertedBitmap(bmp, PixelFormats.Bgra32, null, 0);
            _originalPixels = new byte[conv.PixelWidth * conv.PixelHeight * 4];
            conv.CopyPixels(_originalPixels, conv.PixelWidth * 4, 0);
            _original = conv;
            _smoothedPixels = _originalPixels;
            ResetView(keepAdjustments: false);
            if (SmoothSlider.Value > 0) ApplySmoothing();
        }

        #region التكبير والسحب والتدوير

        private void ResetView(bool keepAdjustments)
        {
            _flipped = false;
            ImgScale.ScaleX = ImgScale.ScaleY = 1;
            ImgRotate.Angle = 0;
            ImgTranslate.X = ImgTranslate.Y = 0;
            if (!keepAdjustments)
            {
                _inverted = false;
                SmoothSlider.ValueChanged -= Smooth_Changed;
                SmoothSlider.Value = 0;
                SmoothSlider.ValueChanged += Smooth_Changed;
                _smoothedPixels = _originalPixels;
                BrightnessSlider.ValueChanged -= Adjust_Changed;
                ContrastSlider.ValueChanged -= Adjust_Changed;
                BrightnessSlider.Value = 0;
                ContrastSlider.Value = 0;
                BrightnessSlider.ValueChanged += Adjust_Changed;
                ContrastSlider.ValueChanged += Adjust_Changed;
            }
            ApplyAdjustments();
        }

        private void Zoom(double factor)
        {
            double s = Math.Clamp(ImgScale.ScaleY * factor, 0.2, 20);
            ImgScale.ScaleY = s;
            ImgScale.ScaleX = _flipped ? -s : s;
        }

        private void Viewport_MouseWheel(object sender, MouseWheelEventArgs e) => Zoom(e.Delta > 0 ? 1.15 : 1 / 1.15);
        private void ZoomIn_Click(object sender, RoutedEventArgs e) => Zoom(1.25);
        private void ZoomOut_Click(object sender, RoutedEventArgs e) => Zoom(1 / 1.25);
        private void FlipH_Click(object sender, RoutedEventArgs e)
        {
            _flipped = !_flipped;
            ImgScale.ScaleX = _flipped ? -ImgScale.ScaleY : ImgScale.ScaleY;
        }

        private void Fit_Click(object sender, RoutedEventArgs e)
        {
            ImgScale.ScaleY = 1;
            ImgScale.ScaleX = _flipped ? -1 : 1;
            ImgTranslate.X = ImgTranslate.Y = 0;
        }
        private void Rotate_Click(object sender, RoutedEventArgs e) => ImgRotate.Angle = (ImgRotate.Angle + 90) % 360;
        private void Reset_Click(object sender, RoutedEventArgs e) => ResetView(keepAdjustments: false);

        private void Viewport_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ClickCount == 2) { Fit_Click(sender, e); return; }
            _dragStart = e.GetPosition(Viewport);
            _dragOrigin = new Vector(ImgTranslate.X, ImgTranslate.Y);
            Viewport.CaptureMouse();
        }

        private void Viewport_MouseMove(object sender, MouseEventArgs e)
        {
            if (_dragStart is not Point start || e.LeftButton != MouseButtonState.Pressed) return;
            Vector d = e.GetPosition(Viewport) - start;
            ImgTranslate.X = _dragOrigin.X + d.X;
            ImgTranslate.Y = _dragOrigin.Y + d.Y;
        }

        private void Viewport_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            _dragStart = null;
            Viewport.ReleaseMouseCapture();
        }

        #endregion

        #region السطوع والتباين وعكس الألوان (للعرض فقط)

        private void Adjust_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            _adjustTimer.Stop();
            _adjustTimer.Start();
        }

        private void Smooth_Changed(object sender, RoutedPropertyChangedEventArgs<double> e) => ApplySmoothing();

        /// <summary>
        /// نعومة بنفس مرشح التحويل من السنسور (يحافظ على الحواف)، في الخلفية حتى لا تتجمد النافذة
        /// </summary>
        private async void ApplySmoothing()
        {
            if (_original == null || _originalPixels == null) return;
            int level = (int)SmoothSlider.Value;
            int token = ++_smoothToken;
            if (level == 0)
            {
                _smoothedPixels = _originalPixels;
                ApplyAdjustments();
                return;
            }

            byte[] src = _originalPixels;
            int w = _original.PixelWidth, h = _original.PixelHeight;
            Cursor = Cursors.Wait;
            try
            {
                byte[] result = await System.Threading.Tasks.Task.Run(() => SmoothBgra(src, w, h, level));
                if (token != _smoothToken || !ReferenceEquals(src, _originalPixels)) return; // تغيّرت الصورة أو المستوى
                _smoothedPixels = result;
                ApplyAdjustments();
            }
            finally
            {
                if (token == _smoothToken) Cursor = null;
            }
        }

        /// <summary>تطبيق المرشح على كل قناة لون (قناة واحدة للصور الرمادية)</summary>
        private static byte[] SmoothBgra(byte[] bgra, int w, int h, int level)
        {
            int n = w * h;
            bool gray = true;
            for (int i = 0; i < bgra.Length && gray; i += 4 * 97)
                gray = bgra[i] == bgra[i + 1] && bgra[i + 1] == bgra[i + 2];

            var result = (byte[])bgra.Clone();
            int channels = gray ? 1 : 3;
            for (int ch = 0; ch < channels; ch++)
            {
                var plane = new ushort[n];
                for (int i = 0; i < n; i++) plane[i] = (ushort)(bgra[i * 4 + ch] * 257);
                var smooth = IosbConverter.Smooth(plane, w, h, level);
                for (int i = 0; i < n; i++)
                {
                    byte v = (byte)(smooth[i] / 257);
                    if (gray) { result[i * 4] = result[i * 4 + 1] = result[i * 4 + 2] = v; }
                    else result[i * 4 + ch] = v;
                }
            }
            return result;
        }

        private void Invert_Click(object sender, RoutedEventArgs e)
        {
            _inverted = !_inverted;
            ApplyAdjustments();
        }

        private void ApplyAdjustments()
        {
            if (_original == null || _originalPixels == null) return;
            byte[] basePixels = _smoothedPixels ?? _originalPixels;

            double brightness = BrightnessSlider.Value * 1.28;              // -128..128
            double c = ContrastSlider.Value;                                // -100..100
            double contrast = c >= 0 ? 1 + c / 33.0 : 1 + c / 100.0;        // 0..4

            if (brightness == 0 && c == 0 && !_inverted && ReferenceEquals(basePixels, _originalPixels))
            {
                MainImage.Source = _original;
                return;
            }

            var lut = new byte[256];
            for (int i = 0; i < 256; i++)
            {
                double v = (i - 128) * contrast + 128 + brightness;
                if (_inverted) v = 255 - v;
                lut[i] = (byte)Math.Clamp((int)Math.Round(v), 0, 255);
            }

            var px = (byte[])basePixels.Clone();
            for (int i = 0; i < px.Length; i += 4)
            {
                px[i] = lut[px[i]];
                px[i + 1] = lut[px[i + 1]];
                px[i + 2] = lut[px[i + 2]];
            }
            var result = BitmapSource.Create(_original.PixelWidth, _original.PixelHeight, _original.DpiX, _original.DpiY,
                PixelFormats.Bgra32, null, px, _original.PixelWidth * 4);
            result.Freeze();
            MainImage.Source = result;
        }

        #endregion

        private void Prev_Click(object sender, RoutedEventArgs e)
        {
            if (_items.Count > 0) ThumbsList.SelectedIndex = (ThumbsList.SelectedIndex - 1 + _items.Count) % _items.Count;
        }

        private void Next_Click(object sender, RoutedEventArgs e)
        {
            if (_items.Count > 0) ThumbsList.SelectedIndex = (ThumbsList.SelectedIndex + 1) % _items.Count;
        }

        private void OpenExternal_Click(object sender, RoutedEventArgs e)
        {
            if (ThumbsList.SelectedItem is not ViewerItem item) return;
            try
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo { FileName = item.Path, UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show("تعذر فتح الملف: " + ex.Message);
            }
        }

        private void Window_KeyDown(object sender, KeyEventArgs e)
        {
            switch (e.Key)
            {
                case Key.Left: Next_Click(sender, e); e.Handled = true; break;   // الواجهة من اليمين لليسار
                case Key.Right: Prev_Click(sender, e); e.Handled = true; break;
                case Key.Add: case Key.OemPlus: Zoom(1.25); break;
                case Key.Subtract: case Key.OemMinus: Zoom(1 / 1.25); break;
                case Key.Escape: Close(); break;
            }
        }
    }
}
