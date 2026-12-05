using System.Collections;
using System.Windows;
using System.Windows.Controls;

namespace My_clinic
{
    /// <summary>
    /// تعديل أو إضافة صنف في قوائم الأسعار (الاسم + السعر + أيقونة الخريطة)
    /// من صفحة "معالجات جديدة" مباشرة؛ الحفظ يتم في جداول الإعدادات العامة
    /// </summary>
    public partial class CatalogItemDialog : Window
    {
        private readonly int _maxNameLength;

        public string ItemName { get; private set; } = "";
        public string? ItemNameEn { get; private set; }
        public int Price { get; private set; }
        public object? SelectedIcon => IconCombo.SelectedItem;

        /// <param name="icons">خيارات الأيقونات (يُعرض كل خيار بقالب iconTemplate)</param>
        public CatalogItemDialog(string listTitle, bool isNew, string name, int price, int maxNameLength,
                                 IEnumerable icons, object? selectedIcon, DataTemplate iconTemplate, string? nameEn = null)
        {
            InitializeComponent();
            _maxNameLength = maxNameLength;
            TitleText.Text = isNew ? "➕ إضافة صنف جديد" : "✏️ تعديل اسم المعالجة وسعرها";
            ListText.Text = $"القائمة: {listTitle}";
            NameBox.Text = name;
            NameBox.MaxLength = maxNameLength;
            NameEnBox.Text = nameEn ?? "";
            PriceBox.Text = price.ToString("N0");
            IconCombo.ItemTemplate = iconTemplate;
            IconCombo.ItemsSource = icons;
            IconCombo.SelectedItem = selectedIcon;
            Loaded += (_, __) => { NameBox.Focus(); NameBox.SelectAll(); };
        }

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            string name = NameBox.Text.Trim();
            if (name.Length == 0)
            {
                MessageBox.Show("يرجى كتابة اسم المعالجة.", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                NameBox.Focus();
                return;
            }
            if (name.Length > _maxNameLength)
            {
                MessageBox.Show($"اسم المعالجة طويل، الحد الأقصى {_maxNameLength} حرفاً.", "تنبيه",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                NameBox.Focus();
                return;
            }

            string priceText = PriceBox.Text.Trim().Replace(",", "");
            if (priceText.Length == 0) priceText = "0";
            if (!int.TryParse(priceText, out int price) || price < 0)
            {
                MessageBox.Show("يرجى إدخال سعر صحيح (رقم صحيح بدون كسور).", "تنبيه",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                PriceBox.Focus();
                PriceBox.SelectAll();
                return;
            }

            ItemName = name;
            ItemNameEn = string.IsNullOrWhiteSpace(NameEnBox.Text) ? null : NameEnBox.Text.Trim();
            Price = price;
            DialogResult = true;
        }
    }
}
