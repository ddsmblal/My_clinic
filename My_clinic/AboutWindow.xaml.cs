using System.Diagnostics;
using System.Windows;

namespace My_clinic
{
    public partial class AboutWindow : Window
    {
        // بيانات التواصل المعروضة في نافذة "حول"
        private const string Email = "dds.m.blal@gmail.com";
        private const string FacebookUrl = "https://www.facebook.com/alnawajidh";

        public AboutWindow()
        {
            InitializeComponent();
            VersionText.Text = $"الإصدار {Services.UpdateService.CurrentVersionText}";
            EmailRun.Text = Email;
            FacebookRun.Text = FacebookUrl;
            if (string.IsNullOrWhiteSpace(FacebookUrl))
                FacebookRow.Visibility = Visibility.Collapsed;
        }

        private void EmailLink_Click(object sender, RoutedEventArgs e) => OpenLink("mailto:" + Email);

        private async void CheckUpdates_Click(object sender, RoutedEventArgs e)
        {
            CheckUpdatesButton.IsEnabled = false;
            try { await UpdateWindow.CheckAndPromptAsync(this, silent: false); }
            finally { CheckUpdatesButton.IsEnabled = true; }
        }

        private void FacebookLink_Click(object sender, RoutedEventArgs e) => OpenLink(FacebookUrl);

        private static void OpenLink(string target)
        {
            try
            {
                Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show("تعذر فتح الرابط:\n" + ex.Message, "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }
}
