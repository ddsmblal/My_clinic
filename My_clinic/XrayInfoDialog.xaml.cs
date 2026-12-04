using My_clinic.Utils;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;

namespace My_clinic
{
    /// <summary>
    /// بيانات صورة الأشعة: النوع والسن (والاسم عند التعديل).
    /// تُستخدم بعد السحب والإفلات أو الإضافة، وعند تعديل صورة موجودة.
    /// </summary>
    public partial class XrayInfoDialog : Window
    {
        public string FileType { get; private set; } = "";
        public string? Tooth { get; private set; }
        public string FileName { get; private set; } = "";

        /// <param name="fileCount">عدد الصور المضافة (0 = تعديل صورة واحدة موجودة)</param>
        public XrayInfoDialog(int fileCount, string? fileType, string? tooth, string? fileName = null)
        {
            InitializeComponent();
            bool isEdit = fileCount == 0;

            TitleText.Text = isEdit ? "✏️ تعديل بيانات الصورة" : "🖼 إضافة صور أشعة";
            InfoText.Text = isEdit
                ? "عدّل الاسم أو النوع أو السن المرتبط بالصورة"
                : fileCount == 1 ? "صورة واحدة — حدد نوعها والسن (إن وُجد)" : $"{fileCount} صور — النوع والسن يُطبقان على كل الصور";

            TypeCombo.ItemsSource = PatientFilesManager.XrayTypes;
            TypeCombo.SelectedItem = PatientFilesManager.XrayTypes.Contains(fileType)
                ? fileType
                : string.IsNullOrWhiteSpace(tooth) ? "بانوراما" : "صورة ذروية";
            ToothBox.Text = tooth ?? "";

            if (isEdit)
            {
                NamePanel.Visibility = Visibility.Visible;
                NameBox.Text = System.IO.Path.GetFileNameWithoutExtension(fileName ?? "");
            }

            // السن يغيّر النوع الافتراضي (ذروية للسن، بانوراما بدونه) ما لم يختر المستخدم بنفسه
            bool userPicked = isEdit;
            TypeCombo.SelectionChanged += (_, __) => userPicked = true;
            ToothBox.TextChanged += (_, __) =>
            {
                if (userPicked) return;
                string want = string.IsNullOrWhiteSpace(ToothBox.Text) ? "بانوراما" : "صورة ذروية";
                if (!Equals(TypeCombo.SelectedItem, want))
                {
                    TypeCombo.SelectedItem = want;
                    userPicked = false; // التغيير برمجي وليس من المستخدم
                }
            };

            Loaded += (_, __) =>
            {
                if (isEdit) { NameBox.Focus(); NameBox.SelectAll(); }
                else { ToothBox.Focus(); ToothBox.SelectAll(); }
            };
        }

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            // السن: أرقام FDI صحيحة (11..48) مفصولة بفاصلة
            string toothText = ToothBox.Text.Trim();
            if (toothText.Length > 0)
            {
                var parts = Regex.Split(toothText, @"[\s,،\-]+").Where(p => p.Length > 0).ToList();
                bool valid = parts.All(p => int.TryParse(p, out int n) && n / 10 is >= 1 and <= 4 && n % 10 is >= 1 and <= 8);
                if (!valid || string.Join(",", parts).Length > 20)
                {
                    MessageBox.Show("يرجى إدخال رقم سن صحيح (11–48)، أو عدة أسنان مفصولة بفاصلة مثل 11,21.", "تنبيه",
                        MessageBoxButton.OK, MessageBoxImage.Warning);
                    ToothBox.Focus();
                    return;
                }
                toothText = string.Join(",", parts);
            }

            if (NamePanel.Visibility == Visibility.Visible && string.IsNullOrWhiteSpace(NameBox.Text))
            {
                MessageBox.Show("يرجى كتابة اسم الملف.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                NameBox.Focus();
                return;
            }

            FileType = TypeCombo.SelectedItem as string ?? "أخرى";
            Tooth = toothText.Length > 0 ? toothText : null;
            FileName = NameBox.Text.Trim();
            DialogResult = true;
        }
    }
}
