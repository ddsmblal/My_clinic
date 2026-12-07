using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using Microsoft.Win32;

namespace My_clinic.Helpers
{
    /// <summary>
    /// اتصالات الإنترنت (التحديثات، الإعلان، عدّاد الأطباء) عبر وكيل (Proxy) ويندوز.
    /// على بعض الأجهزة يتجاهل .NET 8 الوكيل المضبوط يدوياً في إعدادات ويندوز ويحاول الاتصال مباشرة،
    /// فيفشل بـ "No such host is known" إذا كان الجهاز لا يصل للإنترنت إلا عبر الوكيل.
    /// لذلك نقرأ الوكيل من إعدادات ويندوز (HKCU\...\Internet Settings) ونمرّره صراحة.
    /// متغيرات البيئة HTTPS_PROXY/HTTP_PROXY إن وُجدت تبقى لها الأولوية (سلوك .NET الافتراضي).
    /// </summary>
    public static class NetworkHelper
    {
        public static HttpClient CreateClient(TimeSpan timeout, string userAgent)
        {
            var handler = new HttpClientHandler();
            var proxy = WindowsManualProxy();
            if (proxy != null)
            {
                handler.Proxy = proxy;
                handler.UseProxy = true;
            }
            var client = new HttpClient(handler) { Timeout = timeout };
            client.DefaultRequestHeaders.UserAgent.ParseAdd(userAgent);
            return client;
        }

        /// <summary>
        /// الوكيل اليدوي من إعدادات ويندوز، أو null لترك سلوك .NET الافتراضي
        /// (لا وكيل يدوي، أو متغيرات بيئة للوكيل، أو إعداد لا نفهمه)
        /// </summary>
        private static IWebProxy? WindowsManualProxy()
        {
            try
            {
                if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("HTTPS_PROXY")) ||
                    !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("HTTP_PROXY")))
                    return null;

                using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Internet Settings");
                if (key?.GetValue("ProxyEnable") is not int enabled || enabled != 1) return null;
                if (key.GetValue("ProxyServer") is not string server || string.IsNullOrWhiteSpace(server)) return null;

                string? address = PickAddress(server.Trim());
                if (address == null) return null;
                if (!address.Contains("://")) address = "http://" + address;

                var proxy = new WebProxy(address)
                {
                    UseDefaultCredentials = true
                };

                // استثناءات الوكيل: "<local>" = العناوين المحلية، والباقي أنماط مثل *.example.com
                if (key.GetValue("ProxyOverride") is string overrides)
                {
                    var bypass = new List<string>();
                    foreach (string entry in overrides.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    {
                        if (entry.Equals("<local>", StringComparison.OrdinalIgnoreCase)) proxy.BypassProxyOnLocal = true;
                        else bypass.Add("^" + System.Text.RegularExpressions.Regex.Escape(entry).Replace(@"\*", ".*") + "$");
                    }
                    proxy.BypassList = bypass.ToArray();
                }
                return proxy;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>"host:port" أو "http=host:port;https=host:port" ← عنوان الوكيل لاتصالات https</summary>
        private static string? PickAddress(string server)
        {
            if (!server.Contains('=')) return server;
            var parts = server.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(p => p.Split('=', 2))
                .Where(p => p.Length == 2)
                .ToDictionary(p => p[0].ToLowerInvariant(), p => p[1]);
            return parts.TryGetValue("https", out var https) ? https
                 : parts.TryGetValue("http", out var http) ? http
                 : null;
        }
    }
}
