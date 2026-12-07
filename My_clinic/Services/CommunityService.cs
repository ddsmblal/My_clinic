using System;
using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;

namespace My_clinic.Services
{
    /// <summary>
    /// عدّاد الأطباء المستخدمين للبرنامج (server/community في المستودع).
    /// يرسل مرة يومياً: رقماً عشوائياً للجهاز + رقم الإصدار + لغة الواجهة،
    /// واسم الطبيب ومدينته فقط إذا اختار إظهار اسمه. لا يُرسل أي شيء من بيانات المرضى.
    /// إيقاف الإرسال (من البرنامج أو من صفحة التثبيت) يوقف كل اتصال بهذا الخادم.
    /// الإعدادات في C:\ProgramData\MyClinic: install_id.txt، community_disabled.txt،
    /// community.json (الاسم/المدينة/الإظهار)، community_stats.json (آخر إحصاءات محفوظة).
    /// </summary>
    public static class CommunityService
    {
        /// <summary>رابط الخادم بعد رفعه على Cloudflare. فارغ = الميزة معطلة تماماً</summary>
        private const string DefaultBaseUrl = "https://myclinic-community.myclinic-community.workers.dev";

        /// <summary>
        /// للاختبار فقط: متغير البيئة MYCLINIC_COMMUNITY_URL يوجّه البرنامج إلى خادم آخر
        /// (مثل http://127.0.0.1:8799 أثناء wrangler dev)
        /// </summary>
        public static string BaseUrl =>
            Environment.GetEnvironmentVariable("MYCLINIC_COMMUNITY_URL") is { Length: > 0 } url ? url : DefaultBaseUrl;

        /// <summary>رابط مجموعة المستخدمين (تيليغرام/فيسبوك). فارغ = يُخفى زر المجتمع</summary>
        public const string CommunityUrl = "";

        public static bool IsConfigured => !string.IsNullOrWhiteSpace(BaseUrl);

        public sealed class Profile
        {
            public bool ShowName { get; set; }
            public string DoctorName { get; set; } = "";
            public string City { get; set; } = "";
            /// <summary>هاتف/واتساب مع رمز الدولة (اختياري)</summary>
            public string Phone { get; set; } = "";
            /// <summary>رابط صفحة فيسبوك أو اسمها (اختياري)</summary>
            public string Facebook { get; set; } = "";
        }

        public sealed class DoctorEntry
        {
            public string? Name { get; set; }
            public string? City { get; set; }
            /// <summary>أرقام فقط مع رمز الدولة، مثل 963912345678</summary>
            public string? Phone { get; set; }
            /// <summary>دائماً بصيغة https://www.facebook.com/... (يتحقق منها الخادم)</summary>
            public string? Facebook { get; set; }
        }

        public sealed class Stats
        {
            public int Doctors { get; set; }
            public DoctorEntry[] Names { get; set; } = Array.Empty<DoctorEntry>();
            /// <summary>حالة اسم هذا الجهاز: none | pending | approved | rejected</summary>
            public string MyNameStatus { get; set; } = "none";
            /// <summary>هل قبل الخادم الهاتف/الرابط المرسلين؟ (false = غير صالح أو فارغ)</summary>
            public bool MyPhoneSaved { get; set; }
            public bool MyFacebookSaved { get; set; }
            public DateTime FetchedAt { get; set; }
        }

        /// <summary>يُطلق بعد وصول إحصاءات جديدة من الخادم</summary>
        public static event Action<Stats>? StatsUpdated;

        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            PropertyNameCaseInsensitive = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = true
        };

        private static readonly HttpClient Http = CreateClient();

        // عبر وكيل ويندوز إن وُجد (انظر Helpers/NetworkHelper)
        private static HttpClient CreateClient() =>
            Helpers.NetworkHelper.CreateClient(TimeSpan.FromSeconds(15), "MyClinic-Community");

