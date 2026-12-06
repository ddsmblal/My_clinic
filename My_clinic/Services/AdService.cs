using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace My_clinic.Services
{
    /// <summary>إعلان واحد من ملف ads.json</summary>
    public sealed class AdItem
    {
        [JsonPropertyName("text")] public string Text { get; set; } = "";
        [JsonPropertyName("text_en")] public string? TextEn { get; set; }
        /// <summary>صورة/شعار اختياري (https فقط)</summary>
        [JsonPropertyName("image")] public string? Image { get; set; }
        /// <summary>رابط يُفتح في المتصفح عند النقر (https فقط)</summary>
        [JsonPropertyName("link")] public string? Link { get; set; }
        /// <summary>لون الخلفية، مثل #FFF8E1</summary>
        [JsonPropertyName("color")] public string? Color { get; set; }
        /// <summary>تاريخ بداية/نهاية اختياري بصيغة yyyy/MM/dd</summary>
        [JsonPropertyName("from")] public string? From { get; set; }
        [JsonPropertyName("until")] public string? Until { get; set; }

        public bool IsActive(DateTime today)
        {
            if (string.IsNullOrWhiteSpace(Text)) return false;
            if (TryDate(From, out var f) && today < f) return false;
            if (TryDate(Until, out var u) && today > u) return false;
            return true;
        }

        private static bool TryDate(string? s, out DateTime d) =>
            DateTime.TryParseExact(s?.Trim(), new[] { "yyyy/MM/dd", "yyyy-MM-dd" },
                CultureInfo.InvariantCulture, DateTimeStyles.None, out d);
    }

    public sealed class AdFeed
    {
        [JsonPropertyName("enabled")] public bool Enabled { get; set; } = true;
        [JsonPropertyName("ads")] public List<AdItem> Ads { get; set; } = new();
    }

    /// <summary>
    /// إعلانات عن بعد: يقرأ ads.json من المستودع على GitHub مرة واحدة في كل تشغيل للبرنامج.
    /// القراءة فقط — لا يُرسل أي شيء من بيانات العيادة. عند عدم وجود إنترنت لا يظهر شيء.
    /// </summary>
    public static class AdService
    {
        public const string FeedUrl = "https://raw.githubusercontent.com/ddsmblal/My_clinic/main/ads.json";

        private static readonly HttpClient Http = CreateClient();
        private static Task<AdFeed?>? _feed;
        private static readonly Random Rng = new();

        private static HttpClient CreateClient()
        {
            var client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("MyClinic");
            return client;
        }

        private static async Task<AdFeed?> LoadAsync()
        {
            try
            {
                string json = await Http.GetStringAsync(FeedUrl);
                return JsonSerializer.Deserialize<AdFeed>(json);
            }
            catch
            {
                return null; // لا إنترنت / ملف غير موجود أو غير صالح
            }
        }

        /// <summary>إعلان عشوائي من الإعلانات السارية اليوم، أو null</summary>
        public static async Task<AdItem?> PickAsync()
        {
            var feed = await (_feed ??= LoadAsync());
            if (feed is not { Enabled: true }) return null;
            var active = feed.Ads.Where(a => a.IsActive(DateTime.Today)).ToList();
            return active.Count == 0 ? null : active[Rng.Next(active.Count)];
        }

        /// <summary>يقبل روابط https فقط</summary>
        public static Uri? SafeUri(string? url) =>
            Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps ? u : null;
    }
}
