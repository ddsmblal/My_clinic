using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace My_clinic
{
    /// <summary>
    /// نافذة صغيرة لإضافة معالجة وتكلفتها لسن محدد مباشرة من خريطة الأسنان (بالزر الأيمن)
    /// </summary>
    public partial class QuickTreatmentDialog : Window
    {
        public class CatalogItem
        {
            public string Name { get; set; } = "";
            public decimal Price { get; set; }
            public string Code { get; set; } = "";
            public string Display => $"{Name} - {Price:N0}";
        }

        public string TreatmentName { get; private set; } = "";
        public decimal Price { get; private set; }
        public string TreatmentCode { get; private set; } = "";

        public QuickTreatmentDialog(IReadOnlyList<int> teeth, int cycle, IEnumerable<CatalogItem> catalog)
        {
            InitializeComponent();
            if (teeth.Count == 1)
            {
                TitleText.Text = $"🦷 إضافة معالجة للسن {teeth[0]}";
                CycleText.Text = $"ستُضاف المعالجة إلى الدورة رقم {cycle}";
            }
            else
            {
                // عدة أسنان محددة بـ Ctrl: صف معالجة لكل سن بنفس التكلفة
                TitleText.Text = $"🦷 إضافة معالجة للأسنان {string.Join("، ", teeth)}";
                CycleText.Text = $"ستُضاف المعالجة لكل سن ({teeth.Count} أسنان) في الدورة رقم {cycle} - التكلفة لكل سن";
            }
            TreatmentCombo.ItemsSource = catalog.ToList();
            Loaded += (_, __) => TreatmentCombo.Focus();
        }

        private void TreatmentCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            // TextSearch.TextPath="Name" يعرض الاسم فقط في خانة الكتابة
            if (TreatmentCombo.SelectedItem is CatalogItem item)
                PriceBox.Text = item.Price.ToString("0.##");
        }

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            string name = TreatmentCombo.Text?.Trim() ?? "";
            if (string.IsNullOrWhiteSpace(name))
            {
                MessageBox.Show("يرجى اختيار أو كتابة اسم المعالجة.", "تنبيه",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                TreatmentCombo.Focus();
                return;
            }

            string priceText = PriceBox.Text.Trim().Replace(",", "");
            if (!decimal.TryParse(priceText, out decimal price) || price < 0)
            {
                MessageBox.Show("يرجى إدخال تكلفة صحيحة.", "تنبيه",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                PriceBox.Focus();
                PriceBox.SelectAll();
                return;
            }

            // الكود يُؤخذ من القائمة فقط إذا كان الاسم مطابقاً لمعالجة موجودة (لتلوين صورة السن)
            var match = (TreatmentCombo.ItemsSource as IEnumerable<CatalogItem>)?
                .FirstOrDefault(c => c.Name == name);

            TreatmentName = name;
            Price = price;
            TreatmentCode = match?.Code ?? "";
            DialogResult = true;
        }
    }
}
