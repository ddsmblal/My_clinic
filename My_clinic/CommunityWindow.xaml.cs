using System;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using My_clinic.Services;

namespace My_clinic
{
    /// <summary>
    /// عدد الأطباء المستخدمين للبرنامج، وقائمة من اختاروا إظهار أسمائهم،
    /// وإعدادات هذا الجهاز (إظهار الاسم، وإيقاف الإرسال كلياً).
    /// </summary>
    public partial class CommunityWindow : Window
    {
        public CommunityWindow()
        {
            InitializeComponent();

            var profile = CommunityService.LoadProfile();
            ShowNameCheck.IsChecked = profile.ShowName;
            DoctorNameBox.Text = profile.DoctorName;
            CityBox.Text = profile.City;
            PhoneBox.Text = profile.Phone;
            FacebookBox.Text = profile.Facebook;
            EnabledCheck.IsChecked = CommunityService.Enabled;
            CommunityButton.Visibility = string.IsNullOrWhiteSpace(CommunityService.CommunityUrl)
                ? Visibility.Collapsed : Visibility.Visible;

            UpdateFieldsState();
            ShowStats(CommunityService.CachedStats);

            // تحديث من الخادم عند كل فتح للنافذة (لا يكفي ما وصل صباحاً: قد يُقبل الاسم بعده)
            Loaded += async (_, _) =>
            {
                var stats = await CommunityService.PingAsync(force: true);
                if (stats != null) ShowStats(stats);
            };
        }

        private void ShowStats(CommunityService.Stats? stats)
        {
            if (!CommunityService.IsConfigured)
            {
                CountText.Text = "عدّاد الأطباء غير مفعّل في هذه النسخة";
                CountNote.Text = "";
            }
            else if (!CommunityService.Enabled)
            {
                CountText.Text = "المشاركة في عدّاد الأطباء متوقفة";
                CountNote.Text = "فعّل المشاركة في الأسفل لرؤية العدد وقائمة الأطباء.";
            }
            else if (stats == null)
            {
                CountText.Text = "لم تصل الإحصاءات بعد";
                CountNote.Text = "تحتاج اتصالاً بالإنترنت مرة واحدة على الأقل.";
            }
            else
            {
                CountText.Text = string.Format(Localization.Loc.T("عدد الأطباء المستخدمين للبرنامج: {0}"), stats.Doctors);
                CountNote.Text = string.Format(Localization.Loc.T("من شغّلوا البرنامج خلال آخر 30 يوماً · آخر تحديث {0}"),
                    stats.FetchedAt.ToString("yyyy/MM/dd HH:mm"));
            }

            var names = (CommunityService.Enabled ? stats?.Names : null) ?? Array.Empty<CommunityService.DoctorEntry>();
            NamesList.ItemsSource = names
                .Where(n => !string.IsNullOrWhiteSpace(n.Name))
                .Select(n => new DoctorRow(n))
                .ToList();
            NoNamesText.Visibility = names.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

            string status = (ShowNameCheck.IsChecked == true ? stats?.MyNameStatus : null) switch
            {
                "pending" => "⏳ اسمك بانتظار المراجعة، ويظهر في القائمة بعد قبوله.",
                "approved" => "✅ اسمك ظاهر في القائمة.",
                "rejected" => "❌ لم يُقبل الاسم. عدّله واحفظ لإعادة إرساله للمراجعة.",
                _ => "يظهر الاسم في القائمة بعد مراجعته. يمكنك إخفاؤه في أي وقت."
            };
            // الخادم يرفض الرقم المحلي (بدون رمز الدولة) والروابط لغير فيسبوك: ننبّه بدل أن يختفيا بصمت
            if (ShowNameCheck.IsChecked == true && stats != null && stats.MyNameStatus != "none")
            {
                if (!string.IsNullOrWhiteSpace(PhoneBox.Text) && !stats.MyPhoneSaved)
                    status += "\n" + Localization.Loc.T("⚠️ لم يُقبل رقم الهاتف: اكتبه مع رمز الدولة، مثل 00963912345678.");
                if (!string.IsNullOrWhiteSpace(FacebookBox.Text) && !stats.MyFacebookSaved)
                    status += "\n" + Localization.Loc.T("⚠️ لم يُقبل رابط فيسبوك: انسخ رابط صفحتك من فيسبوك نفسه.");
            }
            NameStatusText.Text = status;
        }

        /// <summary>سطر طبيب في القائمة، مع زري واتساب وفيسبوك إن وُجدا</summary>
        private sealed class DoctorRow
        {
            public DoctorRow(CommunityService.DoctorEntry entry)
            {
                Name = entry.Name;
                CityText = string.IsNullOrWhiteSpace(entry.City) ? "" : "· " + entry.City;
                string digits = new string((entry.Phone ?? "").Where(char.IsAsciiDigit).ToArray());
                WhatsAppUrl = digits.Length >= 7 ? "https://wa.me/" + digits : null;
                PhoneText = digits.Length >= 7 ? "+" + digits : null;
                Facebook = IsFacebookUrl(entry.Facebook) ? entry.Facebook : null;
            }

