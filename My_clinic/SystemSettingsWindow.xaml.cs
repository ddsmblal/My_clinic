using CustomSelectFileDlg;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using My_clinic.Models;
using System;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
namespace My_clinic
{
    public partial class SystemSettingsWindow : Window
    {
        private ClinicContext _context;

        public SystemSettingsWindow()
        {
            InitializeComponent();
            _context = App.ServiceProvider.GetService<ClinicContext>();
            // إنشاء جداول التقويم/اللثة/إعادة التأهيل إن لم تكن موجودة
            My_clinic.Helpers.CatalogSchemaHelper.EnsureExtraCatalogs(_context!);
            LoadAllLists();
            this.Closed += Window_Closed;
        }
        private void Window_Closed(object sender, EventArgs e)
        {
            List1Grid.ItemsSource = null;
            List2Grid.ItemsSource = null;
            List3Grid.ItemsSource = null;
            List4Grid.ItemsSource = null;
            List5Grid.ItemsSource = null;
            List6Grid.ItemsSource = null;
            List7Grid.ItemsSource = null;
            List8Grid.ItemsSource = null;
            
            //_context?.Dispose();
        }

        // تحميل كل القوائم دفعة واحدة
        private void LoadAllLists()
        {
            try
            {
                // تحديث ترجمات أسماء المعالجات بعد أي حفظ/حذف
                My_clinic.Helpers.CatalogSchemaHelper.EnsureEnglishNames(_context);
                List1Grid.ItemsSource = new BindingList<List1>(_context.List1s.ToList());
                List2Grid.ItemsSource = new BindingList<List2>(_context.List2s.ToList());
                List3Grid.ItemsSource = new BindingList<List3>(_context.List3s.ToList());
                List4Grid.ItemsSource = new BindingList<List4>(_context.List4s.ToList());
                List5Grid.ItemsSource = new BindingList<List5>(_context.List5s.ToList());
                List6Grid.ItemsSource = new BindingList<List6>(_context.List6s.ToList());
                List7Grid.ItemsSource = new BindingList<List7>(_context.List7s.ToList());
                List8Grid.ItemsSource = new BindingList<List8>(_context.List8s.ToList());
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ أثناء تحميل البيانات: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
        // أضفها أعلى الملف (إن لم تكن مضافة)

        // متوفر افتراضياً في مشروعك

private void TreatmentCodeText_MouseDown(object sender, MouseButtonEventArgs e)
    {
        var tb = sender as TextBlock;
        if (tb == null) return;

        var row = tb.DataContext;

        var dialog = new OpenFileDialog
        {
            Filter = Localization.Loc.T("أي ملف|*.*"),
            Title = Localization.Loc.T("اختر ملفاً داخل المجلد المطلوب اعتباره كود معالجة"),
            CheckFileExists = true,
            CheckPathExists = true,
            InitialDirectory = AppDomain.CurrentDomain.BaseDirectory
        };

        if (dialog.ShowDialog() == true)
        {
            // المسار الكامل للملف
            string selectedFilePath = dialog.FileName;
            // اسم المجلد الحاوي (الكود المرغوب)
            string folderName = System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(selectedFilePath));

            switch (row)
            {
                case List1 l1:
                    l1.TreatmentCode = folderName;
                    break;
                case List2 l2:
                    l2.TreatmentCode = folderName;
                    break;
                case List3 l3:
                    l3.TreatmentCode = folderName;
                    break;
                case List4 l4:
                    l4.TreatmentCode = folderName;
                    break;
                case List5 l5:
                    l5.TreatmentCode = folderName;
                    break;
                case List6 l6:
                    l6.TreatmentCode = folderName;
                    break;
                case List7 l7:
                    l7.TreatmentCode = folderName;
                    break;
                case List8 l8:
                    l8.TreatmentCode = folderName;
                    break;
            }

            _context.SaveChanges();
            LoadAllLists();
        }
    }



    // إضافة عنصر جديد لقائمة معينة
    private void AddNew<T>(DbSet<T> dbSet, DataGrid grid) where T : class, new()
        {
            try
            {
                var newItem = new T();
                dbSet.Add(newItem);
                _context.SaveChanges();

                LoadAllLists();
                grid.SelectedItem = newItem;
                grid.ScrollIntoView(newItem);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ أثناء الإضافة: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                ReloadDbContext();
            }
        }

        // حفظ التعديلات (أو إضافة تعديل جديد)
        private void SaveEdit<T>(DbSet<T> dbSet, DataGrid grid) where T : class
        {
            try
            {
                if (grid.SelectedItem is T item)
                {
                    // تحقق من صحة البيانات (مثال للقائمة الأولى)
                    if (item is List1 l1 && (string.IsNullOrWhiteSpace(l1.Name) || l1.Price == null))
                    {
                        MessageBox.Show("يرجى إدخال اسم المعالجة والسعر", "تنبيه", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }
                    // تكرار الشرط أعلاه للقوائم الأخرى حسب حاجتك

                    _context.SaveChanges();
                    LoadAllLists();
                    MessageBox.Show("تم الحفظ بنجاح", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ أثناء الحفظ: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                ReloadDbContext();
            }
        }

        // حذف العنصر المحدد
        private void DeleteSelected<T>(DbSet<T> dbSet, DataGrid grid) where T : class
        {
            try
            {
                if (grid.SelectedItem is T item)
                {
                    var confirm = MessageBox.Show("هل أنت متأكد من حذف هذا العنصر؟", "تأكيد الحذف", MessageBoxButton.YesNo, MessageBoxImage.Question);
                    if (confirm == MessageBoxResult.Yes)
                    {
                        dbSet.Remove(item);
                        _context.SaveChanges();
                        LoadAllLists();
                        MessageBox.Show("تم الحذف بنجاح", "نجاح", MessageBoxButton.OK, MessageBoxImage.Information);
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ أثناء الحذف: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                ReloadDbContext();
            }
        }

        // إعادة تحميل الكونتكست في حال حدوث أخطاء
        private void ReloadDbContext()
        {
            _context?.Dispose();
            _context = App.ServiceProvider.GetService<ClinicContext>();
        }

        // List1
        private void AddList1Btn_Click(object sender, RoutedEventArgs e) => AddNew(_context.List1s, List1Grid);
        private void SaveList1Btn_Click(object sender, RoutedEventArgs e)
        {
            List1Grid.CommitEdit(DataGridEditingUnit.Row, true);
            List1Grid.CommitEdit();
            SaveEdit(_context.List1s, List1Grid);
        }
        private void DeleteList1Btn_Click(object sender, RoutedEventArgs e) => DeleteSelected(_context.List1s, List1Grid);

        // List2
        private void AddList2Btn_Click(object sender, RoutedEventArgs e) => AddNew(_context.List2s, List2Grid);
        private void SaveList2Btn_Click(object sender, RoutedEventArgs e)
        {
            List2Grid.CommitEdit(DataGridEditingUnit.Row, true);
            List2Grid.CommitEdit();
            SaveEdit(_context.List2s, List2Grid);
        }
        private void DeleteList2Btn_Click(object sender, RoutedEventArgs e) => DeleteSelected(_context.List2s, List2Grid);

        // List3
        private void AddList3Btn_Click(object sender, RoutedEventArgs e) => AddNew(_context.List3s, List3Grid);
        private void SaveList3Btn_Click(object sender, RoutedEventArgs e)
        {
            List3Grid.CommitEdit(DataGridEditingUnit.Row, true);
            List3Grid.CommitEdit();
            SaveEdit(_context.List3s, List3Grid);
        }
        private void DeleteList3Btn_Click(object sender, RoutedEventArgs e) => DeleteSelected(_context.List3s, List3Grid);

        // List4
        private void AddList4Btn_Click(object sender, RoutedEventArgs e) => AddNew(_context.List4s, List4Grid);
        private void SaveList4Btn_Click(object sender, RoutedEventArgs e)
        {
            List4Grid.CommitEdit(DataGridEditingUnit.Row, true);
            List4Grid.CommitEdit();
            SaveEdit(_context.List4s, List4Grid);
        }
        private void DeleteList4Btn_Click(object sender, RoutedEventArgs e) => DeleteSelected(_context.List4s, List4Grid);

        // List5
        private void AddList5Btn_Click(object sender, RoutedEventArgs e) => AddNew(_context.List5s, List5Grid);
        private void SaveList5Btn_Click(object sender, RoutedEventArgs e)
        {
            List5Grid.CommitEdit(DataGridEditingUnit.Row, true);
            List5Grid.CommitEdit();
            SaveEdit(_context.List5s, List5Grid);
        }
        private void DeleteList5Btn_Click(object sender, RoutedEventArgs e) => DeleteSelected(_context.List5s, List5Grid);

        // List6
        private void AddList6Btn_Click(object sender, RoutedEventArgs e) => AddNew(_context.List6s, List6Grid);
        private void SaveList6Btn_Click(object sender, RoutedEventArgs e)
        {
            List6Grid.CommitEdit(DataGridEditingUnit.Row, true);
            List6Grid.CommitEdit();
            SaveEdit(_context.List6s, List6Grid);
        }
        private void DeleteList6Btn_Click(object sender, RoutedEventArgs e) => DeleteSelected(_context.List6s, List6Grid);

        // List7
        private void AddList7Btn_Click(object sender, RoutedEventArgs e) => AddNew(_context.List7s, List7Grid);
        private void SaveList7Btn_Click(object sender, RoutedEventArgs e)
        {
            List7Grid.CommitEdit(DataGridEditingUnit.Row, true);
            List7Grid.CommitEdit();
            SaveEdit(_context.List7s, List7Grid);
        }
        private void DeleteList7Btn_Click(object sender, RoutedEventArgs e) => DeleteSelected(_context.List7s, List7Grid);

        // List8
        private void AddList8Btn_Click(object sender, RoutedEventArgs e) => AddNew(_context.List8s, List8Grid);
        private void SaveList8Btn_Click(object sender, RoutedEventArgs e)
        {
            List8Grid.CommitEdit(DataGridEditingUnit.Row, true);
            List8Grid.CommitEdit();
            SaveEdit(_context.List8s, List8Grid);
        }
        private void DeleteList8Btn_Click(object sender, RoutedEventArgs e) => DeleteSelected(_context.List8s, List8Grid);

        // إغلاق النافذة بشكل آمن
        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            _context?.Dispose();
            this.Close();
        }
    }
}
