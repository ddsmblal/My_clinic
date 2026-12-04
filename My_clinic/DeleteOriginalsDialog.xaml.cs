using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;

namespace My_clinic
{
    /// <summary>
    /// تأكيد حذف الصور الأصلية بعد إفلاتها في صفحة المريض، مع خيار "لا تسألني مجدداً"
    /// </summary>
    public partial class DeleteOriginalsDialog : Window
    {
        /// <summary>true = احذف، false = احتفظ</summary>
        public bool DeleteChosen { get; private set; }

        /// <summary>اختار المستخدم تذكّر القرار</summary>
        public bool DontAskAgain => DontAskCheck.IsChecked == true;

        public DeleteOriginalsDialog(IReadOnlyList<string> files, int skippedCount)
        {
            InitializeComponent();

            MessageText.Text = files.Count == 1
                ? "تمت إضافة الصورة إلى ملف المريض.\nهل تريد حذف الصورة الأصلية من مكانها؟"
                : $"تمت إضافة {files.Count} صور إلى ملف المريض.\nهل تريد حذف الصور الأصلية من مكانها؟";

            FilesText.Text = string.Join("\n", files.Take(6).Select(Path.GetFileName))
                             + (files.Count > 6 ? $"\n... (+{files.Count - 6})" : "");

            if (skippedCount > 0)
            {
                SkippedText.Text = $"⚠ {skippedCount} من الصور على قرص CD أو للقراءة فقط، ولا يمكن حذفها (ستبقى كما هي).";
                SkippedText.Visibility = Visibility.Visible;
            }
        }

        private void Delete_Click(object sender, RoutedEventArgs e)
        {
            DeleteChosen = true;
            DialogResult = true;
        }

        private void Keep_Click(object sender, RoutedEventArgs e)
        {
            DeleteChosen = false;
            DialogResult = true;
        }
    }
}