            public string? Name { get; }
            public string CityText { get; }
            public string? WhatsAppUrl { get; }
            public string? PhoneText { get; }
            public string? Facebook { get; }
            public Visibility WhatsAppVisibility => WhatsAppUrl != null ? Visibility.Visible : Visibility.Collapsed;
            public Visibility FacebookVisibility => Facebook != null ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>
        /// تحقق ثانٍ هنا (بعد الخادم): لا يُفتح من القائمة إلا رابط فيسبوك https أو رابط واتساب،
        /// فلا يستطيع أحد وضع رابط لموقع آخر بجانب اسمه
        /// </summary>
        private static bool IsFacebookUrl(string? url) =>
            Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
            && uri.Host.Equals("www.facebook.com", StringComparison.OrdinalIgnoreCase);

        private void ContactLink_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not FrameworkElement { Tag: string url }) return;
            bool allowed = IsFacebookUrl(url)
                || (Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
                    && uri.Host.Equals("wa.me", StringComparison.OrdinalIgnoreCase));
            if (!allowed) return;
            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch { }
        }

        private void UpdateFieldsState()
        {
            bool enabled = EnabledCheck.IsChecked == true;
            ShowNameCheck.IsEnabled = enabled;
            NameFields.IsEnabled = enabled && ShowNameCheck.IsChecked == true;
        }

        private void ShowName_Changed(object sender, RoutedEventArgs e) => UpdateFieldsState();

        private void Enabled_Changed(object sender, RoutedEventArgs e) => UpdateFieldsState();

        private async void Save_Click(object sender, RoutedEventArgs e)
        {
            bool showName = ShowNameCheck.IsChecked == true;
            if (showName && string.IsNullOrWhiteSpace(DoctorNameBox.Text))
            {
                MessageBox.Show("اكتب الاسم الذي تريد إظهاره، أو ألغِ تحديد «أظهر اسمي».", "تنبيه",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                DoctorNameBox.Focus();
                return;
            }

            string phone = PhoneBox.Text.Trim();
            string phoneDigits = new string(phone.Where(char.IsAsciiDigit).ToArray());
            if (showName && phone.Length > 0 &&
                (phoneDigits.Length < 7 || (phone.StartsWith('0') && !phone.StartsWith("00"))))
            {
                MessageBox.Show("اكتب رقم الهاتف مع رمز الدولة، مثل 00963912345678، أو اتركه فارغاً.", "تنبيه",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                PhoneBox.Focus();
                return;
            }

            var old = CommunityService.LoadProfile();
            bool wasEnabled = CommunityService.Enabled;
            var profile = new CommunityService.Profile
            {
                ShowName = showName,
                DoctorName = DoctorNameBox.Text.Trim(),
                City = CityBox.Text.Trim(),
                Phone = phone,
                Facebook = FacebookBox.Text.Trim()
            };
            bool enabled = EnabledCheck.IsChecked == true;

            // إيقاف المشاركة والاسم ظاهر: نحذف الاسم من الخادم أولاً، ثم لا اتصال بعدها
            if (!enabled && wasEnabled && old.ShowName)
                await CommunityService.RemoveNameAsync();

            CommunityService.SaveProfile(profile);
            CommunityService.Enabled = enabled;

            // إظهار/إخفاء/تعديل الاسم يُرسل فوراً حتى يُحذف الاسم من الخادم أو يُرسل للمراجعة دون انتظار الغد
            bool changed = old.ShowName != profile.ShowName || old.DoctorName != profile.DoctorName
                           || old.City != profile.City || old.Phone != profile.Phone
                           || old.Facebook != profile.Facebook || (enabled && !wasEnabled);
            if (enabled && changed)
            {
                var stats = await CommunityService.PingAsync(force: true);
                ShowStats(stats);
            }
            else
            {
                ShowStats(CommunityService.CachedStats);
            }

            if (enabled && changed && CommunityService.LastPingFailed)
            {
                MessageBox.Show("حُفظت الإعدادات على هذا الجهاز، لكن تعذّر الاتصال بالخادم الآن.\nسيُعاد الإرسال تلقائياً عند تشغيل البرنامج القادم وهو متصل بالإنترنت.",
                    "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            MessageBox.Show(enabled ? "تم حفظ الإعدادات." : "تم الحفظ. أُوقف كل اتصال بعدّاد الأطباء على هذا الجهاز.",
                "تم", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void Community_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(CommunityService.CommunityUrl)) return;
            MessageBox.Show("تذكير قبل المشاركة في المجموعة: أخفِ اسم المريض ووجهه وأي بيانات تعرّف به قبل نشر أي صورة أو حالة.",
                "مجتمع المستخدمين", MessageBoxButton.OK, MessageBoxImage.Information);
            try
            {
                Process.Start(new ProcessStartInfo(CommunityService.CommunityUrl) { UseShellExecute = true });
            }
            catch { }
        }
    }
}
