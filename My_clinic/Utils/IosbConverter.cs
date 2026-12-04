using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace My_clinic.Utils
{
    /// <summary>
    /// تحويل صور السنسور (.iosb) إلى PNG.
    /// الملف = بيانات مضغوطة بـ zstd، وبعد فك الضغط:
    ///   0x2C  float  العرض (1800)
    ///   0x30  float  الارتفاع (1300)
    ///   0x94  uint32 حجم الصورة بالبايت (العرض × الارتفاع × 2)
    ///   0x98  بداية الصورة المعالجة: 16 بت لكل بكسل (little-endian)، والزوايا المقطوعة للسنسور = 0
    ///   بعدها صورة ثانية خام (بدون معالجة) ثم بيانات وصفية صغيرة — لا نستخدمهما.
    /// </summary>
    public static class IosbConverter
    {
        private const int WidthOffset = 0x2C;
        private const int HeightOffset = 0x30;
        private const int PlaneSizeOffset = 0x94;
        private const int PixelsOffset = 0x98;

        #region zstd (libzstd.dll بجانب البرنامج)

        [DllImport("libzstd.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern ulong ZSTD_getFrameContentSize(byte[] src, UIntPtr srcSize);

        [DllImport("libzstd.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern UIntPtr ZSTD_decompress(byte[] dst, UIntPtr dstCapacity, byte[] src, UIntPtr compressedSize);

        [DllImport("libzstd.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern uint ZSTD_isError(UIntPtr code);

        [DllImport("libzstd.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr ZSTD_getErrorName(UIntPtr code);

        private const ulong ContentSizeUnknown = ulong.MaxValue;
        private const ulong ContentSizeError = ulong.MaxValue - 1;

        private static byte[] Decompress(byte[] compressed)
        {
            ulong size = ZSTD_getFrameContentSize(compressed, (UIntPtr)compressed.Length);
            if (size == ContentSizeError)
                throw new InvalidDataException("الملف ليس بصيغة zstd صحيحة.");
            // حجم غير مسجل في الملف: نحجز مساحة كافية لصورة سنسور (حتى 64 ميغابايت)
            if (size == ContentSizeUnknown || size > 256UL * 1024 * 1024)
                size = 64UL * 1024 * 1024;

            var output = new byte[size];
            UIntPtr result = ZSTD_decompress(output, (UIntPtr)output.Length, compressed, (UIntPtr)compressed.Length);
            if (ZSTD_isError(result) != 0)
                throw new InvalidDataException("فشل فك الضغط: " + Marshal.PtrToStringAnsi(ZSTD_getErrorName(result)));

            int actual = (int)result;
            if (actual == output.Length) return output;
            Array.Resize(ref output, actual);
            return output;
        }

        #endregion

        /// <summary>هل الملف بصيغة zstd (أول 4 بايت 28 B5 2F FD)؟</summary>
        public static bool IsZstd(string path)
        {
            try
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                var magic = new byte[4];
                return fs.Read(magic, 0, 4) == 4 && magic[0] == 0x28 && magic[1] == 0xB5 && magic[2] == 0x2F && magic[3] == 0xFD;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// تحويل ملف .iosb إلى PNG بتدرج رمادي 16 بت (مع تحسين التباين تلقائياً).
        /// يمكن استدعاؤها من خيط خلفي.
        /// </summary>
        public static void ConvertToPng(string iosbPath, string pngPath)
        {
            ConvertBytesToPng(ReadShared(iosbPath), pngPath);
        }

        /// <summary>قراءة الملف كاملاً مع السماح للسنسور بالكتابة/الحذف أثناء القراءة</summary>
        public static byte[] ReadShared(string path)
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var bytes = new byte[fs.Length];
            fs.ReadExactly(bytes);
            return bytes;
        }

        /// <summary>
        /// هل البيانات ملف zstd مكتمل؟ (فك الضغط ينجح) - لمعرفة انتهاء السنسور من الكتابة
        /// </summary>
        public static bool IsCompleteZstd(byte[] compressed)
        {
            if (compressed.Length < 8 || compressed[0] != 0x28 || compressed[1] != 0xB5 || compressed[2] != 0x2F || compressed[3] != 0xFD)
                return false;
            try
            {
                Decompress(compressed);
                return true;
            }
            catch (InvalidDataException)
            {
                return false;
            }
        }

        /// <summary>التحويل من بيانات الملف في الذاكرة (لقطة أُخذت قبل أن ينقل السنسور الملف)</summary>
        /// <param name="tooth">السن (لتطبيق اتجاه الصورة المحفوظ لموقعه)، أو null</param>
        public static void ConvertBytesToPng(byte[] compressed, string pngPath, int? tooth = null)
        {
            var (pixels, width, height) = Decode(compressed);
            int level = SmoothingSettings.Level ?? SmoothingSettings.FallbackLevel;
            var orientation = OrientationSettings.Get(OrientationSettings.LocationKey(tooth)) ?? ImageOrientation.Identity;
            var (op, ow, oh) = orientation.Apply(Smooth(pixels, width, height, level), width, height);
            SavePng16(op, ow, oh, pngPath);
        }

        /// <summary>
        /// فك الضغط واستخراج الصورة المعالجة (16 بت) مع تحسين التباين — بدون نعومة
        /// </summary>
        public static (ushort[] Pixels, int Width, int Height) Decode(byte[] compressed)
        {
            byte[] data = Decompress(compressed);
            if (data.Length < PixelsOffset + 4)
                throw new InvalidDataException("ملف السنسور قصير جداً.");

            int width = (int)BitConverter.ToSingle(data, WidthOffset);
            int height = (int)BitConverter.ToSingle(data, HeightOffset);
            uint planeBytes = BitConverter.ToUInt32(data, PlaneSizeOffset);

            if (width <= 0 || height <= 0 || width > 10000 || height > 10000 ||
                planeBytes != (uint)(width * height * 2) || data.Length < PixelsOffset + planeBytes)
                throw new InvalidDataException(
                    $"بنية ملف السنسور غير متوقعة (العرض {width}، الارتفاع {height}، حجم الصورة {planeBytes}، حجم البيانات {data.Length}).");

            int count = width * height;
            var pixels = new ushort[count];
            Buffer.BlockCopy(data, PixelsOffset, pixels, 0, (int)planeBytes);

            // تحسين التباين: مد القيم بين 0.5% و99.5% (بدون الزوايا السوداء = 0) على كامل مدى 16 بت
            var sample = pixels.Where((v, i) => v != 0 && i % 37 == 0).OrderBy(v => v).ToArray();
            if (sample.Length > 100)
            {
                double lo = sample[sample.Length / 200];
                double hi = sample[sample.Length - 1 - sample.Length / 200];
                double scale = hi > lo ? 65535.0 / (hi - lo) : 1;
                for (int i = 0; i < count; i++)
                {
                    ushort v = pixels[i];
                    if (v == 0) continue; // الزوايا المقطوعة تبقى سوداء
                    double s = (v - lo) * scale;
                    pixels[i] = (ushort)(s < 1 ? 1 : s > 65535 ? 65535 : s);
                }
            }

            return (pixels, width, height);
        }

        /// <summary>حفظ صورة رمادية 16 بت بصيغة PNG</summary>
        public static void SavePng16(ushort[] pixels, int width, int height, string pngPath)
        {
            var bmp = BitmapSource.Create(width, height, 96, 96, PixelFormats.Gray16, null, pixels, width * 2);
            bmp.Freeze();
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bmp));
            Directory.CreateDirectory(Path.GetDirectoryName(pngPath)!);
            using var outFs = File.Create(pngPath);
            encoder.Save(outFs);
        }

        /// <summary>أعلى درجة نعومة</summary>
        public const int MaxSmoothing = 5;

        public static readonly string[] SmoothingNames =
            { "بدون", "خفيفة", "متوسطة", "قوية", "قوية جداً", "قصوى" };

        /// <summary>
        /// مرشح ثنائي (Bilateral) بنافذة 5×5: يُنعِّم المناطق المتجانسة (الحبيبات) ولا يخلط
        /// البكسلات التي يختلف سطوعها كثيراً (حواف المينا والجذور والأقنية).
        /// البكسلات = 0 (زوايا السنسور المقطوعة) تبقى كما هي ولا تدخل في الحساب.
        /// </summary>
        public static ushort[] Smooth(ushort[] src, int width, int height, int strength)
        {
            if (strength <= 0) return src;
            strength = Math.Min(strength, MaxSmoothing);

            // 5 = تمريران: قوي جداً ثم متوسط (تنعيم أكبر مع بقاء الحواف)
            if (strength == 5)
                return Bilateral(Bilateral(src, width, height, 3.5, 16000, 5), width, height, 2.0, 8000, 3);

            // قوة التنعيم: المدى المكاني ومدى الاختلاف المسموح في السطوع (من 65535)
            double sigmaSpace = strength switch { 1 => 1.2, 2 => 2.0, 3 => 3.0, _ => 3.5 };
            double sigmaRange = strength switch { 1 => 4500, 2 => 8000, 3 => 12000, _ => 16000 };
            int radius = strength switch { 1 => 2, 2 => 3, 3 => 4, _ => 5 };
            return Bilateral(src, width, height, sigmaSpace, sigmaRange, radius);
        }

        private static ushort[] Bilateral(ushort[] src, int width, int height, double sigmaSpace, double sigmaRange, int radius)
        {

            int k = 2 * radius + 1;
            var spatial = new double[k * k];
            for (int dy = -radius; dy <= radius; dy++)
                for (int dx = -radius; dx <= radius; dx++)
                    spatial[(dy + radius) * k + dx + radius] = Math.Exp(-(dx * dx + dy * dy) / (2 * sigmaSpace * sigmaSpace));

            // جدول وزن الاختلاف في السطوع (مقسوم على 16 لتصغير الجدول)
            var rangeLut = new double[4096 + 1];
            for (int i = 0; i < rangeLut.Length; i++)
            {
                double d = i * 16.0;
                rangeLut[i] = Math.Exp(-(d * d) / (2 * sigmaRange * sigmaRange));
            }

            var dst = new ushort[src.Length];
            System.Threading.Tasks.Parallel.For(0, height, y =>
            {
                int row = y * width;
                for (int x = 0; x < width; x++)
                {
                    ushort c = src[row + x];
                    if (c == 0) { dst[row + x] = 0; continue; }

                    double sum = 0, wsum = 0;
                    for (int dy = -radius; dy <= radius; dy++)
                    {
                        int yy = y + dy;
                        if ((uint)yy >= (uint)height) continue;
                        int r2 = yy * width;
                        int si = (dy + radius) * k + radius;
                        for (int dx = -radius; dx <= radius; dx++)
                        {
                            int xx = x + dx;
                            if ((uint)xx >= (uint)width) continue;
                            ushort v = src[r2 + xx];
                            if (v == 0) continue;
                            int diff = Math.Abs(v - c) >> 4;
                            double w = spatial[si + dx] * rangeLut[diff > 4096 ? 4096 : diff];
                            sum += w * v;
                            wsum += w;
                        }
                    }
                    double result = wsum > 0 ? sum / wsum : c;
                    dst[row + x] = (ushort)(result < 1 ? 1 : result > 65535 ? 65535 : result + 0.5);
                }
            });
            return dst;
        }

        /// <summary>تحويل إلى ملف PNG مؤقت باسم مقروء (للإضافة إلى ملف المريض)</summary>
        public static string ConvertToTempPng(string iosbPath, string displayName, int? tooth = null) =>
            ConvertToTempPng(ReadShared(iosbPath), displayName, Path.GetFileNameWithoutExtension(iosbPath), tooth);

        public static string ConvertToTempPng(byte[] compressed, string displayName, string fallbackName = "sensor", int? tooth = null)
        {
            string dir = Path.Combine(Path.GetTempPath(), "MyClinicSensor", Guid.NewGuid().ToString("N"));
            string safe = string.Concat(displayName.Split(Path.GetInvalidFileNameChars())).Trim();
            if (safe.Length == 0) safe = fallbackName;
            string png = Path.Combine(dir, safe + ".png");
            ConvertBytesToPng(compressed, png, tooth);
            return png;
        }

        /// <summary>حفظ صورة مفكوكة مسبقاً بدرجة نعومة محددة في ملف PNG مؤقت</summary>
        public static string SaveTempPng(ushort[] pixels, int width, int height, int level, string displayName,
                                         ImageOrientation orientation = default)
        {
            string dir = Path.Combine(Path.GetTempPath(), "MyClinicSensor", Guid.NewGuid().ToString("N"));
            string safe = string.Concat(displayName.Split(Path.GetInvalidFileNameChars())).Trim();
            if (safe.Length == 0) safe = "sensor";
            string png = Path.Combine(dir, safe + ".png");
            var (op, ow, oh) = orientation.Apply(Smooth(pixels, width, height, level), width, height);
            SavePng16(op, ow, oh, png);
            return png;
        }

        /// <summary>
        /// سجل تشخيصي لالتقاط السنسور: المستندات\Clinic Logs\sensor.log
        /// </summary>
        public static void Log(string message)
        {
            try
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Clinic Logs");
                Directory.CreateDirectory(dir);
                File.AppendAllText(Path.Combine(dir, "sensor.log"),
                    $"{DateTime.Now:yyyy/MM/dd HH:mm:ss.fff}  {message}{Environment.NewLine}");
            }
            catch
            {
                // السجل لا يجب أن يوقف الالتقاط
            }
        }

        public static void DeleteTemp(string tempPng)
        {
            try
            {
                string? dir = Path.GetDirectoryName(tempPng);
                if (dir != null && dir.Contains("MyClinicSensor") && Directory.Exists(dir))
                    Directory.Delete(dir, recursive: true);
            }
            catch
            {
                // ملف مؤقت: لا يهم إن بقي
            }
        }
    }

    /// <summary>
    /// اتجاه الصورة: انعكاس أفقي (أولاً) ثم تدوير مع عقارب الساعة بمضاعفات 90°.
    /// هذه الثمانية تغطي كل أوضاع وضع السنسور في الفم.
    /// </summary>
    public readonly record struct ImageOrientation(int Rotation, bool Flip)
    {
        public static readonly ImageOrientation Identity = new(0, false);

        public ImageOrientation RotateRight() => this with { Rotation = (Rotation + 90) % 360 };
        public ImageOrientation RotateLeft() => this with { Rotation = (Rotation + 270) % 360 };
        /// <summary>عكس أفقي للصورة كما تُعرض: F·R(r)·F^f = R(-r)·F^(f+1)</summary>
        public ImageOrientation MirrorHorizontal() => new((360 - Rotation) % 360, !Flip);
        /// <summary>عكس عمودي = تدوير 180° بعد عكس أفقي</summary>
        public ImageOrientation MirrorVertical() => new((540 - Rotation) % 360, !Flip);

        public override string ToString() => $"{Rotation},{(Flip ? 1 : 0)}";

        public static ImageOrientation? Parse(string? text)
        {
            var parts = (text ?? "").Split(',');
            if (parts.Length == 2 && int.TryParse(parts[0], out int r) && r % 90 == 0 && parts[1] is "0" or "1")
                return new ImageOrientation(((r % 360) + 360) % 360, parts[1] == "1");
            return null;
        }

        /// <summary>تطبيق الاتجاه على بكسلات الصورة (يعيد بكسلات وأبعاداً جديدة)</summary>
        public (T[] Pixels, int Width, int Height) Apply<T>(T[] src, int w, int h)
        {
            if (this == Identity) return (src, w, h);
            bool swap = Rotation is 90 or 270;
            int nw = swap ? h : w, nh = swap ? w : h;
            var dst = new T[src.Length];
            int rot = Rotation;
            bool flip = Flip;
            System.Threading.Tasks.Parallel.For(0, h, y =>
            {
                for (int x = 0; x < w; x++)
                {
                    int fx = flip ? w - 1 - x : x;   // بعد العكس
                    int dx, dy;
                    switch (rot)
                    {
                        case 90: dx = h - 1 - y; dy = fx; break;
                        case 180: dx = w - 1 - fx; dy = h - 1 - y; break;
                        case 270: dx = y; dy = w - 1 - fx; break;
                        default: dx = fx; dy = y; break;
                    }
                    dst[dy * nw + dx] = src[y * w + x];
                }
            });
            return (dst, nw, nh);
        }
    }

    /// <summary>
    /// اتجاه صور السنسور لكل موقع في الفم (8 مواقع: الفك × الجهة × أمامي/خلفي).
    /// يختاره المستخدم أول مرة لكل موقع، ويُحفظ في C:\ProgramData\MyClinic\orientation.txt
    /// </summary>
    public static class OrientationSettings
    {
        private static string SettingsFile => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "MyClinic", "orientation.txt");

        /// <summary>مفتاح الموقع للسن (FDI): "1A" = علوي أيمن أمامي ... null إن لم يكن رقم سن</summary>
        public static string? LocationKey(int? tooth)
        {
            if (tooth is not int n || n / 10 is < 1 or > 4 || n % 10 is < 1 or > 8) return null;
            return $"{n / 10}{(n % 10 <= 3 ? "A" : "P")}";
        }

        public static string LocationName(string key)
        {
            string jaw = key[0] is '1' or '2' ? "الفك العلوي" : "الفك السفلي";
            string side = key[0] is '1' or '4' ? "اليمين" : "اليسار";
            string region = key[1] == 'A' ? "الأمامية (قواطع وناب)" : "الخلفية (ضواحك وأرحاء)";
            return $"{jaw} - {side} - الأسنان {region}";
        }

        private static Dictionary<string, ImageOrientation> Load()
        {
            var map = new Dictionary<string, ImageOrientation>();
            try
            {
                if (!File.Exists(SettingsFile)) return map;
                foreach (var line in File.ReadAllLines(SettingsFile))
                {
                    var kv = line.Split('=');
                    if (kv.Length == 2 && ImageOrientation.Parse(kv[1]) is ImageOrientation o)
                        map[kv[0].Trim()] = o;
                }
            }
            catch { }
            return map;
        }

        public static ImageOrientation? Get(string? key) =>
            key != null && Load().TryGetValue(key, out var o) ? o : null;

        public static void Set(string key, ImageOrientation orientation)
        {
            try
            {
                var map = Load();
                map[key] = orientation;
                Directory.CreateDirectory(Path.GetDirectoryName(SettingsFile)!);
                File.WriteAllLines(SettingsFile, map.Select(kv => $"{kv.Key}={kv.Value}"));
            }
            catch { }
        }

        /// <summary>أول رقم سن صالح من نص مثل "16" أو "11,21"</summary>
        public static int? FirstTooth(string? tooth) =>
            (tooth ?? "").Split(new[] { ',', '،', ' ' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(t => int.TryParse(t, out int n) ? n : (int?)null)
                .FirstOrDefault(n => LocationKey(n) != null);
    }

    /// <summary>
    /// درجة النعومة الافتراضية لصور السنسور: يختارها المستخدم أول مرة (نافذة المقارنة)
    /// وتُحفظ في C:\ProgramData\MyClinic\smoothing_level.txt، ويمكن تغييرها لاحقاً
    /// </summary>
    public static class SmoothingSettings
    {
        /// <summary>تُستخدم فقط إن لم يختر المستخدم بعد ولم تظهر نافذة الاختيار (مثل الإضافة من ملف)</summary>
        public const int FallbackLevel = 3;

        private static string SettingsFile => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "MyClinic", "smoothing_level.txt");

        /// <summary>null = لم يختر المستخدم بعد</summary>
        public static int? Level
        {
            get
            {
                try
                {
                    if (File.Exists(SettingsFile) && int.TryParse(File.ReadAllText(SettingsFile).Trim(), out int v))
                        return Math.Clamp(v, 0, IosbConverter.MaxSmoothing);
                }
                catch { }
                return null;
            }
            set
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(SettingsFile)!);
                    if (value == null) File.Delete(SettingsFile);
                    else File.WriteAllText(SettingsFile, value.Value.ToString());
                }
                catch { }
            }
        }
    }

    /// <summary>
    /// مجلد السنسور (افتراضياً C:\PatientData) - يُحفظ في C:\ProgramData\MyClinic\sensor_folder.txt
    /// </summary>
    public static class SensorSettings
    {
        public const string DefaultFolder = @"C:\PatientData";

        private static string SettingsFile => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "MyClinic", "sensor_folder.txt");

        public static string Folder
        {
            get
            {
                try
                {
                    if (File.Exists(SettingsFile))
                    {
                        string saved = File.ReadAllText(SettingsFile).Trim();
                        if (saved.Length > 0) return saved;
                    }
                }
                catch { }
                return DefaultFolder;
            }
            set
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(SettingsFile)!);
                    File.WriteAllText(SettingsFile, value);
                }
                catch { }
            }
        }
    }
}
