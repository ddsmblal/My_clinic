using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using My_clinic.Utils;

namespace My_clinic
{
    /// <summary>
    /// تعديل مدة الموعد وساعات الدوام المستخدمة في اختيار ساعة الزيارة القادمة وفحص التضارب
    /// </summary>
    public partial class AppointmentSettingsWindow : Window
    {
        private static readonly int[] SlotChoices = { 10, 15, 20, 30, 45, 60, 90, 120 };

        public AppointmentSettingsWindow()
        {
            InitializeComponent();

            foreach (int m in SlotChoices)
                SlotCombo.Items.Add(m.ToString());
            for (int i = 0; i <= 48; i++)
            {
                var t = TimeSpan.FromMinutes(30 * i);
                if (i < 48) StartCombo.Items.Add(AppointmentSettings.Format(t));
                if (i > 0) EndCombo.Items.Add(AppointmentSettings.Format(t));
            }

            Show(AppointmentSettings.SlotMinutes, AppointmentSettings.DayStart, AppointmentSettings.DayEnd);
        }

        private void Show(int slot, TimeSpan start, TimeSpan end)
        {
            SlotCombo.Text = slot.ToString();
            SelectOrAdd(StartCombo, AppointmentSettings.Format(start));
            SelectOrAdd(EndCombo, AppointmentSettings.Format(end));
        }

        /// <summary>وقت محفوظ خارج قائمة أنصاف الساعات يُضاف إليها حتى يظهر</summary>
        private static void SelectOrAdd(ComboBox combo, string text)
        {
            if (!combo.Items.Cast<string>().Contains(text))
            {
                int index = combo.Items.Cast<string>().TakeWhile(s => string.CompareOrdinal(s, text) < 0).Count();
                combo.Items.Insert(index, text);
            }
            combo.SelectedItem = text;
        }

        private void Defaults_Click(object sender, RoutedEventArgs e) =>
            Show(AppointmentSettings.DefaultSlotMinutes, AppointmentSettings.DefaultStart, AppointmentSettings.DefaultEnd);

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            if (!int.TryParse(SlotCombo.Text.Trim(), out int slot) || slot < 5 || slot > 240)
            {
                MessageBox.Show("مدة الموعد يجب أن تكون عدداً من الدقائق بين 5 و 240.", "قيمة غير صحيحة",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                SlotCombo.Focus();
                return;
            }
            if (!AppointmentSettings.TryParseTime(StartCombo.SelectedItem as string ?? "", out var start)
                || !AppointmentSettings.TryParseTime(EndCombo.SelectedItem as string ?? "", out var end)
                || end <= start)
            {
                MessageBox.Show("نهاية الدوام يجب أن تكون بعد بدايته.", "قيمة غير صحيحة",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            try
            {
                AppointmentSettings.Save(slot, start, end);
                DialogResult = true;
            }
            catch (Exception ex)
            {
                MessageBox.Show($"تعذر حفظ إعدادات المواعيد: {ex.Message}", "خطأ",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }
    }
}
