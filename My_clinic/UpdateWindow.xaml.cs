using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using My_clinic.Services;

namespace My_clinic
{
    /// <summary>
    /// نافذة التحديث: تعرض الإصدار الجديد وما الجديد، ثم عند الموافقة:
    /// نسخة احتياطية ← تنزيل ← تحقق من البصمة ← تشغيل التنصيب بصمت ← إغلاق البرنامج
    /// </summary>
    public partial class UpdateWindow : Window
    {
        private readonly UpdateInfo _info;
        private CancellationTokenSource? _cts;

        public UpdateWindow(UpdateInfo info)
        {
            InitializeComponent();
            _info = info;
            VersionText.Text = $"الإصدار الحالي: {UpdateService.CurrentVersionText}   ←   الإصدار الجديد: {info.Version}";
            NotesText.Text = string.IsNullOrWhiteSpace(info.Notes) ? "تحسينات وإصلاحات." : info.Notes;
        }

        /// <summary>
        /// فحص التحديثات. silent = عند بدء التشغيل (لا رسائل إلا إن وُجد تحديث).
        /// يدوياً (silent = false) تظهر نتيجة الفحص دائماً.
        /// </summary>
        public static async Task CheckAndPromptAsync(Window owner, bool silent)
        {
            UpdateInfo? info;
            try
            {
                info = await UpdateService.CheckAsync();
            }
            catch (Exception ex)
            {
                UpdateService.Log($"check failed: {ex.Message}");
                if (!silent)
                    MessageBox.Show("تعذر التحقق من التحديثات.\nتأكد من الاتصال بالإنترنت ثم حاول مجدداً.",
                        "التحديثات", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (info == null)
            {
                if (!silent)
                    MessageBox.Show($"✅ أنت تستخدم أحدث إصدار ({UpdateService.CurrentVersionText}).",
                        "التحديثات", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            if (!owner.IsVisible) return;
            new UpdateWindow(info) { Owner = owner }.ShowDialog();
        }

        private async void Update_Click(object sender, RoutedEventArgs e)
        {
            UpdateButton.IsEnabled = false;
            ProgressPanel.Visibility = Visibility.Visible;
            LaterButton.Content = "إلغاء";
            _cts = new CancellationTokenSource();

            try
            {
                // 1) نسخة احتياطية قبل أي شيء
                StatusText.Text = "جاري أخذ نسخة احتياطية من قاعدة البيانات…";
                DownloadProgress.IsIndeterminate = true;
                try
                {
                    var backup = App.ServiceProvider.GetRequiredService<AutoBackupService>();
                    string path = await backup.CreateImmediateBackupAsync();
                    UpdateService.Log($"backup before update: {path}");
                }
                catch (Exception ex)
                {
                    UpdateService.Log($"backup failed: {ex.Message}");
                    var answer = MessageBox.Show(
                        $"تعذر أخذ نسخة احتياطية:\n{ex.Message}\n\nهل تريد متابعة التحديث بدون نسخة احتياطية؟",
                        "تنبيه", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
                    if (answer != MessageBoxResult.Yes) { ResetUi(); return; }
                }

                // 2) التنزيل والتحقق
                StatusText.Text = "جاري تنزيل التحديث…";
                DownloadProgress.IsIndeterminate = false;
                var progress = new Progress<double>(p =>
                {
                    DownloadProgress.Value = p;
                    StatusText.Text = $"جاري تنزيل التحديث… {p:P0}";
                });
                string setup = await UpdateService.DownloadAsync(_info, progress, _cts.Token);

                // 3) التشغيل وإغلاق البرنامج حتى يستطيع التنصيب استبدال ملفاته
                StatusText.Text = "جاري تثبيت التحديث، سيُعاد فتح البرنامج تلقائياً…";
                UpdateService.RunInstaller(setup);
                Application.Current.Shutdown();
            }
            catch (OperationCanceledException)
            {
                ResetUi();
            }
            catch (Exception ex)
            {
                UpdateService.Log($"update failed: {ex}");
                MessageBox.Show($"تعذر إكمال التحديث:\n{ex.Message}", "خطأ",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                ResetUi();
            }
        }

        private void ResetUi()
        {
            UpdateButton.IsEnabled = true;
            ProgressPanel.Visibility = Visibility.Collapsed;
            DownloadProgress.IsIndeterminate = false;
            DownloadProgress.Value = 0;
            LaterButton.Content = "لاحقاً";
        }

        private void Later_Click(object sender, RoutedEventArgs e)
        {
            if (_cts != null && !_cts.IsCancellationRequested && !UpdateButton.IsEnabled)
            {
                _cts.Cancel(); // إلغاء التنزيل
                return;
            }
            Close();
        }
    }
}
