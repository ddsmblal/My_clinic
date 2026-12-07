using System;
using System.Diagnostics;
using System.IO;
using System.Windows;

namespace My_clinic
{
    /// <summary>
    /// نافذة دليل الاستخدام: تعرض الصفحة المضمّنة Help/UserGuide.html.
    /// تُفتح من قائمة "مساعدة" أو بزر F1 في النافذة الرئيسية.
    /// </summary>
    public partial class UserGuideWindow : Window
    {
        private const string ResourceName = "My_clinic.Help.UserGuide.html";

        public UserGuideWindow()
        {
            InitializeComponent();
            Loaded += (_, _) =>
            {
                string? html = LoadGuideHtml();
                if (html == null)
                {
                    MessageBox.Show("تعذر تحميل دليل الاستخدام.", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                    Close();
                    return;
                }
                GuideBrowser.NavigateToString(html);
            };
        }

        private static string? LoadGuideHtml()
        {
            using var stream = typeof(UserGuideWindow).Assembly.GetManifestResourceStream(ResourceName);
            if (stream == null) return null;
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }

        private void Print_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                // أمر الطباعة في محرك الصفحة نفسه (يتيح أيضاً الحفظ PDF عبر طابعة Microsoft Print to PDF)
                GuideBrowser.InvokeScript("doPrint"); // دالة معرّفة داخل الصفحة
            }
            catch (Exception ex)
            {
                MessageBox.Show("تعذرت الطباعة: " + ex.Message, "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void OpenInBrowser_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                string? html = LoadGuideHtml();
                if (html == null) return;
                string path = Path.Combine(Path.GetTempPath(), "MyClinic_UserGuide.html");
                File.WriteAllText(path, html);
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show("تعذر فتح الدليل في المتصفح: " + ex.Message, "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void Close_Click(object sender, RoutedEventArgs e) => Close();
    }
}
