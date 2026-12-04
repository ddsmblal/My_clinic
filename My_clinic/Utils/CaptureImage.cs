using System;
using System.IO;
using System.Linq;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace My_clinic.Utils
{
    /// <summary>
    /// الملفات التي تقبلها نافذة انتظار الالتقاط من مجلد السنسور:
    /// - Iosb: صيغة السنسور المضغوطة (zstd) ← فك وتحويل.
    /// - Image: كل صيغ الصور المعروفة التي يقرؤها Windows ← نعومة (للرمادية) واتجاه حسب موقع السن.
    /// - Raw: DICOM ← يُؤخذ كما هو بدون تحويل (يُفتح بالبرنامج الافتراضي).
    /// </summary>
    public static class CaptureImage
    {
        public enum Kind { None, Iosb, Image, Raw }

        public static readonly string[] ImageExtensions =
        {
            ".jpg", ".jpeg", ".jpe", ".jfif", ".png", ".bmp", ".dib", ".gif",
            ".tif", ".tiff", ".webp", ".wdp", ".jxr", ".hdp", ".ico"
        };

        public static readonly string[] RawExtensions = { ".dcm", ".dicom" };

        public static Kind KindOf(string path)
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext == ".iosb") return Kind.Iosb;
            if (ImageExtensions.Contains(ext)) return Kind.Image;
            if (RawExtensions.Contains(ext)) return Kind.Raw;
            return Kind.None;
        }

        public static bool IsCandidate(string path) => KindOf(path) != Kind.None;

        /// <summary>
        /// نوع الملف الذي تنتظره نافذة الالتقاط. "auto" = كل الأنواع مع الأولوية لـ .iosb (الافتراضي).
        /// يُحفظ في C:\ProgramData\MyClinic\capture_format.txt
        /// </summary>
        public sealed record CaptureFormat(string Key, string Label, string[] Extensions)
        {
            public bool IsAuto => Key == "auto";
            public bool Matches(string path) => IsAuto ? IsCandidate(path)
                : Extensions.Contains(Path.GetExtension(path).ToLowerInvariant());
            public string ExtensionsText => IsAuto ? "" : string.Join(" ", Extensions);
        }

        public static readonly CaptureFormat[] Formats =
        {
            new("auto",  "تلقائي - الأولوية لـ .iosb", Array.Empty<string>()),
            new("iosb",  ".iosb فقط (ملف السنسور الأصلي)", new[] { ".iosb" }),
            new("jpg",   "JPG فقط", new[] { ".jpg", ".jpeg", ".jpe", ".jfif" }),
            new("png",   "PNG فقط", new[] { ".png" }),
            new("bmp",   "BMP فقط", new[] { ".bmp", ".dib" }),
            new("tiff",  "TIFF فقط", new[] { ".tif", ".tiff" }),
            new("dicom", "DICOM فقط", new[] { ".dcm", ".dicom" }),
        };

        private static string FormatFile => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "MyClinic", "capture_format.txt");

        public static CaptureFormat SelectedFormat
        {
            get
            {
                try
                {
                    if (File.Exists(FormatFile))
                    {
                        string key = File.ReadAllText(FormatFile).Trim();
                        var f = Formats.FirstOrDefault(x => x.Key == key);
                        if (f != null) return f;
                    }
                }
                catch { }
                return Formats[0];
            }
            set
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(FormatFile)!);
                    File.WriteAllText(FormatFile, value.Key);
                }
                catch { }
            }
        }

        /// <summary>صورة مفكوكة: رمادية (16 بت) أو ملونة (BGRA)، مع نسخة رمادية للمعاينة</summary>
        public sealed class Decoded
        {
            public int Width { get; init; }
            public int Height { get; init; }
            /// <summary>للصور الرمادية (أشعة)</summary>
            public ushort[]? Gray { get; init; }
            /// <summary>للصور الملونة (كاميرا داخل الفم مثلاً) بصيغة BGRA</summary>
            public uint[]? Color { get; init; }
            /// <summary>نسخة رمادية لنوافذ الاختيار (النعومة/الاتجاه)</summary>
            public ushort[] Preview { get; init; } = Array.Empty<ushort>();
            public bool IsColor => Color != null;
        }

        /// <summary>
        /// فك صورة من الذاكرة؛ null إن لم تكتمل أو لم تكن صورة صالحة.
        /// </summary>
        public static Decoded? TryDecode(byte[] bytes)
        {
            try
            {
                using var ms = new MemoryStream(bytes, writable: false);
                var decoder = BitmapDecoder.Create(ms, BitmapCreateOptions.IgnoreColorProfile | BitmapCreateOptions.PreservePixelFormat,
                    BitmapCacheOption.OnLoad);
                BitmapSource frame = decoder.Frames[0];
                int w = frame.PixelWidth, h = frame.PixelHeight;
                if (w <= 0 || h <= 0) return null;

                // رمادية؟ (صيغة رمادية، أو ألوان متساوية R=G=B)
                var bgra = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
                var color = new uint[w * h];
                bgra.CopyPixels(color, w * 4, 0);

                bool gray = frame.Format == PixelFormats.Gray16 || frame.Format == PixelFormats.Gray8 ||
                            frame.Format == PixelFormats.Gray4 || frame.Format == PixelFormats.Gray2 ||
                            frame.Format == PixelFormats.Gray32Float || IsGray(color);

                var g16 = new FormatConvertedBitmap(frame, PixelFormats.Gray16, null, 0);
                var grayPixels = new ushort[w * h];
                g16.CopyPixels(grayPixels, w * 2, 0);

                return gray
                    ? new Decoded { Width = w, Height = h, Gray = grayPixels, Preview = grayPixels }
                    : new Decoded { Width = w, Height = h, Color = color, Preview = grayPixels };
            }
            catch
            {
                return null; // ملف غير مكتمل أو تالف
            }
        }

        private static bool IsGray(uint[] bgra)
        {
            int step = Math.Max(1, bgra.Length / 5000);
            for (int i = 0; i < bgra.Length; i += step)
            {
                uint p = bgra[i];
                byte b = (byte)p, g = (byte)(p >> 8), r = (byte)(p >> 16);
                if (Math.Abs(r - g) > 3 || Math.Abs(g - b) > 3) return false;
            }
            return true;
        }

        /// <summary>
        /// حفظ صورة الالتقاط في PNG مؤقت: الرمادية بالنعومة والاتجاه، والملونة بالاتجاه فقط
        /// </summary>
        public static string SaveTempPng(Decoded image, int smoothing, ImageOrientation orientation, string displayName)
        {
            if (image.Gray != null)
                return IosbConverter.SaveTempPng(image.Gray, image.Width, image.Height, smoothing, displayName, orientation);

            var (px, w, h) = orientation.Apply(image.Color!, image.Width, image.Height);
            string png = TempPath(displayName, ".png");
            var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4);
            bmp.Freeze();
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bmp));
            Directory.CreateDirectory(Path.GetDirectoryName(png)!);
            using var fs = File.Create(png);
            encoder.Save(fs);
            return png;
        }

        /// <summary>DICOM وغيره: نسخ الملف كما هو إلى مجلد مؤقت باسم مقروء</summary>
        public static string SaveTempRaw(byte[] bytes, string sourcePath, string displayName)
        {
            string path = TempPath(displayName, Path.GetExtension(sourcePath));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, bytes);
            return path;
        }

        private static string TempPath(string displayName, string ext)
        {
            string dir = Path.Combine(Path.GetTempPath(), "MyClinicSensor", Guid.NewGuid().ToString("N"));
            string safe = string.Concat(displayName.Split(Path.GetInvalidFileNameChars())).Trim();
            if (safe.Length == 0) safe = "sensor";
            return Path.Combine(dir, safe + ext);
        }
    }
}
