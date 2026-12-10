using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using My_clinic.Models;
using My_clinic.Services;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace My_clinic
{
    public partial class MainWindow : Window
    {
        private List<Info> allPatients = new List<Info>();
        private Info? selectedPatient;
        private List<CurrentTreat> currentTreats = new List<CurrentTreat>();
        private List<Treatment> treatments = new List<Treatment>();
        private bool isEditMode = false;
        private System.Windows.Threading.DispatcherTimer? nameCheckTimer; // مؤقت للتحقق من الأسماء

        public MainWindow()
        {

            InitializeComponent();
            LanguageMenuItem.Header = Localization.Loc.IsEnglish ? "🌐 العربية" : "🌐 English";

            // ضبط حالة ReadOnly للحقول في البداية مع التأكد من ظهور النص
            SetAllFieldsReadOnlyWithVisibleText();

            // التأكد من حالة الأزرار الأولية
            try
            {
                if (SaveButton != null)
                    SaveButton.IsEnabled = false;
            }
            catch { }

            LoadPatients();
            // العودة للنافذة الرئيسية (مثلاً من ملف مريض ما زال مفتوحاً سُجّلت فيه جلسة):
            // نعيد قراءة الجلسات والمعالجات حتى تظهر زيارة اليوم دون انتظار إغلاق ملف المريض
            Activated += (_, _) =>
            {
                ReloadVisitData();
                RefreshVisitDashboard();
                RefreshVisitActivity();
            };

            // الجولة التعريفية المصورة: مرة واحدة في أول تشغيل على الجهاز، بعد ظهور النافذة الرئيسية
            Loaded += (_, _) =>
            {
                if (TipsWindow.WasShown) return;
                Dispatcher.BeginInvoke(() => new TipsWindow(firstRun: true) { Owner = this }.ShowDialog(),
                    System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            };

            // عدّاد الأطباء: إشارة يومية صغيرة بعد ظهور النافذة (لا تؤخر الإقلاع، ولا رسائل عند الفشل)
            Loaded += async (_, _) =>
            {
                ShowDoctorsBadge(Services.CommunityService.CachedStats);
                await Task.Delay(TimeSpan.FromSeconds(8));
                ShowDoctorsBadge(await Services.CommunityService.PingAsync());
            };

            // فحص التحديثات في الخلفية بعد ظهور النافذة بثوانٍ (لا يؤخر الإقلاع، وبلا رسائل إن لم يوجد تحديث)
            Loaded += async (_, _) =>
            {
                await Task.Delay(TimeSpan.FromSeconds(5));
                await UpdateWindow.CheckAndPromptAsync(this, silent: true);
            };

            // حفظ/إلغاء موعد من صفحة المريض يحدّث "الزيارات القادمة" فوراً دون انتظار إغلاقها
            Helpers.NextVisitHelper.Saved += OnNextVisitSaved;
            Closed += (_, _) => Helpers.NextVisitHelper.Saved -= OnNextVisitSaved;

            SearchBox.TextChanged += (s, e) => UpdateFilter();
            FirstNameOnlyCheck.Checked += (s, e) => HandleCheck(FirstNameOnlyCheck);
            FullNameStartsWithCheck.Checked += (s, e) => HandleCheck(FullNameStartsWithCheck);
            ContainsAnywhereCheck.Checked += (s, e) => HandleCheck(ContainsAnywhereCheck);

            // إضافة مراقبة تغيير الأسماء للتحقق الفوري
            FnameBox.TextChanged += NameFields_TextChanged;
            MidnameBox.TextChanged += NameFields_TextChanged;
            LastnameBox.TextChanged += NameFields_TextChanged;
        }

        // دالة جديدة لضبط جميع الحقول كـ ReadOnly مع ضمان ظهور النص
        private void SetAllFieldsReadOnlyWithVisibleText()
        {
            // تعيين ReadOnly
            FnameBox.IsReadOnly = true;
            MidnameBox.IsReadOnly = true;
            LastnameBox.IsReadOnly = true;
            AgeBox.IsReadOnly = true;
            GenderCombo.IsEnabled = false; // تعطيل ComboBox بدلاً من ReadOnly
            MobileBox.IsReadOnly = true;
            LinephoneBox.IsReadOnly = true;
            AddressBox.IsReadOnly = true;
            HealthBox.IsReadOnly = true;
            VisitDateBox.IsReadOnly = true;
            NextVisitBox.IsEnabled = false;
            CycleEditBox.IsReadOnly = true;

            // ضمان ظهور النص بلون واضح
            SetTextVisibility();
        }

        private void SetTextVisibility()
        {
            // ضبط لون النص لضمان الوضوح
            var blackBrush = new SolidColorBrush(Color.FromRgb(17, 24, 39));

            FnameBox.Foreground = blackBrush;
            MidnameBox.Foreground = blackBrush;
            LastnameBox.Foreground = blackBrush;
            AgeBox.Foreground = blackBrush;
            GenderCombo.Foreground = blackBrush; // تحديث لـ ComboBox
            MobileBox.Foreground = blackBrush;
            LinephoneBox.Foreground = blackBrush;
            AddressBox.Foreground = blackBrush;
            HealthBox.Foreground = blackBrush;
            VisitDateBox.Foreground = blackBrush;
            CycleEditBox.Foreground = blackBrush;
        }

        #region Theme Management - إدارة الثيمات

        private void MedicalBlueTheme_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                ApplyMedicalBlueTheme();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في تطبيق الثيم: {ex.Message}");
            }
        }

        private void MedicalGreenTheme_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                ApplyMedicalGreenTheme();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في تطبيق الثيم: {ex.Message}");
            }
        }

        private void DarkTheme_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                ApplyDarkTheme();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في تطبيق الثيم: {ex.Message}");
            }
        }

        private void LightTheme_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                ApplyLightTheme();
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في تطبيق الثيم: {ex.Message}");
            }
        }

        private void ApplyMedicalBlueTheme()
        {
            this.Background = new SolidColorBrush(Color.FromRgb(248, 250, 251));
            ChangeTextBoxColors("#FFFFFF", "#E5E7EB", "#2563EB", "#111827");
            ChangeUIColors("#FFFFFF", "#E5E7EB", "#2563EB", "#EFF6FF", "#ECFDF5");
            FixButtonColors("#2563EB", "#059669");
            ChangeFinancialSectionColors("#EFF6FF", "#6B7280", "#059669", "#2563EB", "#DC2626");
            SetTextVisibility(); // ضمان ظهور النص بعد تغيير الثيم
            MessageBox.Show("تم تطبيق الثيم الأزرق الطبي!", "نجح", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void ApplyMedicalGreenTheme()
        {
            this.Background = new SolidColorBrush(Color.FromRgb(240, 253, 244));
            ChangeTextBoxColors("#FFFFFF", "#D1FAE5", "#059669", "#111827");
            ChangeUIColors("#FFFFFF", "#D1FAE5", "#059669", "#ECFDF5", "#EFF6FF");
            FixButtonColors("#059669", "#2563EB");
            ChangeFinancialSectionColors("#ECFDF5", "#6B7280", "#059669", "#10B981", "#DC2626");
            SetTextVisibility(); // ضمان ظهور النص بعد تغيير الثيم
            MessageBox.Show("تم تطبيق الثيم الأخضر الطبي!", "نجح", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void ApplyDarkTheme()
        {
            this.Background = new SolidColorBrush(Color.FromRgb(17, 24, 39));
            ChangeTextBoxColors("#1F2937", "#374151", "#3B82F6", "#F9FAFB");
            ChangeUIColors("#1F2937", "#374151", "#3B82F6", "#1F2937", "#374151");
            FixButtonColors("#3B82F6", "#10B981");
            ChangeFinancialSectionColors("#374151", "#D1D5DB", "#10B981", "#3B82F6", "#EF4444");
            SetTextVisibility(); // ضمان ظهور النص بعد تغيير الثيم
            MessageBox.Show("تم تطبيق الثيم المظلم!", "نجح", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void ApplyLightTheme()
        {
            this.Background = new SolidColorBrush(Colors.White);
            ChangeTextBoxColors("#FFFFFF", "#D1D5DB", "#4F46E5", "#111827");
            ChangeUIColors("#FFFFFF", "#D1D5DB", "#4F46E5", "#F5F3FF", "#F0FDF4");
            FixButtonColors("#4F46E5", "#059669");
            ChangeFinancialSectionColors("#F5F3FF", "#6B7280", "#059669", "#4F46E5", "#DC2626");
            SetTextVisibility(); // ضمان ظهور النص بعد تغيير الثيم
            MessageBox.Show("تم تطبيق الثيم الفاتح الكلاسيكي!", "نجح", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        private void ChangeFinancialSectionColors(string backgroundColor, string textColor, string totalColor, string paidColor, string remainingColor)
        {
            try
            {
                var borders = FindVisualChildren<Border>(this);
                foreach (var border in borders)
                {
                    if (border != null && border.Background != null)
                    {
                        var brush = border.Background as SolidColorBrush;
                        if (brush != null &&
                            (brush.Color.ToString() == "#FFECFDF5" ||
                             brush.Color.ToString() == "#FFEFF6FF" ||
                             brush.Color.ToString() == "#FF374151" ||
                             brush.Color.ToString() == "#FFF5F3FF"))
                        {
                            border.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(backgroundColor));
                        }
                    }
                }

                if (TotalAmountText != null)
                {
                    TotalAmountText.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(totalColor));
                }

                if (PaidAmountText != null)
                {
                    PaidAmountText.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(paidColor));
                }

                if (RemainingAmountText != null)
                {
                    RemainingAmountText.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(remainingColor));
                }

                var textBlocks = FindVisualChildren<TextBlock>(this);
                foreach (var textBlock in textBlocks)
                {
                    if (textBlock != null && textBlock.FontSize == 12 && textBlock.FontWeight == FontWeights.SemiBold)
                    {
                        if (Localization.Loc.Is(textBlock.Text, "المبلغ الكلي") || Localization.Loc.Is(textBlock.Text, "المدفوع") || Localization.Loc.Is(textBlock.Text, "الباقي"))
                        {
                            textBlock.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(textColor));
                        }
                    }
                }

            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في تغيير ألوان قسم المبالغ: {ex.Message}");
            }
        }

        private void FixButtonColors(string primaryColor, string secondaryColor)
        {
            try
            {
                if (AddPatientButton != null)
                {
                    AddPatientButton.Content = new TextBlock
                    {
                        Text = "➕ إضافة مريض جديد",
                        Foreground = new SolidColorBrush(Colors.White),
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center,
                        FontSize = 14,
                        FontWeight = FontWeights.SemiBold
                    };
                    AddPatientButton.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(primaryColor));
                    AddPatientButton.BorderThickness = new Thickness(0);
                }

                if (SaveButton != null)
                {
                    SaveButton.Content = new TextBlock
                    {
                        Text = "💾 حفظ",
                        Foreground = new SolidColorBrush(Colors.White),
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center,
                        FontSize = 14,
                        FontWeight = FontWeights.SemiBold
                    };
                    SaveButton.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(secondaryColor));
                    SaveButton.BorderThickness = new Thickness(0);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في إصلاح الأزرار: {ex.Message}");
            }
        }

        private void ChangeTextBoxColors(string background, string borderColor, string focus, string textColor = "#111827")
        {
            try
            {
                var textBoxes = FindVisualChildren<TextBox>(this);

                foreach (var textBox in textBoxes)
                {
                    if (textBox != null)
                    {
                        textBox.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(background));
                        textBox.BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(borderColor));
                        textBox.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(textColor));
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في تغيير ألوان الحقول: {ex.Message}");
            }
        }

        private void ChangeUIColors(string background, string borderColor, string primary, string lightPrimary, string lightSecondary)
        {
            try
            {
                var menus = FindVisualChildren<Menu>(this);
                foreach (var menu in menus)
                {
                    if (menu != null)
                    {
                        menu.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(background));
                        menu.BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(borderColor));
                    }
                }

                var borders = FindVisualChildren<Border>(this);
                foreach (var borderElement in borders)
                {
                    if (borderElement != null)
                    {
                        if (borderElement.Background is SolidColorBrush brush &&
                            (brush.Color == Colors.White || brush.Color == Color.FromRgb(255, 255, 255)))
                        {
                            borderElement.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(background));
                        }

                        if (borderElement.BorderBrush != null)
                        {
                            borderElement.BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(borderColor));
                        }
                    }
                }

                var groupBoxes = FindVisualChildren<GroupBox>(this);
                foreach (var groupBox in groupBoxes)
                {
                    if (groupBox != null)
                    {
                        groupBox.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(background));
                        groupBox.BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(borderColor));
                    }
                }

                var listBoxes = FindVisualChildren<ListBox>(this);
                foreach (var listBox in listBoxes)
                {
                    if (listBox != null)
                    {
                        listBox.Background = new SolidColorBrush((Color)ColorConverter.ConvertFromString(background));
                        listBox.BorderBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(borderColor));
                    }
                }

                var textBlocks = FindVisualChildren<TextBlock>(this);
                foreach (var textBlock in textBlocks)
                {
                    if (textBlock != null && textBlock.FontWeight == FontWeights.SemiBold)
                    {
                        textBlock.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(primary));
                    }
                }

            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في تغيير ألوان الواجهة: {ex.Message}");
            }
        }

        private static IEnumerable<T> FindVisualChildren<T>(DependencyObject? depObj) where T : DependencyObject
        {
            if (depObj != null)
            {
                for (int i = 0; i < VisualTreeHelper.GetChildrenCount(depObj); i++)
                {
                    DependencyObject child = VisualTreeHelper.GetChild(depObj, i);
                    if (child != null && child is T)
                    {
                        yield return (T)child;
                    }

                    foreach (T childOfChild in FindVisualChildren<T>(child))
                    {
                        yield return childOfChild;
                    }
                }
            }
        }

        #endregion

        #region Original Methods - الدوال الأصلية

        private void AddPatientButton_Click(object sender, RoutedEventArgs e)
        {
            FileNumberBox.Text = "";
            FnameBox.Text = "";
            MidnameBox.Text = "";
            LastnameBox.Text = "";
            AgeBox.Text = "";
            GenderCombo.SelectedItem = null; // مسح اختيار ComboBox
            MobileBox.Text = "";
            LinephoneBox.Text = "";
            AddressBox.Text = "";
            HealthBox.Text = "";
            VisitDateBox.Text = DateTime.Now.ToString("yyyy/MM/dd");
            NextVisitBox.PatientId = 0;   // مريض جديد: كل المواعيد المحجوزة تُعد تضارباً
            NextVisitBox.SelectedDate = null;
            CycleEditBox.Text = "0";

            selectedPatient = null;
            PatientsList.SelectedItem = null;

            // إعادة تعيين مظهر حقول الأسماء
            ResetNameFieldsAppearance();

            ShowPersonalInfo();
            EnableEditMode();
            FnameBox.Focus();
        }

        private void EditPatientButton_Click(object sender, RoutedEventArgs e)
        {
            if (selectedPatient == null)
            {
                MessageBox.Show("يرجى تحديد مريض أولاً للتعديل", "تحذير", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (isEditMode)
            {
                DisableEditMode();
            }
            else
            {
                EnableEditMode();
            }
        }

        private void EnableEditMode()
        {
            isEditMode = true;

            FnameBox.IsReadOnly = false;
            MidnameBox.IsReadOnly = false;
            LastnameBox.IsReadOnly = false;
            AgeBox.IsReadOnly = false;
            GenderCombo.IsEnabled = true; // تفعيل ComboBox
            MobileBox.IsReadOnly = false;
            LinephoneBox.IsReadOnly = false;
            AddressBox.IsReadOnly = false;
            HealthBox.IsReadOnly = false;
            VisitDateBox.IsReadOnly = false;
            NextVisitBox.IsEnabled = true;
            CycleEditBox.IsReadOnly = false;

            SetTextVisibility(); // ضمان ظهور النص
            SetLabelsEditStyle();
            SaveButton.IsEnabled = true;

            try
            {
                var editButton = this.FindName("EditPatientButton") as Button;
                if (editButton != null)
                {
                    editButton.Content = "❌ إلغاء التعديل";
                }
            }
            catch { }
        }

        private void DisableEditMode()
        {
            isEditMode = false;

            FnameBox.IsReadOnly = true;
            MidnameBox.IsReadOnly = true;
            LastnameBox.IsReadOnly = true;
            AgeBox.IsReadOnly = true;
            GenderCombo.IsEnabled = false; // تعطيل ComboBox
            MobileBox.IsReadOnly = true;
            LinephoneBox.IsReadOnly = true;
            AddressBox.IsReadOnly = true;
            HealthBox.IsReadOnly = true;
            VisitDateBox.IsReadOnly = true;
            NextVisitBox.IsEnabled = false;
            CycleEditBox.IsReadOnly = true;

            // إعادة تعيين مظهر حقول الأسماء
            ResetNameFieldsAppearance();

            SetTextVisibility(); // ضمان ظهور النص حتى في وضع ReadOnly
            SetLabelsReadOnlyStyle();
            SaveButton.IsEnabled = false;

            try
            {
                var editButton = this.FindName("EditPatientButton") as Button;
                if (editButton != null && selectedPatient != null)
                {
                    editButton.Content = "✏️ تعديل بيانات المريض";
                }
            }
            catch { }
        }

        private void SetLabelsEditStyle()
        {
            var textBlocks = FindVisualChildren<TextBlock>(this);
            foreach (var textBlock in textBlocks)
            {
                if (textBlock != null && textBlock.FontSize == 15 && textBlock.FontWeight == FontWeights.Medium)
                {
                    textBlock.Foreground = new SolidColorBrush(Color.FromRgb(37, 99, 235));
                    textBlock.FontWeight = FontWeights.SemiBold;
                }
            }
        }

        private void SetLabelsReadOnlyStyle()
        {
            var textBlocks = FindVisualChildren<TextBlock>(this);
            foreach (var textBlock in textBlocks)
            {
                if (textBlock != null && textBlock.FontSize == 15)
                {
                    textBlock.Foreground = new SolidColorBrush(Color.FromRgb(107, 114, 128));
                    textBlock.FontWeight = FontWeights.Medium;
                }
            }
        }

        private void PatientFields_TextChanged(object sender, TextChangedEventArgs e)
        {
            SaveButton.IsEnabled = true;
        }

        private void PatientFields_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            SaveButton.IsEnabled = true;
        }

        /// <summary>
        /// مراقبة تغيير حقول الأسماء للتحقق الفوري من وجود مرضى مطابقين
        /// </summary>
        private void NameFields_TextChanged(object sender, TextChangedEventArgs e)
        {
            SaveButton.IsEnabled = true;

            // تشغيل التحقق فقط عند إضافة مريض جديد
            if (selectedPatient != null) return;

            // إلغاء المؤقت السابق إن وُجد
            nameCheckTimer?.Stop();

            // إنشاء مؤقت جديد للتحقق بعد توقف المستخدم عن الكتابة
            nameCheckTimer = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(800) // انتظار 800 مللي ثانية
            };

            nameCheckTimer.Tick += (s, args) =>
            {
                nameCheckTimer.Stop();
                CheckForDuplicatePatientRealTime();
            };

            nameCheckTimer.Start();
        }

        /// <summary>
        /// التحقق الفوري من وجود مرضى مطابقين أثناء الكتابة
        /// </summary>
        private void CheckForDuplicatePatientRealTime()
        {
            if (!isEditMode || selectedPatient != null) return;

            string firstName = FnameBox.Text.Trim();
            string middleName = MidnameBox.Text.Trim();
            string lastName = LastnameBox.Text.Trim();

            // تحقق فقط إذا كانت الحقول الأساسية مملوءة
            if (string.IsNullOrWhiteSpace(firstName) || string.IsNullOrWhiteSpace(lastName))
                return;

            var matchingPatients = FindMatchingPatients(firstName, middleName, lastName);

            if (matchingPatients.Count > 0)
            {
                // تغيير لون الحدود لتنبيه المستخدم
                var warningBrush = new SolidColorBrush(Color.FromRgb(239, 68, 68)); // أحمر تحذيري

                FnameBox.BorderBrush = warningBrush;
                MidnameBox.BorderBrush = warningBrush;
                LastnameBox.BorderBrush = warningBrush;
                FnameBox.BorderThickness = new Thickness(2);
                MidnameBox.BorderThickness = new Thickness(2);
                LastnameBox.BorderThickness = new Thickness(2);

                // إظهار tooltip تحذيري
                string tooltip = $"⚠️ تحذير: وُجد {matchingPatients.Count} مريض مطابق!\nانقر للمزيد من التفاصيل.";
                FnameBox.ToolTip = tooltip;
                MidnameBox.ToolTip = tooltip;
                LastnameBox.ToolTip = tooltip;
            }
            else
            {
                // إعادة اللون الطبيعي
                ResetNameFieldsAppearance();
            }
        }

        /// <summary>
        /// إعادة تعيين مظهر حقول الأسماء للحالة الطبيعية
        /// </summary>
        private void ResetNameFieldsAppearance()
        {
            var normalBrush = new SolidColorBrush(Color.FromRgb(229, 231, 235)); // اللون الطبيعي

            FnameBox.BorderBrush = normalBrush;
            MidnameBox.BorderBrush = normalBrush;
            LastnameBox.BorderBrush = normalBrush;
            FnameBox.BorderThickness = new Thickness(1);
            MidnameBox.BorderThickness = new Thickness(1);
            LastnameBox.BorderThickness = new Thickness(1);

            // إزالة التحذيرات
            FnameBox.ToolTip = null;
            MidnameBox.ToolTip = null;
            LastnameBox.ToolTip = null;
        }

        private void BackupMenuItem_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var backupWindow = new BackupRestoreWindow();
                backupWindow.Owner = this; // لجعل النافذة تابعة للنافذة الرئيسية
                backupWindow.ShowDialog(); // لفتح النافذة كـ Modal Dialog
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ في فتح نافذة النسخ الاحتياطي:\n{ex.Message}",
                               "خطأ",
                               MessageBoxButton.OK,
                               MessageBoxImage.Error);
            }
        }

        private void AutoBackupMenu_SubmenuOpened(object sender, RoutedEventArgs e)
        {
            int current = AutoBackupService.IntervalDays;
            foreach (var item in AutoBackupMenu.Items.OfType<MenuItem>())
                if (item.Tag is string tag && int.TryParse(tag, out int days))
                    item.IsChecked = days == current;

            var last = App.ServiceProvider.GetRequiredService<AutoBackupService>().LastBackupTime;
            LastAutoBackupItem.Header = last == null
                ? "آخر نسخة تلقائية: لا توجد"
                : $"آخر نسخة تلقائية: {last.Value:yyyy/MM/dd HH:mm}";
        }

        private void AutoBackupInterval_Click(object sender, RoutedEventArgs e)
        {
            if (sender is not MenuItem { Tag: string tag } || !int.TryParse(tag, out int days)) return;

            AutoBackupService.IntervalDays = days;
            AutoBackupMenu_SubmenuOpened(sender, e);

            if (days == 0)
            {
                MessageBox.Show("تم إيقاف النسخ الاحتياطي التلقائي.\nتذكّر أخذ نسخة يدوية بانتظام من: ملف ← 📁 إنشاء نسخة احتياطية",
                    "النسخ الاحتياطي التلقائي", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            // إن كانت آخر نسخة أقدم من المدى الجديد تؤخذ نسخة الآن
            _ = App.ServiceProvider.GetRequiredService<AutoBackupService>().BackupIfDueAsync();
        }

        private void OpenAutoBackupFolder_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                string dir = AutoBackupService.BackupDirectory;
                Directory.CreateDirectory(dir);
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                MessageBox.Show($"تعذر فتح المجلد:\n{ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void LanguageMenuItem_Click(object sender, RoutedEventArgs e)
        {
            if (MessageBox.Show("سيُعاد تشغيل البرنامج لتطبيق اللغة الجديدة.\nهل تريد المتابعة؟", "اللغة",
                    MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;
            Localization.Loc.SwitchLanguageAndRestart(
                Localization.Loc.IsEnglish ? Localization.Loc.Arabic : Localization.Loc.English);
        }

        private void ExitMenuItem_Click(object sender, RoutedEventArgs e)
        {
            Application.Current.Shutdown();
        }

        private void ShowAccountStatement_Click(object sender, RoutedEventArgs e)
        {
            if (selectedPatient != null)
            {
                var window = new AccountStatementWindow(selectedPatient.Id) { Owner = this };
                window.ShowDialog();
            }
            else
            {
                MessageBox.Show("يرجى تحديد مريض أولاً", "تحذير", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        /// <summary>فتح ملف المريض المحدد على تبويب صور الأشعة (كل الأنواع)</summary>
        private void ManageXrays_Click(object sender, RoutedEventArgs e) => OpenSelectedPatientXrays(null);

        /// <summary>فتح ملف المريض المحدد على تبويب صور الأشعة مصفّى على الصور الفوتوغرافية</summary>
        private void ManagePhotos_Click(object sender, RoutedEventArgs e) => OpenSelectedPatientXrays("صورة فوتوغرافية");

        /// <summary>ربط صور بانوراما موجودة في مجلد بأصحابها حسب أسماء الملفات</summary>
        private void LinkPanoramas_Click(object sender, RoutedEventArgs e)
        {
            new PanoramaLinkWindow { Owner = this }.ShowDialog();
        }

        private void OpenSelectedPatientXrays(string? typeFilter)
        {
            if (selectedPatient == null)
            {
                MessageBox.Show("يرجى تحديد مريض أولاً", "تحذير", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            OpenPatientDetails(selectedPatient).ShowXrayTab(typeFilter);
        }

        /// <summary>تقرير المرضى اليومي: إحصائيات مرضى اليوم في نافذة التقارير</summary>
        private void DailyPatientsReport_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true; // لا يصل الحدث إلى قائمة "التقارير" الأم فتُفتح النافذة مرتين
            new ReportsWindow(ReportsWindow.StartReport.DailyPatients) { Owner = this }.ShowDialog();
        }

        /// <summary>تقرير المدفوعات: دفعات اليوم في نافذة التقارير</summary>
        private void PaymentsReport_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            new ReportsWindow(ReportsWindow.StartReport.Payments) { Owner = this }.ShowDialog();
        }

        /// <summary>مصاريف العيادة (مواد، مخبر...) والمردود الصافي لفترة</summary>
        private void ExpensesReport_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            new ExpensesWindow { Owner = this }.ShowDialog();
        }

        /// <summary>تقرير الزيارات القادمة: كل المواعيد في بطاقة "الزيارات القادمة" بالنافذة الرئيسية</summary>
        private void UpcomingVisitsReport_Click(object sender, RoutedEventArgs e)
        {
            e.Handled = true;
            var all = UpcomingRangeCombo.Items.OfType<ComboBoxItem>()
                .FirstOrDefault(item => item.Tag as string == "all");
            if (all != null) UpcomingRangeCombo.SelectedItem = all; // يحدّث القائمة عبر UpcomingRange_Changed
            UpcomingRangeCombo.BringIntoView();
            UpcomingRangeCombo.Focus();
        }

        private void SystemSettings_Click(object sender, RoutedEventArgs e)
        {
            var settingsWindow = new SystemSettingsWindow();
            settingsWindow.Owner = this;
            settingsWindow.ShowDialog();
        }

        private void AppointmentSettings_Click(object sender, RoutedEventArgs e)
        {
            new AppointmentSettingsWindow { Owner = this }.ShowDialog();
        }

        private void ActivateLicense_Click(object sender, RoutedEventArgs e)
        {

        }

        private void FocusPatientSearch_Click(object sender, RoutedEventArgs e)
        {
            SearchBox.BringIntoView();
            SearchBox.Focus();
            SearchBox.SelectAll();
        }

        private static bool TryParseVisitDate(string? text, out DateTime date) =>
            Helpers.NextVisitHelper.TryParse(text, out date);

        /// <summary>
        /// قراءة الزيارة القادمة من أداة الاختيار: null = لا موعد، وإلا تاريخ بصيغة yyyy/MM/dd
        /// (التقويم لا يقبل تاريخاً غير صحيح، لذلك لا تفشل القراءة)
        /// </summary>
        private bool TryReadNextVisit(out string? value)
        {
            NextVisitBox.CommitText();
            value = Helpers.NextVisitHelper.Format(NextVisitBox.SelectedDate);
            return true;
        }

        private void OnNextVisitSaved(int patientId, string? value)
        {
            var patient = allPatients.FirstOrDefault(p => p.Id == patientId);
            if (patient != null) patient.NextVisit = value;
            if (selectedPatient?.Id == patientId && !isEditMode)
            {
                selectedPatient.NextVisit = value;
                NextVisitBox.SelectedDate = Helpers.NextVisitHelper.Parse(value);
            }
            RefreshVisitDashboard();
        }

        private void NextVisitBox_DateChanged(object? sender, EventArgs e)
        {
            if (isEditMode) SaveButton.IsEnabled = true;
        }

        /// <summary>
        /// أيام زيارة كل مريض: تاريخ الزيارة في بياناته + تواريخ جلساته + تواريخ معالجاته المضافة.
        /// مصدر واحد لبطاقة "زيارات اليوم" وبطاقتي "أكثر/آخر المرضى زيارة" حتى لا تتناقض
        /// (سابقاً كانت "زيارات اليوم" تعتمد على تاريخ الزيارة وحده، فلا يظهر مريض جلسته اليوم)
        /// </summary>
        private ILookup<int, DateTime> GetVisitDays()
        {
            var today = DateTime.Today;
            return allPatients.Select(patient => (Id: patient.Id, Date: patient.VisitDate))
                .Concat(currentTreats.Select(session => (Id: session.Pid, Date: session.TreatDate)))
                .Concat(treatments.Select(treatment => (Id: treatment.Pid, Date: treatment.TreatDate)))
                .Select(visit => (visit.Id, Day: DateTime.TryParse(visit.Date, out var date) ? (DateTime?)date.Date : null))
                .Where(visit => visit.Day.HasValue && visit.Day <= today)
                .Distinct()
                .ToLookup(visit => visit.Id, visit => visit.Day.GetValueOrDefault());
        }

        private void RefreshVisitDashboard()
        {
            var today = DateTime.Today;
            var visitDays = GetVisitDays();

            // Id يُستخدم لفتح صفحة المريض عند النقر على الاسم
            var todayNames = allPatients
                .Where(patient => visitDays[patient.Id].Contains(today))
                .Select(patient => new
                {
                    Id = (int?)patient.Id,
                    Name = $"{patient.Fname} {patient.Midname} {patient.Lastname}".Trim()
                })
                .OrderBy(visit => visit.Name)
                .ToList();
            TodayVisitNames.ItemsSource = todayNames;
            TodayVisitSummary.Text = todayNames.Count == 0 ? "لا توجد زيارات مسجلة اليوم" : $"عدد الزيارات: {todayNames.Count}";

            RefreshUpcomingVisits();
        }

        private static readonly string[] ArabicWeekdays =
            { "الأحد", "الاثنين", "الثلاثاء", "الأربعاء", "الخميس", "الجمعة", "السبت" };

        /// <summary>
        /// الفترة المختارة لبطاقة "الزيارات القادمة". null في "إلى" = بلا نهاية
        /// </summary>
        private (DateTime From, DateTime? To, bool IsDefaultRange) GetUpcomingRange()
        {
            var today = DateTime.Today;
            string tag = (UpcomingRangeCombo.SelectedItem as ComboBoxItem)?.Tag as string ?? "7";
            return tag switch
            {
                "all" => (today, null, true),
                "custom" => (UpcomingFromPicker.SelectedDate?.Date ?? today, UpcomingToPicker.SelectedDate?.Date, false),
                _ => (today, today.AddDays(int.TryParse(tag, out int days) ? days : 7), false)
            };
        }

        /// <summary>
        /// الزيارات القادمة ضمن الفترة المختارة، مجمعة تحت عنوان كل يوم ومرتبة من الأقرب
        /// </summary>
        private void RefreshUpcomingVisits()
        {
            var today = DateTime.Today;
            var (from, to, isAll) = GetUpcomingRange();

            var visits = allPatients
                .Select(patient => new
                {
                    Id = (int?)patient.Id,
                    Name = $"{patient.Fname} {patient.Midname} {patient.Lastname}".Trim(),
                    Day = TryParseVisitDate(patient.NextVisit, out var next) ? (DateTime?)next.Date : null,
                    Time = TryParseVisitDate(patient.NextVisit, out var nt) && Helpers.NextVisitHelper.HasTime(nt)
                        ? (TimeSpan?)nt.TimeOfDay : null
                })
                .Where(visit => visit.Day is DateTime d && d >= from && (to == null || d <= to))
                // في كل يوم: المواعيد المحددة بساعة أولاً حسب الساعة، ثم بقية المرضى
                .OrderBy(visit => visit.Day).ThenBy(visit => visit.Time == null).ThenBy(visit => visit.Time).ThenBy(visit => visit.Name)
                .ToList();

            DateTime? previousDay = null;
            var rows = visits.Select(visit =>
            {
                var day = visit.Day!.Value;
                bool first = day != previousDay;
                previousDay = day;
                string date = day.ToString("yyyy/MM/dd", System.Globalization.CultureInfo.InvariantCulture);
                string header = day == today ? Localization.Loc.T("اليوم")
                    : day == today.AddDays(1) ? Localization.Loc.T("غداً")
                    : $"{Localization.Loc.T(ArabicWeekdays[(int)day.DayOfWeek])} {date}";
                string name = visit.Time is TimeSpan t ? $"🕒 {Helpers.NextVisitHelper.FormatTime(t)}  {visit.Name}" : visit.Name;
                return new { visit.Id, Name = name, DayHeader = "📅 " + header, ShowHeader = first };
            }).ToList();

            NextVisitNames.ItemsSource = rows;
            NextVisitSummary.Text = rows.Count > 0
                ? $"عدد المواعيد: {rows.Count}"
                : isAll ? "لا توجد زيارات قادمة مسجلة" : "لا توجد مواعيد في هذه الفترة";
        }

        private void UpcomingRange_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (!IsLoaded) return;
            if (ReferenceEquals(sender, UpcomingRangeCombo))
            {
                bool custom = (UpcomingRangeCombo.SelectedItem as ComboBoxItem)?.Tag as string == "custom";
                UpcomingCustomRange.Visibility = custom ? Visibility.Visible : Visibility.Collapsed;
                if (custom && UpcomingFromPicker.SelectedDate == null)
                {
                    UpcomingFromPicker.SelectedDate = DateTime.Today;
                    UpcomingToPicker.SelectedDate = DateTime.Today.AddDays(7);
                }
            }
            RefreshUpcomingVisits();
        }

        /// <summary>عدد الأسماء الظاهرة في "آخر المرضى زيارة" قبل التمرير</summary>
        private const int RecentVisitorsVisibleRows = 8;

        /// <summary>
        /// ارتفاع قائمة "آخر المرضى زيارة" = ارتفاع السطر الفعلي × 8، فيتسع لثمانية أسماء
        /// بالضبط مهما كان حجم الخط، والباقي بالتمرير
        /// </summary>
        private void FitRecentVisitorsHeight()
        {
            if (RecentVisitors.ItemContainerGenerator.ContainerFromIndex(0) is not FrameworkElement row) return;
            double rowHeight = row.ActualHeight;
            if (row is ContentPresenter { Content: not null } presenter
                && System.Windows.Media.VisualTreeHelper.GetChildrenCount(presenter) > 0
                && System.Windows.Media.VisualTreeHelper.GetChild(presenter, 0) is FrameworkElement child)
                rowHeight = Math.Max(rowHeight, child.ActualHeight + child.Margin.Top + child.Margin.Bottom);
            if (rowHeight > 0)
                RecentVisitorsScroll.MaxHeight = Math.Ceiling(rowHeight * RecentVisitorsVisibleRows);
        }

        private void RefreshVisitActivity()
        {
            var today = DateTime.Today;
            var visitDays = GetVisitDays();

            var ranking = allPatients.Where(patient => visitDays.Contains(patient.Id))
                .Select(patient => new
                {
                    patient.Id,
                    Name = $"{patient.Fname} {patient.Midname} {patient.Lastname}".Trim(),
                    LastVisit = visitDays[patient.Id].Max(),
                    Count = visitDays[patient.Id].Count()
                })
                .ToList();

            // Id يُستخدم لفتح صفحة المريض عند النقر على الاسم (null للسطر الفارغ)
            var empty = new { Id = (int?)null, Name = "لا توجد زيارات مسجلة", Detail = "" };
            FrequentVisitors.ItemsSource = ranking.OrderByDescending(row => row.Count)
                .ThenByDescending(row => row.LastVisit).ThenBy(row => row.Name).Take(5)
                .Select(row => new { Id = (int?)row.Id, row.Name, Detail = $"{row.Count} أيام زيارة" }).DefaultIfEmpty(empty).ToList();
            // آخر 20 مريضاً (تُعرض بشريط تمرير داخل البطاقة)
            RecentVisitors.ItemsSource = ranking.OrderByDescending(row => row.LastVisit)
                .ThenBy(row => row.Name).Take(20)
                .Select(row => new { Id = (int?)row.Id, row.Name, Detail = row.LastVisit.ToString("yyyy/MM/dd", System.Globalization.CultureInfo.InvariantCulture) })
                .DefaultIfEmpty(empty).ToList();
            Dispatcher.BeginInvoke(FitRecentVisitorsHeight, System.Windows.Threading.DispatcherPriority.Loaded);

            var firstDay = today.AddDays(-6);
            var countsByDay = allPatients.SelectMany(patient => visitDays[patient.Id])
                .Where(day => day >= firstDay)
                .ToLookup(day => day);
            var week = Enumerable.Range(0, 7).Select(offset => firstDay.AddDays(offset))
                .Select(day => new
                {
                    Day = day.ToString("dd/MM", System.Globalization.CultureInfo.InvariantCulture),
                    Count = countsByDay[day].Count()
                })
                .ToList();
            var maximum = Math.Max(1, week.Max(day => day.Count));
            WeeklyVisits.ItemsSource = week.Select(day => new { day.Day, day.Count, Maximum = maximum }).ToList();
        }

        /// <summary>قراءة الجلسات والمعالجات من جديد (للوحة العيادة فقط، بلا تتبع تغييرات)</summary>
        private void ReloadVisitData()
        {
            try
            {
                using var context = App.ServiceProvider?.GetService<ClinicContext>();
                if (context == null) return;
                currentTreats = context.CurrentTreats.AsNoTracking().ToList();
                treatments = context.Treatments.AsNoTracking().ToList();
            }
            catch
            {
                // أثناء الاستعادة/النسخ قد تكون قاعدة البيانات مشغولة: تبقى البيانات السابقة
            }
        }

        private void LoadPatients()
        {
            var context = App.ServiceProvider?.GetService<ClinicContext>();
            if (context == null) return;

            allPatients = context.Infos
                .AsEnumerable()
                .OrderByDescending(i => i.Id)
                .ToList();

            // الجلسات والمعالجات أولاً: "زيارات اليوم" تعتمد عليها
            currentTreats = context.CurrentTreats.ToList();
            treatments = context.Treatments.ToList();
            RefreshVisitDashboard();
            RefreshVisitActivity();

            PatientsList.ItemsSource = allPatients
             .Select(i => new
             {
                 Patient = i,
                 FullName = $"#{i.Id}   {i.Fname} {i.Midname} {i.Lastname} ------- {i.VisitDate ?? "بدون تاريخ"}"
             })
                .ToList();

            PatientsList.DisplayMemberPath = "FullName";

            // الحفاظ على فلتر "جلسات خلال" بعد إعادة التحميل (مثلاً بعد إغلاق ملف مريض أضيفت له جلسة)
            if (GetRecentSessionDays() > 0)
                UpdateFilter();
        }

        /// <summary>
        /// تغيير فترة "جلسات خلال" أو عدد الأيام المخصص
        /// </summary>
        private void RecentSessionsFilter_Changed(object sender, RoutedEventArgs e)
        {
            // قد يُستدعى أثناء InitializeComponent قبل إنشاء كل العناصر
            if (RecentSessionsCombo == null || CustomDaysBox == null || PatientsList == null) return;

            bool custom = (RecentSessionsCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() == "custom";
            CustomDaysBox.Visibility = custom ? Visibility.Visible : Visibility.Collapsed;
            if (custom && ReferenceEquals(sender, RecentSessionsCombo))
            {
                CustomDaysBox.Focus();
                CustomDaysBox.SelectAll();
            }

            UpdateFilter();
        }

        /// <summary>
        /// عدد الأيام المختار في "جلسات خلال" (0 = كل المرضى بدون فلترة)
        /// </summary>
        private int GetRecentSessionDays()
        {
            string? tag = (RecentSessionsCombo?.SelectedItem as ComboBoxItem)?.Tag?.ToString();
            if (tag == "custom")
                return int.TryParse(CustomDaysBox.Text.Trim(), out int days) && days > 0 ? days : 0;
            return int.TryParse(tag, out int fixedDays) ? fixedDays : 0;
        }

        /// <summary>
        /// تاريخ آخر جلسة لكل مريض خلال آخر N يوم (من اليوم)
        /// </summary>
        private Dictionary<int, DateTime> GetPatientsWithRecentSessions(int days)
        {
            var from = DateTime.Today.AddDays(-days);
            var context = App.ServiceProvider?.GetService<ClinicContext>();
            if (context == null) return new Dictionary<int, DateTime>();

            return context.CurrentTreats
                .Where(c => c.TreatDate != null)
                .Select(c => new { c.Pid, c.TreatDate })
                .ToList()
                .Select(c => new { c.Pid, Ok = DateTime.TryParse(c.TreatDate, out var d), Date = d })
                .Where(c => c.Ok && c.Date.Date >= from && c.Date.Date <= DateTime.Today)
                .GroupBy(c => c.Pid)
                .ToDictionary(g => g.Key, g => g.Max(c => c.Date));
        }

        private void UpdateFilter()
        {
            if (SearchBox == null || PatientsList == null) return;

            string search = NormalizeSearch(SearchBox.Text);
            int recentDays = GetRecentSessionDays();

            // فلتر "جلسات خلال" (يعمل مع البحث بالاسم)
            if (recentDays > 0)
            {
                var recent = GetPatientsWithRecentSessions(recentDays);
                var recentPatients = ApplyNameSearch(allPatients.Where(p => recent.ContainsKey(p.Id)), search)
                    .OrderByDescending(p => recent[p.Id])
                    .ToList();

                PatientsList.ItemsSource = recentPatients
                    .Select(i => new
                    {
                        Patient = i,
                        FullName = $"#{i.Id}   {i.Fname} {i.Midname} {i.Lastname} ------- آخر جلسة: {recent[i.Id]:yyyy/MM/dd}"
                    })
                    .ToList();

                if (PatientsListTitle != null)
                    PatientsListTitle.Text = $"👥 قائمة المرضى - جلسات آخر {recentDays} يوم ({recentPatients.Count} مريض)";
                return;
            }

            if (PatientsListTitle != null)
                PatientsListTitle.Text = "👥 قائمة المرضى";

            if (string.IsNullOrEmpty(search))
            {
                PatientsList.ItemsSource = allPatients
                    .OrderByDescending(i => i.Id)
                    .Select(i => new { Patient = i, FullName = $"#{i.Id}   {i.Fname} {i.Midname} {i.Lastname}" })
                    .ToList();
                return;
            }

            bool byNumber = IsFileNumberSearch(search);
            PatientsList.ItemsSource = ApplyNameSearch(allPatients, search)
                // البحث بالرقم: الرقم المطابق تماماً أولاً ثم بالترتيب التصاعدي
                .OrderBy(i => byNumber ? (i.Id.ToString() == search ? 0 : 1) : 0)
                .ThenBy(i => byNumber ? i.Id : 0)
                .ThenByDescending(i => byNumber ? null : i.VisitDate)
               .Select(i => new
               {
                   Patient = i,
                   FullName = $"#{i.Id}   {i.Fname} {i.Midname} {i.Lastname} ------- {i.VisitDate ?? "بدون تاريخ"}"
               })
                .ToList();
        }

        /// <summary>
        /// البحث بالاسم حسب خيار البحث المختار (بدون بحث = كل القائمة)
        /// </summary>
        /// <summary>
        /// نص البحث بدون مسافات وبدون # في أوله، مع تحويل الأرقام العربية (٠-٩) والفارسية إلى 0-9
        /// لأن لوحة المفاتيح العربية قد تكتب أرقاماً هندية
        /// </summary>
        private static string NormalizeSearch(string? text)
        {
            var chars = (text ?? "").Trim().Replace(" ", "").TrimStart('#').Select(c =>
                c >= '٠' && c <= '٩' ? (char)('0' + (c - '٠')) :
                c >= '۰' && c <= '۹' ? (char)('0' + (c - '۰')) : c);
            return new string(chars.ToArray());
        }

        private static bool IsFileNumberSearch(string search) =>
            search.Length > 0 && search.All(c => c >= '0' && c <= '9');

        private IEnumerable<Info> ApplyNameSearch(IEnumerable<Info> source, string search)
        {
            if (string.IsNullOrEmpty(search)) return source;

            // البحث برقم الإضبارة عند كتابة أرقام فقط
            if (IsFileNumberSearch(search))
                return source.Where(p => p.Id.ToString().StartsWith(search));

            var filtered = source;

            if (FirstNameOnlyCheck.IsChecked == true)
            {
                filtered = filtered.Where(p => (p.Fname ?? "").StartsWith(search, StringComparison.OrdinalIgnoreCase));
            }
            else if (FullNameStartsWithCheck.IsChecked == true)
            {
                filtered = filtered.Where(p => ($"{p.Fname}{p.Midname}{p.Lastname}").Replace(" ", "").StartsWith(search, StringComparison.OrdinalIgnoreCase));
            }
            else if (ContainsAnywhereCheck.IsChecked == true)
            {
                filtered = filtered.Where(p => ($"{p.Fname}{p.Midname}{p.Lastname}").Replace(" ", "").Contains(search, StringComparison.OrdinalIgnoreCase));
            }

            return filtered;
        }

        private void HandleCheck(CheckBox clicked)
        {
            FirstNameOnlyCheck.IsChecked = clicked == FirstNameOnlyCheck;
            FullNameStartsWithCheck.IsChecked = clicked == FullNameStartsWithCheck;
            ContainsAnywhereCheck.IsChecked = clicked == ContainsAnywhereCheck;
            UpdateFilter();
        }

        private void PatientsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (PatientsList.SelectedItem == null)
            {
                try
                {
                    var editButton = this.FindName("EditPatientButton") as Button;
                    if (editButton != null)
                        editButton.IsEnabled = false;
                }
                catch { }
                DisableEditMode();
                HidePersonalInfo();
                return;
            }

            dynamic selected = PatientsList.SelectedItem;
            selectedPatient = selected.Patient;
            ShowPersonalInfo();

            // تعبئة الحقول بالبيانات مع التأكد من عدم وجود قيم null
            FileNumberBox.Text = selectedPatient.Id.ToString();
            FnameBox.Text = selectedPatient.Fname ?? "";
            MidnameBox.Text = selectedPatient.Midname ?? "";
            LastnameBox.Text = selectedPatient.Lastname ?? "";
            MobileBox.Text = selectedPatient.Mobile ?? "";
            LinephoneBox.Text = selectedPatient.Linephone ?? "";
            AddressBox.Text = selectedPatient.Address ?? "";
            HealthBox.Text = selectedPatient.HealthSt ?? "";
            VisitDateBox.Text = selectedPatient.VisitDate ?? "";
            NextVisitBox.PatientId = selectedPatient.Id;
            NextVisitBox.SelectedDate = Helpers.NextVisitHelper.Parse(selectedPatient.NextVisit);
            AgeBox.Text = selectedPatient.Age?.ToString() ?? "";

            // تحديد العنصر المناسب في ComboBox
            SetGenderComboSelection(selectedPatient.Gender ?? "");

            CycleEditBox.Text = selectedPatient.Cycle.ToString();

            // ضمان ظهور النص بعد التعبئة
            SetTextVisibility();

            try
            {
                var editButton = this.FindName("EditPatientButton") as Button;
                if (editButton != null)
                {
                    editButton.IsEnabled = true;
                    editButton.Content = "✏️ تعديل بيانات المريض";
                }
            }
            catch { }
            DisableEditMode();

            UpdateCycleCombo();
            LoadFinancialData();
        }

        private string GetSelectedGender()
        {
            if (GenderCombo.SelectedItem is ComboBoxItem selectedItem)
            {
                return selectedItem.Content.ToString() ?? "";
            }
            return "";
        }

        private void SetGenderComboSelection(string gender)
        {
            // إلغاء التحديد أولاً
            GenderCombo.SelectedItem = null;

            // البحث عن العنصر المناسب وتحديده
            foreach (ComboBoxItem item in GenderCombo.Items)
            {
                if (item.Content.ToString() == gender)
                {
                    GenderCombo.SelectedItem = item;
                    break;
                }
            }
        }

        private void UpdateCycleCombo()
        {
            if (selectedPatient == null) return;

            int currentCycle = selectedPatient.Cycle;

            int maxCycleInTreatments = treatments
                .Where(t => t.Pid == selectedPatient.Id)
                .Select(t => t.Cycle)
                .DefaultIfEmpty(0)
                .Max();

            int maxCycle = Math.Max(currentCycle, maxCycleInTreatments);
            var cycles = Enumerable.Range(0, maxCycle + 1).ToList();

            CycleCombo.ItemsSource = cycles;
            CycleCombo.SelectedItem = currentCycle;
        }

        private void CycleCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            LoadFinancialData();
        }

        private void LoadFinancialData()
        {
            if (selectedPatient == null || CycleCombo.SelectedItem == null)
                return;

            if (!int.TryParse(CycleCombo.SelectedItem.ToString(), out int selectedCycle))
                return;

            decimal total = treatments
                .Where(t => t.Pid == selectedPatient.Id && t.Cycle == selectedCycle)
                .Sum(t => t.Price ?? 0);

            decimal paid = currentTreats
                .Where(t => t.Pid == selectedPatient.Id && t.Cycle == selectedCycle)
                .Sum(t => t.PaidAmount ?? 0);

            decimal remaining = total - paid;

            TotalAmountText.Text = total.ToString("N0");
            PaidAmountText.Text = paid.ToString("N0");
            RemainingAmountText.Text = remaining.ToString("N0");
        }

        private void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            var context = App.ServiceProvider?.GetService<ClinicContext>();
            if (context == null) return;

            if (selectedPatient == null)
            {
                // التحقق من صحة البيانات الأساسية
                if (!ValidatePatientData())
                {
                    return;
                }
                if (!TryReadNextVisit(out string? nextVisitDate)) return;

                // التحقق من وجود مريض مطابق قبل الإضافة
                string firstName = FnameBox.Text.Trim();
                string middleName = MidnameBox.Text.Trim();
                string lastName = LastnameBox.Text.Trim();

                if (CheckIfPatientExists(firstName, middleName, lastName))
                {
                    string message = $"⚠️ تحذير: يوجد مريض مطابق بالاسم!\n\n" +
                                   $"الاسم المدخل: {firstName} {middleName} {lastName}\n\n" +
                                   $"تم عرض تفاصيل المرضى المطابقين في الرسالة السابقة.\n\n" +
                                   $"هل تريد المتابعة وإضافة المريض على أي حال؟\n\n" +
                                   $"⚡ ملاحظة: قد يؤدي هذا إلى تكرار في البيانات.";

                    MessageBoxResult result = MessageBox.Show(message,
                                                            "🔍 مريض مطابق موجود",
                                                            MessageBoxButton.YesNo,
                                                            MessageBoxImage.Warning,
                                                            MessageBoxResult.No);

                    if (result == MessageBoxResult.No)
                    {
                        MessageBox.Show("تم إلغاء عملية إضافة المريض.",
                                      "عملية ملغاة",
                                      MessageBoxButton.OK,
                                      MessageBoxImage.Information);
                        return; // إلغاء عملية الإضافة
                    }
                }

                var newPatient = new Info
                {
                    Fname = firstName,
                    Midname = middleName,
                    Lastname = lastName,
                    Age = int.TryParse(AgeBox.Text.Trim(), out int age) ? age : (int?)null,
                    Gender = GetSelectedGender(),
                    Mobile = MobileBox.Text.Trim(),
                    Linephone = LinephoneBox.Text.Trim(),
                    Address = AddressBox.Text.Trim(),
                    HealthSt = HealthBox.Text.Trim(),
                    VisitDate = string.IsNullOrWhiteSpace(VisitDateBox.Text) ? DateTime.Now.ToString("yyyy/MM/dd") : VisitDateBox.Text.Trim(),
                    NextVisit = nextVisitDate,
                    Cycle = int.TryParse(CycleEditBox.Text.Trim(), out int cycle) ? cycle : 0
                };

                context.Infos.Add(newPatient);
                context.SaveChanges();

                LoadPatients();
                UpdateFilter();

                selectedPatient = context.Infos.OrderByDescending(i => i.Id).FirstOrDefault();
                if (selectedPatient != null)
                {
                    // البحث عن العنصر الصحيح في القائمة لتحديده - FIXED
                    var listItem = PatientsList.ItemsSource?.Cast<dynamic>()
                        .FirstOrDefault(item => item.Patient.Id == selectedPatient.Id);

                    if (listItem != null)
                    {
                        PatientsList.SelectedItem = listItem;
                        PatientsList.ScrollIntoView(listItem);
                    }

                    string fullName = $"{selectedPatient.Fname} {selectedPatient.Midname} {selectedPatient.Lastname}";
                    var detailsWindow = new PatientDetailsWindow(fullName, selectedPatient);
                    detailsWindow.Closed += (s, args) => ReloadPatientData(selectedPatient.Id);
                    detailsWindow.Show();
                }

                DisableEditMode();
                MessageBox.Show("✅ تمت إضافة المريض بنجاح!", "نجح الحفظ", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            else
            {
                // التحقق من صحة البيانات عند التعديل أيضاً
                if (!ValidatePatientData())
                {
                    return;
                }
                if (!TryReadNextVisit(out string? nextVisitDate)) return;

                var dbPatient = context.Infos.FirstOrDefault(i => i.Id == selectedPatient.Id);
                if (dbPatient == null) return;

                dbPatient.Fname = FnameBox.Text.Trim();
                dbPatient.Midname = MidnameBox.Text.Trim();
                dbPatient.Lastname = LastnameBox.Text.Trim();
                dbPatient.Age = int.TryParse(AgeBox.Text.Trim(), out int age) ? age : (int?)null;
                dbPatient.Gender = GetSelectedGender();
                dbPatient.Mobile = MobileBox.Text.Trim();
                dbPatient.Linephone = LinephoneBox.Text.Trim();
                dbPatient.Address = AddressBox.Text.Trim();
                dbPatient.HealthSt = HealthBox.Text.Trim();
                dbPatient.VisitDate = VisitDateBox.Text.Trim();
                dbPatient.NextVisit = nextVisitDate;
                dbPatient.Cycle = int.TryParse(CycleEditBox.Text.Trim(), out int cycle) ? cycle : 0;

                context.SaveChanges();

                selectedPatient.Fname = dbPatient.Fname;
                selectedPatient.Midname = dbPatient.Midname;
                selectedPatient.Lastname = dbPatient.Lastname;
                selectedPatient.Gender = dbPatient.Gender;
                selectedPatient.Cycle = dbPatient.Cycle;

                LoadPatients();
                UpdateFilter();

                // البحث عن العنصر الصحيح في القائمة لتحديده - FIXED
                var listItem = PatientsList.ItemsSource?.Cast<dynamic>()
                    .FirstOrDefault(item => item.Patient.Id == dbPatient.Id);

                if (listItem != null)
                {
                    PatientsList.SelectedItem = listItem;
                    PatientsList.ScrollIntoView(listItem);
                }

                UpdateCycleCombo();
                LoadFinancialData();

                DisableEditMode();
                MessageBox.Show("✅ تم حفظ التعديلات بنجاح!", "نجح التحديث", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        /// <summary>
        /// التحقق من وجود مريض مطابق بنفس الاسم الثلاثي
        /// </summary>
        /// <param name="firstName">الاسم الأول</param>
        /// <param name="middleName">اسم الأب</param>
        /// <param name="lastName">الكنية</param>
        /// <returns>true إذا وُجد مريض مطابق، false إذا لم يُوجد</returns>
        private bool CheckIfPatientExists(string firstName, string middleName, string lastName)
        {
            if (string.IsNullOrWhiteSpace(firstName) &&
                string.IsNullOrWhiteSpace(middleName) &&
                string.IsNullOrWhiteSpace(lastName))
            {
                return false; // لا نتحقق إذا كانت جميع الحقول فارغة
            }

            var matchingPatients = FindMatchingPatients(firstName, middleName, lastName);

            if (matchingPatients.Count > 0)
            {
                ShowMatchingPatientsDetails(matchingPatients);
                return true;
            }

            return false;
        }

        /// <summary>
        /// البحث عن المرضى المطابقين وعرضهم للمستخدم
        /// </summary>
        /// <param name="firstName">الاسم الأول</param>
        /// <param name="middleName">اسم الأب</param>
        /// <param name="lastName">الكنية</param>
        /// <returns>قائمة بالمرضى المطابقين</returns>
        private List<Info> FindMatchingPatients(string firstName, string middleName, string lastName)
        {
            var context = App.ServiceProvider?.GetService<ClinicContext>();
            if (context == null) return new List<Info>();

            return context.Infos
                .Where(p =>
                    (p.Fname ?? "").Trim().ToLower() == firstName.ToLower() &&
                    (p.Midname ?? "").Trim().ToLower() == middleName.ToLower() &&
                    (p.Lastname ?? "").Trim().ToLower() == lastName.ToLower())
                .OrderByDescending(p => p.VisitDate)
                .ToList();
        }

        /// <summary>
        /// عرض تفاصيل المرضى المطابقين للمستخدم
        /// </summary>
        /// <param name="matchingPatients">قائمة المرضى المطابقين</param>
        private void ShowMatchingPatientsDetails(List<Info> matchingPatients)
        {
            string details = "تفاصيل المرضى المطابقين:\n\n";

            for (int i = 0; i < matchingPatients.Count; i++)
            {
                var patient = matchingPatients[i];
                details += $"المريض رقم {i + 1}:\n";
                details += $"• رقم المريض: {patient.Id}\n";
                details += $"• الاسم: {patient.Fname} {patient.Midname} {patient.Lastname}\n";
                details += $"• العمر: {patient.Age?.ToString() ?? "غير محدد"}\n";
                details += $"• النوع: {patient.Gender ?? "غير محدد"}\n";
                details += $"• الجوال: {patient.Mobile ?? "غير محدد"}\n";
                details += $"• العنوان: {patient.Address ?? "غير محدد"}\n";
                details += $"• تاريخ الزيارة: {patient.VisitDate ?? "غير محدد"}\n";
                details += $"• الدورة الحالية: {patient.Cycle}\n";

                if (i < matchingPatients.Count - 1)
                    details += "\n" + new string('-', 40) + "\n\n";
            }

            // عرض التفاصيل في نافذة منفصلة
            MessageBox.Show(details,
                          $"وُجد {matchingPatients.Count} مريض مطابق",
                          MessageBoxButton.OK,
                          MessageBoxImage.Information);
        }

        /// <summary>
        /// التحقق من صحة البيانات الأساسية قبل الحفظ
        /// </summary>
        /// <returns>true إذا كانت البيانات صحيحة، false إذا كانت ناقصة</returns>
        private bool ValidatePatientData()
        {
            List<string> missingFields = new List<string>();

            if (string.IsNullOrWhiteSpace(FnameBox.Text))
                missingFields.Add("الاسم الأول");

            if (string.IsNullOrWhiteSpace(LastnameBox.Text))
                missingFields.Add("الكنية");

            if (missingFields.Count > 0)
            {
                string message = "يرجى ملء الحقول التالية:\n\n• " + string.Join("\n• ", missingFields);
                MessageBox.Show(message, "بيانات ناقصة", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }

            return true;
        }

        private void ReloadPatientData(int patientId)
        {
            LoadPatients();
            var patientItem = allPatients.FirstOrDefault(p => p.Id == patientId);
            if (patientItem != null)
            {
                PatientsList.SelectedItem = new
                {
                    Patient = patientItem,
                    FullName = $"#{patientItem.Id}   {patientItem.Fname} {patientItem.Midname} {patientItem.Lastname}"
                };
            }
            UpdateCycleCombo();
            LoadFinancialData();
        }

        /// <summary>
        /// النقر على مريض محدد مسبقاً يعيد إظهار لوحة المعلومات بعد إخفائها
        /// </summary>
        private void PatientsList_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (PatientsList.SelectedItem == null) return;
            if (ItemsControl.ContainerFromElement(PatientsList, e.OriginalSource as DependencyObject) is ListBoxItem)
                ShowPersonalInfo();
        }

        private bool _personalInfoShown;

        /// <summary>
        /// إظهار لوحة المعلومات والدورات بنزول سلس مثل الستارة
        /// </summary>
        private void ShowPersonalInfo()
        {
            if (_personalInfoShown) return;
            _personalInfoShown = true;

            PersonalInfoHost.Visibility = Visibility.Visible;
            double from = PersonalInfoHost.ActualHeight; // قد تكون في منتصف حركة إخفاء
            PersonalInfoHost.UpdateLayout();
            double width = PersonalInfoHost.ActualWidth > 0 ? PersonalInfoHost.ActualWidth : double.PositiveInfinity;
            PersonalInfoPanel.Measure(new Size(width, double.PositiveInfinity));
            double to = PersonalInfoPanel.DesiredSize.Height;

            AnimateCurtain(from, to, () =>
            {
                // بعد انتهاء الحركة: ارتفاع تلقائي ليتكيف مع تغيّر المحتوى
                PersonalInfoHost.BeginAnimation(HeightProperty, null);
                PersonalInfoHost.Height = double.NaN;
            });
        }

        /// <summary>
        /// إخفاء لوحة المعلومات والدورات بصعود سلس مثل الستارة
        /// </summary>
        private void HidePersonalInfo()
        {
            if (!_personalInfoShown) return;
            _personalInfoShown = false;

            AnimateCurtain(PersonalInfoHost.ActualHeight, 0, () =>
            {
                PersonalInfoHost.BeginAnimation(HeightProperty, null);
                PersonalInfoHost.Height = 0;
                PersonalInfoHost.Visibility = Visibility.Collapsed; // لا تصلها Tab وهي مخفية
            });
        }

        private void CurtainToggle_Click(object sender, RoutedEventArgs e)
        {
            if (_personalInfoShown) HidePersonalInfo();
            else ShowPersonalInfo();
        }

        /// <summary>
        /// تدوير سهم الستارة: للأسفل (▼) واللوحة مخفية، وللأعلى (▲) وهي ظاهرة
        /// </summary>
        private void RotateCurtainArrow(bool shown)
        {
            if (CurtainToggle.Template?.FindName("ChevronRotate", CurtainToggle) is not RotateTransform rotate)
                return;
            rotate.BeginAnimation(RotateTransform.AngleProperty,
                new System.Windows.Media.Animation.DoubleAnimation(shown ? 180 : 0, TimeSpan.FromMilliseconds(350))
                {
                    EasingFunction = new System.Windows.Media.Animation.CubicEase
                    {
                        EasingMode = System.Windows.Media.Animation.EasingMode.EaseInOut
                    }
                });
        }

        private void AnimateCurtain(double from, double to, Action onCompleted)
        {
            RotateCurtainArrow(_personalInfoShown);
            bool showing = _personalInfoShown;
            var anim = new System.Windows.Media.Animation.DoubleAnimation(from, to, TimeSpan.FromMilliseconds(350))
            {
                EasingFunction = new System.Windows.Media.Animation.CubicEase
                {
                    EasingMode = System.Windows.Media.Animation.EasingMode.EaseInOut
                }
            };
            anim.Completed += (s, e) =>
            {
                // تجاهل نهاية حركة قديمة إذا انعكس الاتجاه أثناءها
                if (_personalInfoShown == showing) onCompleted();
            };
            PersonalInfoHost.BeginAnimation(HeightProperty, anim, System.Windows.Media.Animation.HandoffBehavior.SnapshotAndReplace);
        }

        /// <summary>
        /// إخفاء لوحة المعلومات والدورات عند خروج الماوس منها،
        /// إلا أثناء الإضافة/التعديل أو عند فتح قائمة منسدلة داخلها
        /// </summary>
        private void PersonalInfoPanel_MouseLeave(object sender, MouseEventArgs e)
        {
            if (isEditMode) return;
            if (GenderCombo.IsDropDownOpen || CycleCombo.IsDropDownOpen) return;
            HidePersonalInfo();
        }

        private void PatientsList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (PatientsList.SelectedItem == null) return;

            dynamic selected = PatientsList.SelectedItem;
            var patient = (Info)selected.Patient;

            // النقر المزدوج يقع عند الضغط الثاني: نؤجل الفتح حتى رفع الزر
            // حتى لا يقع الرفع على خريطة الأسنان في الصفحة الجديدة فيُحسب نقرة على سن
            if (Mouse.LeftButton != MouseButtonState.Pressed)
            {
                OpenPatientDetails(patient);
                return;
            }

            MouseButtonEventHandler? onUp = null;
            onUp = (_, _) =>
            {
                PreviewMouseLeftButtonUp -= onUp;
                // يُكمل الرفع طريقه في القائمة (تحرير الماوس)، والصفحة تُفتح بعده
                Dispatcher.BeginInvoke(() => OpenPatientDetails(patient));
            };
            PreviewMouseLeftButtonUp += onUp;
        }

        /// <summary>
        /// نقرة واحدة على اسم في بطاقات النافذة الرئيسية (زيارات اليوم، الزيارات القادمة،
        /// أكثر المرضى زيارة، آخر المرضى زيارة) تفتح صفحة المريض
        /// </summary>
        private object? _pressedVisitRow;

        /// <summary>
        /// الضغط يسجّل السطر فقط؛ الفتح عند رفع الزر. لو فُتحت الصفحة عند الضغط لوقع رفع الزر
        /// على خريطة الأسنان في الصفحة الجديدة وحُسب نقرة على السن الذي تحت المؤشر.
        /// </summary>
        private void VisitRankingRow_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            // النقرة الثانية من نقر مزدوج لا تفتح الصفحة مرة أخرى
            _pressedVisitRow = e.ClickCount == 1 ? sender : null;
        }

        private void VisitRankingRow_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            bool sameRow = ReferenceEquals(sender, _pressedVisitRow);
            _pressedVisitRow = null;
            if (!sameRow) return;
            if (sender is not FrameworkElement { DataContext: { } row }) return;
            if (row.GetType().GetProperty("Id")?.GetValue(row) is not int id) return;

            var patient = allPatients.FirstOrDefault(p => p.Id == id);
            if (patient == null) return;
            e.Handled = true;
            OpenPatientDetails(patient);
        }

        private PatientDetailsWindow OpenPatientDetails(Info patient)
        {
            string fullName = $"{patient.Fname} {patient.Midname} {patient.Lastname}";
            var detailsWindow = new PatientDetailsWindow(fullName, patient);

            detailsWindow.Closed += (s, args) =>
            {
                LoadPatients();
                var patientItem = allPatients.FirstOrDefault(p => p.Id == patient.Id);
                if (patientItem != null)
                {
                    PatientsList.SelectedItem = new
                    {
                        Patient = patientItem,
                        FullName = $"#{patientItem.Id}   {patientItem.Fname} {patientItem.Midname} {patientItem.Lastname}"
                    };
                }
                UpdateCycleCombo();
                LoadFinancialData();
            };

            detailsWindow.Show();
            return detailsWindow;
        }

        /// <summary>فتح دليل الاستخدام (قائمة "📖 دليل الاستخدام" أو F1). نافذة واحدة فقط مفتوحة في كل مرة</summary>
        private UserGuideWindow? _userGuideWindow;

        private void UserGuide_Click(object sender, RoutedEventArgs e)
        {
            if (_userGuideWindow != null)
            {
                if (_userGuideWindow.WindowState == WindowState.Minimized)
                    _userGuideWindow.WindowState = WindowState.Normal;
                _userGuideWindow.Activate();
                return;
            }
            _userGuideWindow = new UserGuideWindow { Owner = this };
            _userGuideWindow.Closed += (_, _) => _userGuideWindow = null;
            _userGuideWindow.Show(); // غير مشروطة: يبقى الدليل مفتوحاً أثناء العمل في البرنامج
        }

        /// <summary>نافذة عدد الأطباء المستخدمين للبرنامج وإعدادات إظهار الاسم</summary>
        private void Community_Click(object sender, RoutedEventArgs e)
        {
            new CommunityWindow { Owner = this }.ShowDialog();
            ShowDoctorsBadge(Services.CommunityService.CachedStats);
        }

        private void DoctorsBadge_Click(object sender, MouseButtonEventArgs e) => Community_Click(sender, e);

        /// <summary>شارة "عدد الأطباء" في لوحة العيادة: تُخفى إذا أُوقفت المشاركة أو لا توجد إحصاءات</summary>
        private void ShowDoctorsBadge(Services.CommunityService.Stats? stats)
        {
            if (!Services.CommunityService.IsConfigured || !Services.CommunityService.Enabled || stats == null || stats.Doctors <= 0)
            {
                DoctorsBadge.Visibility = Visibility.Collapsed;
                return;
            }
            DoctorsBadgeText.Text = string.Format(Localization.Loc.T("🦷 الأطباء المستخدمون للبرنامج: {0}"), stats.Doctors);
            DoctorsBadge.Visibility = Visibility.Visible;
        }

        /// <summary>الجولة التعريفية المصورة (قائمة "📖 المساعدة")</summary>
        private void TipsTour_Click(object sender, RoutedEventArgs e)
        {
            new TipsWindow { Owner = this }.ShowDialog();
        }

        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            if (e.Key == Key.F1)
            {
                e.Handled = true;
                UserGuide_Click(this, new RoutedEventArgs());
                return;
            }
            base.OnPreviewKeyDown(e);
        }

        private void AboutMenuItem_Click(object sender, RoutedEventArgs e)
        {
            new AboutWindow { Owner = this }.ShowDialog();
        }

        private void MenuItem_Click(object sender, RoutedEventArgs e)
        {
            var win = new ReportsWindow();
            win.Owner = this;
            win.ShowDialog();
        }
        #region Context Menu Methods - دوال القائمة السياقية

        /// <summary>
        /// التعديل من القائمة السياقية
        /// </summary>
        private void ContextMenu_Edit_Click(object sender, RoutedEventArgs e)
        {
            if (PatientsList.SelectedItem == null)
            {
                MessageBox.Show("يرجى تحديد مريض أولاً للتعديل", "تحذير", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            EditPatientButton_Click(sender, e);
        }

        /// <summary>
        /// حذف المريض من القائمة السياقية
        /// </summary>
        private void ContextMenu_Delete_Click(object sender, RoutedEventArgs e)
        {
            if (PatientsList.SelectedItem == null)
            {
                MessageBox.Show("يرجى تحديد مريض أولاً للحذف", "تحذير", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            dynamic selected = PatientsList.SelectedItem;
            var patientToDelete = selected.Patient as Info;

            if (patientToDelete == null)
            {
                MessageBox.Show("خطأ في تحديد المريض المراد حذفه", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            string patientName = $"{patientToDelete.Fname} {patientToDelete.Midname} {patientToDelete.Lastname}";
            string confirmMessage = $"هل أنت متأكد من حذف المريض:\n\n{patientName}\n\n" +
                                  "تحذير: سيتم حذف جميع البيانات المرتبطة بهذا المريض بما في ذلك:\n" +
                                  "• جميع العلاجات\n" +
                                  "• جميع المدفوعات\n" +
                                  "• جميع البيانات التاريخية\n\n" +
                                  "هذا الإجراء لا يمكن التراجع عنه!";

            MessageBoxResult result = MessageBox.Show(confirmMessage,
                                                    "تأكيد الحذف",
                                                    MessageBoxButton.YesNo,
                                                    MessageBoxImage.Warning,
                                                    MessageBoxResult.No);

            if (result == MessageBoxResult.Yes)
            {
                try
                {
                    DeletePatientWithRelatedData(patientToDelete.Id);
                    MessageBox.Show($"تم حذف المريض {patientName} وجميع البيانات المرتبطة به بنجاح",
                                  "تم الحذف",
                                  MessageBoxButton.OK,
                                  MessageBoxImage.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"حدث خطأ أثناء حذف المريض:\n{ex.Message}",
                                  "خطأ في الحذف",
                                  MessageBoxButton.OK,
                                  MessageBoxImage.Error);
                }
            }
        }

        private void DeletePatientWithRelatedData(int patientId)
        {
            var context = App.ServiceProvider?.GetService<ClinicContext>();
            if (context == null) return;

            try
            {
                using (var transaction = context.Database.BeginTransaction())
                {
                    // حذف العلاجات الحالية
                    var currentTreatments = context.CurrentTreats.Where(ct => ct.Pid == patientId).ToList();
                    if (currentTreatments.Any())
                    {
                        context.CurrentTreats.RemoveRange(currentTreatments);
                        context.SaveChanges();
                    }

                    // حذف العلاجات
                    var treatmentsList = context.Treatments.Where(t => t.Pid == patientId).ToList();
                    if (treatmentsList.Any())
                    {
                        context.Treatments.RemoveRange(treatmentsList);
                        context.SaveChanges();
                    }

                    // حذف بيانات المريض
                    var patient = context.Infos.FirstOrDefault(i => i.Id == patientId);
                    if (patient != null)
                    {
                        context.Infos.Remove(patient);
                        context.SaveChanges();
                    }

                    transaction.Commit();
                }

                LoadPatients();
                ClearPatientFields();
                if (EditPatientButton != null)
                    EditPatientButton.IsEnabled = false;
            }
            catch (Exception ex)
            {
                throw new Exception($"فشل في حذف المريض: {ex.Message}");
            }
        }

        private void ClearPatientFields()
        {
            FileNumberBox.Text = "";
            FnameBox.Text = "";
            MidnameBox.Text = "";
            LastnameBox.Text = "";
            AgeBox.Text = "";
            GenderCombo.SelectedItem = null; // مسح اختيار ComboBox
            MobileBox.Text = "";
            LinephoneBox.Text = "";
            AddressBox.Text = "";
            HealthBox.Text = "";
            VisitDateBox.Text = "";
            NextVisitBox.SelectedDate = null;
            CycleEditBox.Text = "";

            selectedPatient = null;
            PatientsList.SelectedItem = null;
            HidePersonalInfo();
        }

        #endregion
        #endregion
    }
}
