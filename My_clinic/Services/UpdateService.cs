using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace My_clinic.Services
{
    /// <summary>
    /// معلومات آخر إصدار منشور (ملف version.json المرفق بآخر Release على GitHub)
    /// </summary>
    public sealed class UpdateInfo
    {
        [JsonPropertyName("version")] public string Version { get; set; } = "";
        [JsonPropertyName("url")] public string Url { get; set; } = "";
        [JsonPropertyName("sha256")] public string Sha256 { get; set; } = "";
        [JsonPropertyName("notes")] public string? Notes { get; set; }

        public Version? ParsedVersion => System.Version.TryParse(Version, out var v) ? v : null;
    }

    /// <summary>
    /// التحديث عن بعد: يقرأ version.json من آخر Release في المستودع، ويقارنه بإصدار البرنامج،
    /// ثم ينزّل ملف تنصيب التحديث ويتحقق من بصمته SHA-256 ويشغّله بصمت.
    /// ملف التنصيب يستبدل ملفات البرنامج فقط (قاعدة البيانات وصور الأشعة لا تُمس).
    /// </summary>
    public static class UpdateService
    {
        /// <summary>رابط ثابت يشير دائماً إلى ملف version.json في آخر Release</summary>
        public const string VersionUrl =
            "https://github.com/ddsmblal/my_clinic/releases/latest/download/version.json";

        /// <summary>الروابط المسموح التنزيل منها (حماية من رابط غريب في version.json)</summary>
        private const string AllowedUrlPrefix = "https://github.com/ddsmblal/my_clinic/releases/download/";

        private static readonly HttpClient Http = CreateClient();

        private static HttpClient CreateClient()
        {
            var client = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("MyClinic-Updater");
            return client;
        }

        public static Version CurrentVersion =>
            Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 0, 0, 0);

        public static string CurrentVersionText => FormatVersion(CurrentVersion);

        public static string FormatVersion(Version v) =>
            v.Build > 0 || v.Revision > 0 ? $"{v.Major}.{v.Minor}.{Math.Max(v.Build, 0)}" : $"{v.Major}.{v.Minor}";

        private static string LogPath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Clinic Logs", "update.log");

        public static void Log(string message)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
                File.AppendAllText(LogPath, $"{DateTime.Now:yyyy/MM/dd HH:mm:ss}  {message}{Environment.NewLine}");
            }
            catch { /* السجل اختياري */ }
        }

        /// <summary>
        /// يعيد معلومات الإصدار الأحدث إن وُجد، وإلا null (لا إنترنت / لا Release / الإصدار الحالي هو الأحدث)
        /// </summary>
        public static async Task<UpdateInfo?> CheckAsync(CancellationToken token = default)
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(token);
            cts.CancelAfter(TimeSpan.FromSeconds(15));

            string json = await Http.GetStringAsync(VersionUrl, cts.Token);
            var info = JsonSerializer.Deserialize<UpdateInfo>(json);
            if (info?.ParsedVersion is not Version latest)
                throw new InvalidDataException("ملف version.json غير صالح");

            Log($"check: current={CurrentVersionText} latest={info.Version}");
            return Normalize(latest) > Normalize(CurrentVersion) ? info : null;
        }

        private static Version Normalize(Version v) =>
            new(v.Major, v.Minor, Math.Max(v.Build, 0), Math.Max(v.Revision, 0));

        /// <summary>
        /// تنزيل ملف التنصيب مع التقدم (0..1) والتحقق من بصمته. يعيد مسار الملف المنزّل.
        /// </summary>
        public static async Task<string> DownloadAsync(UpdateInfo info, IProgress<double>? progress, CancellationToken token)
        {
            if (!info.Url.StartsWith(AllowedUrlPrefix, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("رابط التحديث غير موثوق");
            if (string.IsNullOrWhiteSpace(info.Sha256))
                throw new InvalidDataException("بصمة ملف التحديث غير موجودة");

            string dir = Path.Combine(Path.GetTempPath(), "MyClinicUpdate");
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, $"MyClinic_Update_{info.Version}.exe");

            using (var response = await Http.GetAsync(info.Url, HttpCompletionOption.ResponseHeadersRead, token))
            {
                response.EnsureSuccessStatusCode();
                long? total = response.Content.Headers.ContentLength;
                await using var input = await response.Content.ReadAsStreamAsync(token);
                await using var output = File.Create(path);
                var buffer = new byte[81920];
                long read = 0;
                int n;
                while ((n = await input.ReadAsync(buffer, token)) > 0)
                {
                    await output.WriteAsync(buffer.AsMemory(0, n), token);
                    read += n;
                    if (total > 0) progress?.Report((double)read / total.Value);
                }
            }

            string actual;
            await using (var stream = File.OpenRead(path))
                actual = Convert.ToHexString(await SHA256.HashDataAsync(stream, token));

            if (!actual.Equals(info.Sha256.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                try { File.Delete(path); } catch { }
                Log($"hash mismatch: expected={info.Sha256} actual={actual}");
                throw new InvalidDataException("ملف التحديث المنزّل لا يطابق البصمة المنشورة، لم يُشغَّل");
            }

            Log($"downloaded {info.Version} ok ({path})");
            return path;
        }

        /// <summary>
        /// تشغيل التنصيب بصمت. يطلب ويندوز صلاحية المدير، ويغلق التنصيب البرنامج ثم يعيد فتحه.
        /// </summary>
        public static void RunInstaller(string setupPath)
        {
            Log($"run installer {setupPath}");
            Process.Start(new ProcessStartInfo
            {
                FileName = setupPath,
                Arguments = "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /CLOSEAPPLICATIONS /SP-",
                UseShellExecute = true
            });
        }
    }
}