        private static string Dir => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "MyClinic");
        private static string IdFile => Path.Combine(Dir, "install_id.txt");
        private static string DisabledFile => Path.Combine(Dir, "community_disabled.txt");
        private static string ProfileFile => Path.Combine(Dir, "community.json");
        private static string StatsFile => Path.Combine(Dir, "community_stats.json");
        private static string LastPingFile => Path.Combine(Dir, "community_last_ping.txt");

        // ===== الإعدادات =====

        /// <summary>الإرسال مفعّل افتراضياً، ويُوقف من صفحة التثبيت أو من نافذة المجتمع</summary>
        public static bool Enabled
        {
            get { try { return !File.Exists(DisabledFile); } catch { return false; } }
            set
            {
                try
                {
                    Directory.CreateDirectory(Dir);
                    if (value) { if (File.Exists(DisabledFile)) File.Delete(DisabledFile); }
                    else File.WriteAllText(DisabledFile, "off");
                }
                catch { }
            }
        }

        public static Profile LoadProfile()
        {
            try
            {
                if (File.Exists(ProfileFile))
                    return JsonSerializer.Deserialize<Profile>(File.ReadAllText(ProfileFile), JsonOptions) ?? new Profile();
            }
            catch { }
            return new Profile();
        }

        public static void SaveProfile(Profile profile)
        {
            try
            {
                Directory.CreateDirectory(Dir);
                File.WriteAllText(ProfileFile, JsonSerializer.Serialize(profile, JsonOptions));
            }
            catch { }
        }

        /// <summary>آخر إحصاءات وصلت من الخادم (تُعرض دون اتصال)</summary>
        public static Stats? CachedStats
        {
            get
            {
                try
                {
                    if (File.Exists(StatsFile))
                        return JsonSerializer.Deserialize<Stats>(File.ReadAllText(StatsFile), JsonOptions);
                }
                catch { }
                return null;
            }
        }

        private static string InstallId
        {
            get
            {
                try
                {
                    if (File.Exists(IdFile))
                    {
                        string id = File.ReadAllText(IdFile).Trim();
                        if (id.Length == 32) return id;
                    }
                    Directory.CreateDirectory(Dir);
                    string fresh = Guid.NewGuid().ToString("N");
                    File.WriteAllText(IdFile, fresh);
                    return fresh;
                }
                catch
                {
                    return Guid.NewGuid().ToString("N"); // لا يُحفظ: يُحسب الجهاز مرة واحدة فقط
                }
            }
        }

        // ===== الاتصال =====

        /// <summary>هل فشلت آخر محاولة إرسال؟ (لا اتصال، أو الخادم لم يرد)</summary>
        public static bool LastPingFailed { get; private set; }

        private static string LogPath => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Clinic Logs", "community.log");

        /// <summary>سجل محاولات الإرسال (بلا اسم الطبيب) لتشخيص مشاكل الاتصال</summary>
        private static void Log(string message)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(LogPath)!);
                File.AppendAllText(LogPath, $"{DateTime.Now:yyyy/MM/dd HH:mm:ss} {message}{Environment.NewLine}");
            }
            catch { }
        }

        /// <summary>
        /// يرسل الإشارة اليومية إن لم تُرسل اليوم (أو فوراً مع force بعد تغيير الاسم)،
        /// ويحفظ الإحصاءات المرتجعة. لا يرمي استثناءات: الفشل يعني ببساطة لا تحديث.
        /// </summary>
        public static async Task<Stats?> PingAsync(bool force = false)
        {
            if (!IsConfigured || !Enabled)
            {
                Log($"skip: configured={IsConfigured} enabled={Enabled}");
                return null;
            }
            string today = DateTime.Now.ToString("yyyy-MM-dd");
            try
            {
                if (!force && File.Exists(LastPingFile) && File.ReadAllText(LastPingFile).Trim() == today)
                    return CachedStats;
            }
            catch { }

            try
            {
                var profile = LoadProfile();
                bool showName = profile.ShowName && !string.IsNullOrWhiteSpace(profile.DoctorName);
                var payload = new
                {
                    id = InstallId,
                    version = UpdateService.CurrentVersionText,
                    lang = Localization.Loc.IsEnglish ? "en" : "ar",
                    showName,
                    name = showName ? profile.DoctorName.Trim() : null,
                    city = showName ? profile.City.Trim() : null,
                    phone = showName ? profile.Phone.Trim() : null,
                    facebook = showName ? profile.Facebook.Trim() : null
                };

                Log($"ping: force={force} showName={showName} url={BaseUrl}");
                using var response = await Http.PostAsJsonAsync(BaseUrl.TrimEnd('/') + "/v1/ping", payload);
                if (!response.IsSuccessStatusCode)
                    return Failed(force, $"HTTP {(int)response.StatusCode}");

                var reply = await response.Content.ReadFromJsonAsync<PingReply>(JsonOptions);
                if (reply == null) return Failed(force, "empty reply");

                var stats = new Stats
                {
                    Doctors = reply.Doctors,
                    Names = reply.Names ?? Array.Empty<DoctorEntry>(),
                    MyNameStatus = reply.Me?.NameStatus ?? "none",
                    MyPhoneSaved = reply.Me?.PhoneSaved ?? false,
                    MyFacebookSaved = reply.Me?.FacebookSaved ?? false,
                    FetchedAt = DateTime.Now
                };
                Directory.CreateDirectory(Dir);
                File.WriteAllText(StatsFile, JsonSerializer.Serialize(stats, JsonOptions));
                File.WriteAllText(LastPingFile, today);
                LastPingFailed = false;
                Log($"ok: doctors={stats.Doctors} names={stats.Names.Length} myName={stats.MyNameStatus}");
                StatsUpdated?.Invoke(stats);
                return stats;
            }
            catch (Exception ex)
            {
                return Failed(force, ex.GetType().Name + ": " + ex.GetBaseException().Message);
            }
        }

        /// <summary>
        /// فشل الإرسال: إذا كان إرسالاً فورياً بعد تغيير الإعدادات نلغي علامة "أُرسل اليوم"
        /// حتى يُعاد إرسال الإعدادات الجديدة عند التشغيل القادم بدل الانتظار إلى الغد
        /// </summary>
        private static Stats? Failed(bool force, string reason)
        {
            Log("failed: " + reason);
            LastPingFailed = true;
            if (force)
            {
                try { if (File.Exists(LastPingFile)) File.Delete(LastPingFile); } catch { }
            }
            return CachedStats;
        }

        /// <summary>
        /// إشارة أخيرة قبل إيقاف المشاركة: تحذف اسم الطبيب ومدينته من الخادم
        /// (تُرسل حتى لو كانت المشاركة ستُوقف بعدها مباشرة، ولا تُرسل إن لم يكن الاسم ظاهراً)
        /// </summary>
        public static async Task RemoveNameAsync()
        {
            if (!IsConfigured) return;
            try
            {
                var payload = new
                {
                    id = InstallId,
                    version = UpdateService.CurrentVersionText,
                    lang = Localization.Loc.IsEnglish ? "en" : "ar",
                    showName = false
                };
                using var response = await Http.PostAsJsonAsync(BaseUrl.TrimEnd('/') + "/v1/ping", payload);
            }
            catch { }
        }

        private sealed class PingReply
        {
            public int Doctors { get; set; }
            public DoctorEntry[]? Names { get; set; }
            public MeReply? Me { get; set; }
        }

        private sealed class MeReply
        {
            public string? NameStatus { get; set; }
            public bool PhoneSaved { get; set; }
            public bool FacebookSaved { get; set; }
        }
    }
}
