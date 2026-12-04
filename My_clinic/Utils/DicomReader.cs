using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace My_clinic.Utils
{
    /// <summary>
    /// قارئ DICOM خفيف (بدون مكتبات خارجية) لعرض صور الأشعة داخل البرنامج.
    /// يدعم: Implicit/Explicit VR، Little/Big Endian، غير مضغوط، JPEG Baseline، RLE؛
    /// 8/16 بت بإشارة أو بدونها، MONOCHROME1/2، RGB و YBR_FULL؛ النافذة (Window) وإعادة القياس (Rescale).
    /// الإطار الأول فقط للملفات متعددة الإطارات. JPEG 2000 و JPEG Lossless غير مدعومين (تُفتح بالبرنامج الافتراضي).
    /// </summary>
    public static class DicomReader
    {
        public sealed class Info
        {
            public string PatientName { get; set; } = "";
            public string StudyDate { get; set; } = "";
            public string Modality { get; set; } = "";
            public int Width { get; set; }
            public int Height { get; set; }
            public int Frames { get; set; } = 1;
            public string TransferSyntax { get; set; } = "";
        }

        public static bool IsDicomPath(string? path)
        {
            string ext = Path.GetExtension(path ?? "").ToLowerInvariant();
            return ext is ".dcm" or ".dicom";
        }

        /// <summary>هل البيانات DICOM؟ (DICM عند البايت 128)</summary>
        public static bool HasDicomMagic(byte[] d) =>
            d.Length > 132 && d[128] == 'D' && d[129] == 'I' && d[130] == 'C' && d[131] == 'M';

        public static BitmapSource Read(string path) => Read(File.ReadAllBytes(path), out _);

        public static BitmapSource Read(string path, out Info info) => Read(File.ReadAllBytes(path), out info);

        #region تحليل العناصر

        private const string ImplicitLE = "1.2.840.10008.1.2";
        private const string ExplicitBE = "1.2.840.10008.1.2.2";
        private const string Rle = "1.2.840.10008.1.2.5";
        private static readonly HashSet<string> JpegBaseline = new() { "1.2.840.10008.1.2.4.50", "1.2.840.10008.1.2.4.51" };

        private static readonly HashSet<string> LongVr = new()
            { "OB", "OW", "OF", "SQ", "UT", "UN", "UC", "UR", "OD", "OL", "OV", "SV", "UV" };

        private sealed class Reader
        {
            public readonly byte[] D;
            public int Pos;
            public bool Explicit = true;
            public bool BigEndian;

            public Reader(byte[] d, int pos) { D = d; Pos = pos; }

            public ushort U16(int at) => BigEndian
                ? (ushort)((D[at] << 8) | D[at + 1])
                : (ushort)(D[at] | (D[at + 1] << 8));

            public uint U32(int at) => BigEndian
                ? (uint)((D[at] << 24) | (D[at + 1] << 16) | (D[at + 2] << 8) | D[at + 3])
                : (uint)(D[at] | (D[at + 1] << 8) | (D[at + 2] << 16) | (D[at + 3] << 24));

            /// <summary>قراءة رأس عنصر: الوسم، نوع القيمة (VR)، الطول، وبداية القيمة</summary>
            public bool Next(out ushort group, out ushort element, out string vr, out uint length, out int valuePos)
            {
                group = element = 0; vr = ""; length = 0; valuePos = 0;
                if (Pos + 8 > D.Length) return false;
                // مجموعة 0002 دائماً Explicit Little Endian
                bool savedBE = BigEndian;
                bool isMeta = (D[Pos] | (D[Pos + 1] << 8)) == 0x0002;
                if (isMeta) BigEndian = false;

                group = U16(Pos);
                element = U16(Pos + 2);
                bool explicitHere = isMeta || Explicit;
                // عناصر الحاويات (FFFE) بلا VR دائماً
                if (group == 0xFFFE)
                {
                    length = U32(Pos + 4);
                    valuePos = Pos + 8;
                }
                else if (explicitHere && char.IsLetter((char)D[Pos + 4]) && char.IsLetter((char)D[Pos + 5]))
                {
                    vr = Encoding.ASCII.GetString(D, Pos + 4, 2);
                    if (LongVr.Contains(vr))
                    {
                        if (Pos + 12 > D.Length) { BigEndian = savedBE; return false; }
                        length = U32(Pos + 8);
                        valuePos = Pos + 12;
                    }
                    else
                    {
                        length = U16(Pos + 6);
                        valuePos = Pos + 8;
                    }
                }
                else
                {
                    length = U32(Pos + 4);
                    valuePos = Pos + 8;
                }
                if (isMeta) BigEndian = savedBE;
                return true;
            }

            /// <summary>تخطي محتوى بطول غير محدد (تسلسل SQ أو عنصر) حتى علامة النهاية المطابقة</summary>
            public void SkipUndefined(int start, ushort endElement)
            {
                Pos = start;
                while (Pos + 8 <= D.Length)
                {
                    ushort g = U16(Pos), e = U16(Pos + 2);
                    if (g == 0xFFFE && e == endElement) { Pos += 8; return; }
                    if (g == 0xFFFE && e == 0xE000)
                    {
                        uint len = U32(Pos + 4);
                        if (len == 0xFFFFFFFF) SkipUndefined(Pos + 8, 0xE00D);
                        else Pos += 8 + (int)len;
                        continue;
                    }
                    if (!Next(out _, out _, out _, out uint l, out int vp)) return;
                    if (l == 0xFFFFFFFF) SkipUndefined(vp, 0xE0DD);
                    else Pos = vp + (int)l;
                }
            }
        }

        #endregion

        public static BitmapSource Read(byte[] d, out Info info)
        {
            info = new Info();
            var r = new Reader(d, HasDicomMagic(d) ? 132 : 0);
            var tags = new Dictionary<uint, (string Vr, int Pos, uint Len)>();
            int pixelPos = -1;
            uint pixelLen = 0;
            string ts = ImplicitLE;
            bool tsKnown = false;

            while (r.Next(out ushort g, out ushort e, out string vr, out uint len, out int vp))
            {
                // بعد انتهاء مجموعة الوصف (0002) نطبق صيغة النقل على بقية الملف
                if (g != 0x0002 && !tsKnown)
                {
                    tsKnown = true;
                    r.Explicit = ts != ImplicitLE;
                    r.BigEndian = ts == ExplicitBE;
                    if (!r.Next(out g, out e, out vr, out len, out vp)) break;
                }

                if (g == 0x7FE0 && e == 0x0010)
                {
                    pixelPos = vp;
                    pixelLen = len;
                    break;
                }

                if (len == 0xFFFFFFFF)
                {
                    r.SkipUndefined(vp, 0xE0DD);
                    continue;
                }
                if (vp + (long)len > d.Length) break;

                uint key = ((uint)g << 16) | e;
                tags[key] = (vr, vp, len);
                if (key == 0x00020010)
                    ts = Encoding.ASCII.GetString(d, vp, (int)len).TrimEnd('\0', ' ');
                r.Pos = vp + (int)len;
            }

            if (pixelPos < 0) throw new InvalidDataException("لا توجد صورة داخل ملف DICOM.");

            string Str(uint key) => tags.TryGetValue(key, out var t)
                ? Encoding.UTF8.GetString(d, t.Pos, (int)t.Len).TrimEnd('\0', ' ').Trim() : "";
            int US(uint key, int def) => tags.TryGetValue(key, out var t) && t.Len >= 2 ? r.U16(t.Pos) : def;
            double DS(uint key, double def) =>
                double.TryParse(Str(key).Split('\\')[0], NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? v : def;

            int rows = US(0x00280010, 0), cols = US(0x00280011, 0);
            int samples = US(0x00280002, 1), bitsAlloc = US(0x00280100, 16), bitsStored = US(0x00280101, bitsAlloc);
            bool signed = US(0x00280103, 0) == 1;
            int planar = US(0x00280006, 0);
            string photometric = Str(0x00280004).ToUpperInvariant();
            if (photometric.Length == 0) photometric = samples == 3 ? "RGB" : "MONOCHROME2";
            int.TryParse(Str(0x00280008), out int frames);

            info.Width = cols;
            info.Height = rows;
            info.Frames = Math.Max(1, frames);
            info.TransferSyntax = ts;
            info.PatientName = Str(0x00100010).Replace('^', ' ').Trim();
            info.StudyDate = Str(0x00080020);
            info.Modality = Str(0x00080060);

            if (rows <= 0 || cols <= 0) throw new InvalidDataException("أبعاد صورة DICOM غير صالحة.");

            // صورة مضغوطة (Encapsulated): أجزاء داخل عناصر FFFE
            byte[] frame;
            if (pixelLen == 0xFFFFFFFF)
            {
                byte[] encoded = FirstEncapsulatedFrame(r, pixelPos, info.Frames);
                if (JpegBaseline.Contains(ts))
                {
                    var dec = new JpegBitmapDecoder(new MemoryStream(encoded), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                    BitmapSource jpg = dec.Frames[0];
                    if (photometric == "MONOCHROME1") jpg = InvertGray(jpg);
                    jpg.Freeze();
                    return jpg;
                }
                if (ts == Rle)
                    frame = DecodeRle(encoded, rows * cols, samples, bitsAlloc);
                else
                    throw new NotSupportedException(
                        $"صيغة ضغط DICOM غير مدعومة داخل البرنامج ({TransferSyntaxName(ts)}). افتح الملف بالبرنامج الافتراضي.");
                planar = ts == Rle ? 1 : planar; // RLE يحفظ كل قناة منفصلة
            }
            else
            {
                int bytesPerFrame = rows * cols * samples * Math.Max(1, bitsAlloc / 8);
                if (pixelPos + bytesPerFrame > d.Length) throw new InvalidDataException("بيانات صورة DICOM ناقصة.");
                frame = new byte[bytesPerFrame];
                Array.Copy(d, pixelPos, frame, 0, bytesPerFrame);
                if (r.BigEndian && bitsAlloc == 16)
                    for (int i = 0; i + 1 < frame.Length; i += 2) (frame[i], frame[i + 1]) = (frame[i + 1], frame[i]);
            }

            if (samples == 3) return BuildColor(frame, cols, rows, planar, photometric, bitsAlloc);

            double slope = DS(0x00281053, 1), intercept = DS(0x00281052, 0);
            double wc = DS(0x00281050, double.NaN), ww = DS(0x00281051, double.NaN);
            return BuildGray(frame, cols, rows, bitsAlloc, bitsStored, signed, slope, intercept, wc, ww,
                             invert: photometric == "MONOCHROME1");
        }

        private static string TransferSyntaxName(string ts) => ts switch
        {
            "1.2.840.10008.1.2.4.57" or "1.2.840.10008.1.2.4.70" => "JPEG Lossless",
            "1.2.840.10008.1.2.4.80" or "1.2.840.10008.1.2.4.81" => "JPEG-LS",
            "1.2.840.10008.1.2.4.90" or "1.2.840.10008.1.2.4.91" => "JPEG 2000",
            "1.2.840.10008.1.2.1.99" => "Deflate",
            _ => ts
        };

        /// <summary>الإطار الأول من البيانات المضغوطة (بعد جدول الإزاحات)</summary>
        private static byte[] FirstEncapsulatedFrame(Reader r, int start, int frames)
        {
            var fragments = new List<(int Pos, int Len)>();
            int pos = start;
            bool first = true;
            while (pos + 8 <= r.D.Length)
            {
                ushort g = r.U16(pos), e = r.U16(pos + 2);
                uint len = r.U32(pos + 4);
                if (g != 0xFFFE || e == 0xE0DD) break;
                if (e == 0xE000)
                {
                    if (!first) fragments.Add((pos + 8, (int)len));
                    first = false; // العنصر الأول = جدول الإزاحات
                }
                pos += 8 + (int)len;
            }
            if (fragments.Count == 0) throw new InvalidDataException("لا توجد بيانات صورة مضغوطة.");
            // ملف متعدد الإطارات: غالباً جزء لكل إطار؛ ملف بإطار واحد: كل الأجزاء
            var parts = frames > 1 && fragments.Count >= frames ? fragments.Take(1) : fragments;
            using var ms = new MemoryStream();
            foreach (var (p, l) in parts) ms.Write(r.D, p, Math.Min(l, r.D.Length - p));
            return ms.ToArray();
        }

        /// <summary>فك ضغط DICOM RLE: كل مقطع = طبقة بايتات (PackBits)</summary>
        private static byte[] DecodeRle(byte[] data, int pixels, int samples, int bitsAlloc)
        {
            int bytesPerSample = Math.Max(1, bitsAlloc / 8);
            int segments = (int)BitConverter.ToUInt32(data, 0);
            var offsets = Enumerable.Range(0, 15).Select(i => (int)BitConverter.ToUInt32(data, 4 + i * 4)).ToArray();
            var output = new byte[pixels * samples * bytesPerSample];
            for (int s = 0; s < segments && s < samples * bytesPerSample; s++)
            {
                int start = offsets[s], end = s + 1 < segments ? offsets[s + 1] : data.Length;
                var plane = new byte[pixels];
                int i = start, o = 0;
                while (i < end && o < pixels)
                {
                    sbyte n = (sbyte)data[i++];
                    if (n >= 0) { int c = n + 1; Array.Copy(data, i, plane, o, Math.Min(c, pixels - o)); i += c; o += c; }
                    else if (n != -128) { int c = 1 - n; byte v = data[i++]; for (int k = 0; k < c && o < pixels; k++) plane[o++] = v; }
                }
                // مقاطع 16 بت: البايت الأعلى أولاً. الناتج: طبقة لكل عينة، كل بكسل Little Endian
                int sample = s / bytesPerSample, byteIndex = bytesPerSample - 1 - (s % bytesPerSample);
                for (int p = 0; p < pixels; p++)
                    output[(sample * pixels + p) * bytesPerSample + byteIndex] = plane[p];
            }
            return output;
        }

        private static BitmapSource BuildGray(byte[] frame, int w, int h, int bitsAlloc, int bitsStored, bool signed,
                                              double slope, double intercept, double wc, double ww, bool invert)
        {
            int n = w * h;
            var values = new double[n];
            int shift = 32 - bitsStored;
            for (int i = 0; i < n; i++)
            {
                int raw = bitsAlloc switch
                {
                    8 => frame[i],
                    32 => BitConverter.ToInt32(frame, i * 4),
                    _ => frame[i * 2] | (frame[i * 2 + 1] << 8)
                };
                if (bitsAlloc <= 16 && bitsStored < 32)
                    raw = signed ? (raw << shift) >> shift : raw & (int)((1L << bitsStored) - 1);
                values[i] = raw * slope + intercept;
            }

            // النافذة: من الملف، وإلا من مدى القيم (بين 0.5% و99.5%)
            double lo, hi;
            if (!double.IsNaN(wc) && !double.IsNaN(ww) && ww > 1)
            {
                lo = wc - 0.5 - (ww - 1) / 2;
                hi = wc - 0.5 + (ww - 1) / 2;
            }
            else
            {
                var sample = values.Where((v, i) => i % 13 == 0).OrderBy(v => v).ToArray();
                lo = sample[sample.Length / 200];
                hi = sample[sample.Length - 1 - sample.Length / 200];
            }
            double scale = hi > lo ? 65535.0 / (hi - lo) : 1;

            var px = new ushort[n];
            for (int i = 0; i < n; i++)
            {
                double v = (values[i] - lo) * scale;
                ushort u = (ushort)(v < 0 ? 0 : v > 65535 ? 65535 : v);
                px[i] = invert ? (ushort)(65535 - u) : u;
            }
            var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Gray16, null, px, w * 2);
            bmp.Freeze();
            return bmp;
        }

        private static BitmapSource BuildColor(byte[] frame, int w, int h, int planar, string photometric, int bitsAlloc)
        {
            int n = w * h, bps = Math.Max(1, bitsAlloc / 8);
            byte Sample(int pixel, int channel)
            {
                int idx = planar == 1 ? channel * n + pixel : pixel * 3 + channel;
                return bps == 2 ? frame[idx * 2 + 1] : frame[idx]; // 16 بت: البايت الأعلى
            }
            var bgra = new byte[n * 4];
            bool ybr = photometric.StartsWith("YBR");
            for (int p = 0; p < n; p++)
            {
                double c0 = Sample(p, 0), c1 = Sample(p, 1), c2 = Sample(p, 2);
                double R = c0, G = c1, B = c2;
                if (ybr)
                {
                    R = c0 + 1.402 * (c2 - 128);
                    G = c0 - 0.344136 * (c1 - 128) - 0.714136 * (c2 - 128);
                    B = c0 + 1.772 * (c1 - 128);
                }
                bgra[p * 4] = (byte)Math.Clamp(B, 0, 255);
                bgra[p * 4 + 1] = (byte)Math.Clamp(G, 0, 255);
                bgra[p * 4 + 2] = (byte)Math.Clamp(R, 0, 255);
                bgra[p * 4 + 3] = 255;
            }
            var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, bgra, w * 4);
            bmp.Freeze();
            return bmp;
        }

        private static BitmapSource InvertGray(BitmapSource src)
        {
            var g = new FormatConvertedBitmap(src, PixelFormats.Gray8, null, 0);
            var px = new byte[g.PixelWidth * g.PixelHeight];
            g.CopyPixels(px, g.PixelWidth, 0);
            for (int i = 0; i < px.Length; i++) px[i] = (byte)(255 - px[i]);
            return BitmapSource.Create(g.PixelWidth, g.PixelHeight, 96, 96, PixelFormats.Gray8, null, px, g.PixelWidth);
        }
    }
}
