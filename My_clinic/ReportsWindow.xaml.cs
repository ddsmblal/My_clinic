using Microsoft.Extensions.DependencyInjection;
using My_clinic.Models;
using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace My_clinic
{
    public partial class ReportsWindow : Window
    {
        /// <summary>التقرير الذي يُعرض فور فتح النافذة (من قائمة "التقارير" في النافذة الرئيسية)</summary>
        public enum StartReport { None, DailyPatients, Payments }

        public ReportsWindow(StartReport start) : this()
        {
            if (start == StartReport.None) return;
            Loaded += (_, _) =>
            {
                if (start == StartReport.DailyPatients)
                {
                    ReportTabs.SelectedItem = StatsTab;
                    ShowPatientsStats_Click(this, new RoutedEventArgs());
                }
                else if (start == StartReport.Payments)
                {
                    ReportTabs.SelectedItem = FinanceTab;
                    ShowFinanceReport_Click(this, new RoutedEventArgs());
                    FinanceTabs.SelectedItem = FinancePaymentsTab;
                }
            };
        }

        public ReportsWindow()
        {
            InitializeComponent();

            // الفترة الافتراضية = اليوم (من اليوم إلى اليوم) → التقرير اليومي مباشرة
            FinanceStartDate.SelectedDate = DateTime.Today;
            TypeStartDate.SelectedDate = DateTime.Today;
            StatsStartDate.SelectedDate = DateTime.Today;
            FinanceEndDate.SelectedDate = DateTime.Today;
            TypeEndDate.SelectedDate = DateTime.Today;
            StatsEndDate.SelectedDate = DateTime.Today;

            var prompt = new[] { new ChartRow("اعرض التقرير لرؤية الرسم البياني", "", 0, 1, Visibility.Collapsed) };
            FinanceChart.ItemsSource = prompt;
            TypeChart.ItemsSource = prompt;
            NewPatientsChart.ItemsSource = prompt;
            MostVisitedChart.ItemsSource = prompt;
        }

        private sealed record ChartRow(string Label, string Display, double Magnitude, double Maximum, Visibility BarVisibility);

        private static void ShowChart(ItemsControl chart, IEnumerable<(string Label, decimal Value)> values, string unit = "")
        {
            var points = values.ToList();
            if (points.Count == 0)
            {
                chart.ItemsSource = new[] { new ChartRow("لا توجد بيانات للفترة المحددة", "", 0, 1, Visibility.Collapsed) };
                return;
            }

            double maximum = Math.Max(1, (double)points.Max(point => Math.Abs(point.Value)));
            chart.ItemsSource = points.Select(point => new ChartRow(
                point.Label, $"{point.Value:#,##0.##}{unit}", (double)Math.Abs(point.Value), maximum, Visibility.Visible)).ToList();
        }

        /// <summary>
        /// هل التاريخ ضمن الفترة؟ المقارنة باليوم فقط، لأن تواريخ الجلسات تحمل الساعة أيضاً
        /// (2026/12/01 14:30 يجب أن يدخل في تقرير يوم 2026/12/01)
        /// </summary>
        private static bool InRange(DateTime date, DateTime? start, DateTime? end) =>
            start.HasValue && end.HasValue && date.Date >= start.Value.Date && date.Date <= end.Value.Date;

        // 1. بيان مالي كامل بين تاريخين
        private void ShowFinanceReport_Click(object sender, RoutedEventArgs e)
        {
            DateTime? start = FinanceStartDate.SelectedDate;
            DateTime? end = FinanceEndDate.SelectedDate;
            if (start == null || end == null)
            {
                MessageBox.Show("يرجى تحديد تاريخ البداية والنهاية.");
                return;
            }

            using var context = App.ServiceProvider.GetService<ClinicContext>();
            var allTreatments = context.Treatments
                .Where(t => t.TreatDate != null)
                .ToList();

            var treatments = allTreatments
                .Where(t =>
                    DateTime.TryParse(t.TreatDate, out var date) &&
                    InRange(date, start, end)
                ).ToList();

            FinanceReportGrid.ItemsSource = ToTreatmentRows(context, treatments);
            decimal total = treatments.Sum(t => t.Price ?? 0);

            // الدفعات المقبوضة فعلياً في نفس الفترة (من جلسات العلاج)
            var payments = context.CurrentTreats
                .Where(c => c.TreatDate != null && c.PaidAmount != null && c.PaidAmount != 0)
                .ToList()
                .Where(c =>
                    DateTime.TryParse(c.TreatDate, out var date) &&
                    InRange(date, start, end))
                .ToList();

            var patientNames = GetPatientNames(context, payments.Select(p => p.Pid));

            FinancePaymentsGrid.ItemsSource = payments
                .OrderBy(p => DateTime.Parse(p.TreatDate!))
                .Select(p => new
                {
                    PatientId = p.Pid,
                    اسم_المريض = patientNames.TryGetValue(p.Pid, out var name) ? name : "غير محدد",
                    التاريخ = p.TreatDate,
                    السن = Helpers.JawSession.Label(p.ToothNumber),
                    المعالجة = p.CurrentTreat1,
                    المبلغ_المقبوض = p.PaidAmount ?? 0,
                    الدورة = p.Cycle
                })
                .ToList();

            decimal paid = payments.Sum(p => (decimal)(p.PaidAmount ?? 0));
            ShowChart(FinanceChart, payments.Count == 0 && treatments.Count == 0
                ? Array.Empty<(string, decimal)>()
                : new[] { ("المطلوب", total), ("المقبوض فعلياً", paid) }, " ل.س");

            // عدد الصفوف في عنوان كل تبويب، والانتقال تلقائياً إلى التبويب الذي فيه بيانات
            // (الدفعات أولاً) حتى لا يظهر المجموع بدون أسماء المرضى
            FinancePaymentsTab.Header = $"💵 الدفعات (المبلغ المقبوض فعلياً) — {payments.Count}";
            FinanceTreatmentsTab.Header = $"📋 المعالجات المضافة (المبلغ المطلوب) — {treatments.Count}";
            if (FinanceTabs.SelectedItem == FinancePaymentsTab || FinanceTabs.SelectedItem == FinanceTreatmentsTab)
                FinanceTabs.SelectedItem = payments.Count > 0 || treatments.Count == 0 ? FinancePaymentsTab : FinanceTreatmentsTab;

            FinanceTotalText.Text = $"المطلوب (المعالجات): {total:N0} ل.س";
            FinancePaidText.Text = $"المقبوض فعلياً: {paid:N0} ل.س ({payments.Count} دفعة)";
            FinanceDiffText.Text = $"الفرق: {total - paid:N0} ل.س";
        }

        // 2. بيان نوع المعالجة بين تاريخين
        private void ShowTypeReport_Click(object sender, RoutedEventArgs e)
        {
            DateTime? start = TypeStartDate.SelectedDate;
            DateTime? end = TypeEndDate.SelectedDate;
            string code = TypeCodeCombo.Text?.Trim();
            if (start == null || end == null || string.IsNullOrWhiteSpace(code))
            {
                MessageBox.Show("يرجى تحديد نوع المعالجة والتواريخ.");
                return;
            }

            using var context = App.ServiceProvider.GetService<ClinicContext>();
            var allTreatments = context.Treatments
                .Where(t => t.TreatDate != null &&
                            t.TreatmentCode != null &&
                            t.TreatmentCode.Contains(code))
                .ToList();

            var treatments = allTreatments
                .Where(t =>
                    DateTime.TryParse(t.TreatDate, out var date) &&
                    InRange(date, start, end)
                ).ToList();

            TypeReportGrid.ItemsSource = ToTreatmentRows(context, treatments);
            ShowChart(TypeChart, treatments.GroupBy(t => DateTime.Parse(t.TreatDate!).Date)
                .OrderBy(group => group.Key).Select(group => (group.Key.ToString("yyyy/MM/dd"), (decimal)group.Count())));
        }

        /// <summary>
        /// جلب أسماء المرضى (الاسم الثلاثي) حسب أرقامهم
        /// </summary>
        private static Dictionary<int, string> GetPatientNames(ClinicContext context, IEnumerable<int> ids)
        {
            var patientIds = ids.Distinct().ToList();
            return context.Infos
                .Where(i => patientIds.Contains(i.Id))
                .ToDictionary(i => i.Id, i => $"{i.Fname} {i.Midname} {i.Lastname}".Trim());
        }

        /// <summary>
        /// تحويل المعالجات إلى صفوف عرض باسم المريض بدل رقمه
        /// (PatientId يبقى للنقر المزدوج لكنه مخفي من الجدول)
        /// </summary>
        private static List<object> ToTreatmentRows(ClinicContext context, List<Treatment> treatments)
        {
            var names = GetPatientNames(context, treatments.Select(t => t.Pid));
            return treatments
                .OrderBy(t => DateTime.TryParse(t.TreatDate, out var d) ? d : DateTime.MinValue)
                .Select(t => (object)new
                {
                    PatientId = t.Pid,
                    اسم_المريض = names.TryGetValue(t.Pid, out var name) ? name : "غير محدد",
                    التاريخ = t.TreatDate,
                    السن = t.Tooth,
                    المعالجة = t.Treatment1,
                    الكود = t.TreatmentCode,
                    السعر = t.Price ?? 0,
                    الدورة = t.Cycle
                })
                .ToList();
        }

        /// <summary>
        /// إخفاء أعمدة الأرقام الداخلية من كل جداول التقارير
        /// </summary>
        private void ReportGrid_AutoGeneratingColumn(object sender, DataGridAutoGeneratingColumnEventArgs e)
        {
            if (e.PropertyName is "PatientId" or "Pid" or "Id")
                e.Cancel = true;
            else
                e.Column.Header = e.PropertyName.Replace('_', ' ');
        }

        // 3. تقرير المرضى الإحصائي
        private void ShowPatientsStats_Click(object sender, RoutedEventArgs e)
        {
            DateTime? start = StatsStartDate.SelectedDate;
            DateTime? end = StatsEndDate.SelectedDate;

            if (start == null || end == null)
            {
                MessageBox.Show("يرجى تحديد تاريخ البداية والنهاية.");
                return;
            }

            using var context = App.ServiceProvider.GetService<ClinicContext>();

            try
            {
                ShowNewPatientsReport(context, start.Value, end.Value);
                ShowMostVisitedPatientsReport(context, start.Value, end.Value);
                ShowAgeStatistics(context);
                ShowGenderAndGeneralStats(context, start.Value, end.Value);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"حدث خطأ أثناء إنشاء التقرير: {ex.Message}");
            }
        }

        private void ShowNewPatientsReport(ClinicContext context, DateTime start, DateTime end)
        {
            // نجد المرضى الجدد باستخدام حقل visit_date
            var allPatients = context.Infos
                .Where(i => i.VisitDate != null)
                .ToList();

            // فلترة المرضى حسب تاريخ الزيارة الأولى
            var newPatients = allPatients
                .Where(patient =>
                    DateTime.TryParse(patient.VisitDate, out var visitDate) &&
                    InRange(visitDate, start, end))
                .Select(patient => new
                {
                    PatientId = patient.Id,
                    اسم_المريض = $"{patient.Fname} {patient.Midname} {patient.Lastname}",
                    رقم_الهاتف = patient.Mobile ?? "",
                    تاريخ_أول_زيارة = DateTime.Parse(patient.VisitDate).ToString("yyyy-MM-dd"),
                    عدد_المعالجات = context.Treatments.Count(t => t.Pid == patient.Id),
                    إجمالي_الإيرادات = context.Treatments.Where(t => t.Pid == patient.Id).Sum(t => t.Price ?? 0)
                })
                .OrderBy(x => x.تاريخ_أول_زيارة)
                .ToList();

            NewPatientsGrid.ItemsSource = newPatients;
            ShowChart(NewPatientsChart, newPatients.GroupBy(patient => patient.تاريخ_أول_زيارة)
                .Select(group => (group.Key, (decimal)group.Count())));
            NewPatientsCount.Text = $"عدد المرضى الجدد: {newPatients.Count} مريض";
        }

        private void ShowMostVisitedPatientsReport(ClinicContext context, DateTime start, DateTime end)
        {
            var allTreatments = context.Treatments
                .Where(t => t.TreatDate != null && t.Pid != null)
                .ToList();

            var treatmentCounts = allTreatments
                .Where(t =>
                    DateTime.TryParse(t.TreatDate, out var date) &&
                    InRange(date, start, end))
                .GroupBy(t => t.Pid)
                .Select(g => new
                {
                    PatientId = g.Key,
                    TreatmentCount = g.Count(),
                    TotalRevenue = g.Sum(t => t.Price ?? 0),
                    LastVisit = g.Max(t => DateTime.Parse(t.TreatDate))
                })
                .OrderByDescending(x => x.TreatmentCount)
                .Take(50)
                .ToList();

            var mostVisitedPatients = treatmentCounts
                .Select(tc =>
                {
                    var patient = context.Infos.FirstOrDefault(i => i.Id == tc.PatientId);
                    return new
                    {
                        PatientId = tc.PatientId,
                        اسم_المريض = patient != null ? $"{patient.Fname} {patient.Midname} {patient.Lastname}" : "غير محدد",
                        رقم_الهاتف = patient?.Mobile ?? "",
                        عدد_الزيارات = tc.TreatmentCount,
                        إجمالي_الإيرادات = tc.TotalRevenue,
                        آخر_زيارة = tc.LastVisit.ToString("yyyy-MM-dd")
                    };
                })
                .ToList();

            MostVisitedGrid.ItemsSource = mostVisitedPatients;
            ShowChart(MostVisitedChart, mostVisitedPatients.Take(10)
                .Select(patient => (patient.اسم_المريض, (decimal)patient.عدد_الزيارات)));
            MostVisitedCount.Text = $"أكثر {mostVisitedPatients.Count} مريض زيارة في الفترة المحددة";
        }

        private void ShowAgeStatistics(ClinicContext context)
        {
            var patients = context.Infos.ToList();

            // إحصائيات حسب سنة الزيارة الأولى
            var visitYearStats = patients
                .Where(p => !string.IsNullOrEmpty(p.VisitDate) && DateTime.TryParse(p.VisitDate, out _))
                .GroupBy(p => DateTime.Parse(p.VisitDate).Year)
                .Select(g => new
                {
                    سنة_أول_زيارة = g.Key,
                    عدد_المرضى = g.Count(),
                    النسبة_المئوية = Math.Round((double)g.Count() / patients.Count * 100, 1)
                })
                .OrderByDescending(x => x.سنة_أول_زيارة)
                .ToList();

            // إضافة إحصائيات شهرية للسنة الحالية
            var currentYear = DateTime.Now.Year;
            var currentYearStats = patients
                .Where(p => !string.IsNullOrEmpty(p.VisitDate) &&
                           DateTime.TryParse(p.VisitDate, out var date) &&
                           date.Year == currentYear)
                .GroupBy(p => DateTime.Parse(p.VisitDate).Month)
                .Select(g => new
                {
                    سنة_أول_زيارة = $"شهر {g.Key} - {currentYear}",
                    عدد_المرضى = g.Count(),
                    النسبة_المئوية = Math.Round((double)g.Count() / patients.Count * 100, 1)
                })
                .ToList();

            var combinedStats = visitYearStats.Cast<object>().ToList();
            if (currentYearStats.Any())
            {
                combinedStats.AddRange(currentYearStats.Cast<object>());
            }

            AgeStatsGrid.ItemsSource = combinedStats;
            AgeStatsTitle.Text = $"توزيع المرضى حسب تاريخ الزيارة الأولى (إجمالي: {patients.Count} مريض)";
        }

        private void ShowGenderAndGeneralStats(ClinicContext context, DateTime start, DateTime end)
        {
            var patients = context.Infos.ToList();
            var allTreatments = context.Treatments.ToList();

            var genderStats = new[]
            {
                new { النوع = "ذكر", العدد = patients.Count(p => IsLikelyMale(p.Fname)), النسبة = "تقديرية" },
                new { النوع = "أنثى", العدد = patients.Count(p => IsLikelyFemale(p.Fname)), النسبة = "تقديرية" },
                new { النوع = "غير محدد", العدد = patients.Count(p => !IsLikelyMale(p.Fname) && !IsLikelyFemale(p.Fname)), النسبة = "تقديرية" }
            };

            GenderStatsGrid.ItemsSource = genderStats;

            var treatmentsInPeriod = allTreatments
                .Where(t => t.TreatDate != null &&
                           DateTime.TryParse(t.TreatDate, out var date) &&
                           InRange(date, start, end))
                .ToList();

            var newPatientsInPeriod = patients
                .Where(p => !string.IsNullOrEmpty(p.VisitDate) &&
                           DateTime.TryParse(p.VisitDate, out var visitDate) &&
                           InRange(visitDate, start, end))
                .Count();

            TotalPatientsText.Text = $"إجمالي المرضى في النظام: {patients.Count} مريض";
            TotalTreatmentsText.Text = $"إجمالي المعالجات في الفترة: {treatmentsInPeriod.Count} معالجة";

            if (patients.Count > 0)
            {
                var avgTreatments = (double)treatmentsInPeriod.Count / patients.Count;
                AvgTreatmentsText.Text = $"متوسط المعالجات لكل مريض: {avgTreatments:F1} | مرضى جدد في الفترة: {newPatientsInPeriod}";
            }

            var totalRevenue = treatmentsInPeriod.Sum(t => t.Price ?? 0);
            TotalRevenueText.Text = $"إجمالي الإيرادات في الفترة: {totalRevenue:N0} ل.س";
        }

        private bool IsLikelyMale(string firstName)
        {
            if (string.IsNullOrEmpty(firstName)) return false;
            var maleNames = new[] { "أحمد", "محمد", "علي", "حسن", "حسين", "خالد", "عمر", "يوسف", "إبراهيم", "عبد" };
            return maleNames.Any(name => firstName.Contains(name));
        }

        private bool IsLikelyFemale(string firstName)
        {
            if (string.IsNullOrEmpty(firstName)) return false;
            var femaleNames = new[] { "فاطمة", "عائشة", "خديجة", "زينب", "مريم", "سارة", "نور", "رنا", "ليلى", "نادية" };
            return femaleNames.Any(name => firstName.Contains(name));
        }

        // دالة مشتركة لتحميل أكواد المعالجة
        private List<string> LoadTreatmentCodes(ClinicContext context)
        {
            try
            {
                var allCodes = context.Treatments
                    .Where(t => t.TreatmentCode != null && t.TreatmentCode.Trim() != "")
                    .Select(t => t.TreatmentCode.Trim())
                    .Distinct()
                    .ToList();

                if (!allCodes.Any())
                {
                    return new List<string> { "لا توجد أكواد معالجة" };
                }

                var expandedCodes = new HashSet<string>();

                foreach (var code in allCodes)
                {
                    expandedCodes.Add(code);

                    if (code.Contains('.'))
                    {
                        var parts = code.Split('.', StringSplitOptions.RemoveEmptyEntries);
                        foreach (var part in parts)
                        {
                            if (!string.IsNullOrWhiteSpace(part.Trim()))
                            {
                                expandedCodes.Add(part.Trim());
                            }
                        }
                    }
                }

                return expandedCodes.OrderBy(c => c).ToList();
            }
            catch (Exception ex)
            {
                return new List<string> { $"خطأ: {ex.Message}" };
            }
        }

        private void TypeCodeCombo_Loaded(object sender, RoutedEventArgs e)
        {
            try
            {
                using var context = App.ServiceProvider.GetService<ClinicContext>();
                var treatmentCodes = LoadTreatmentCodes(context);
                TypeCodeCombo.ItemsSource = treatmentCodes;
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في تحميل أنواع المعالجات: {ex.Message}");
            }
        }

        // 4. المرضى المدينون
        private void ShowDebtorsReport_Click(object sender, RoutedEventArgs e)
        {
            using var context = App.ServiceProvider.GetService<ClinicContext>();
            var patients = context.Infos.ToList();

            var result = patients.Select(p => new
            {
                PatientId = p.Id,
                اسم_المريض = $"{p.Fname} {p.Midname} {p.Lastname}",
                رقم_الهاتف = p.Mobile,
                المستحق = context.Treatments.Where(t => t.Pid == p.Id).Sum(t => t.Price ?? 0),
                المدفوع = context.CurrentTreats.Where(c => c.Pid == p.Id).Sum(c => c.PaidAmount ?? 0),
                الرصيد = context.Treatments.Where(t => t.Pid == p.Id).Sum(t => t.Price ?? 0) -
                        context.CurrentTreats.Where(c => c.Pid == p.Id).Sum(c => c.PaidAmount ?? 0)
            })
            .Where(x => x.المدفوع < x.المستحق && x.المستحق > 0)
            .ToList();

            DebtorsReportGrid.ItemsSource = result;
        }

        // 5. المرضى المسددون
        private void ShowCompletedReport_Click(object sender, RoutedEventArgs e)
        {
            using var context = App.ServiceProvider.GetService<ClinicContext>();
            var patients = context.Infos.ToList();

            var result = patients.Select(p => new
            {
                PatientId = p.Id,
                اسم_المريض = $"{p.Fname} {p.Midname} {p.Lastname}",
                رقم_الهاتف = p.Mobile,
                المستحق = context.Treatments.Where(t => t.Pid == p.Id).Sum(t => t.Price ?? 0),
                المدفوع = context.CurrentTreats.Where(c => c.Pid == p.Id).Sum(c => c.PaidAmount ?? 0),
                الرصيد = context.Treatments.Where(t => t.Pid == p.Id).Sum(t => t.Price ?? 0) -
                        context.CurrentTreats.Where(c => c.Pid == p.Id).Sum(c => c.PaidAmount ?? 0)
            })
            .Where(x => x.المستحق > 0 && x.المدفوع >= x.المستحق)
            .ToList();

            CompletedReportGrid.ItemsSource = result;
        }

        // أحداث النقر المزدوج
        private void DebtorsReportGrid_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            var grid = sender as DataGrid;
            if (grid == null || grid.SelectedItem == null) return;

            dynamic selected = grid.SelectedItem;

            int patientId = 0;
            try
            {
                patientId = selected.PatientId;
            }
            catch
            {
                // محاولة أخرى لأسماء مختلفة
            }

            if (patientId > 0)
            {
                using var context = App.ServiceProvider.GetService<ClinicContext>();
                var patientInfo = context.Infos.FirstOrDefault(i => i.Id == patientId);
                if (patientInfo == null)
                {
                    MessageBox.Show("لم يتم العثور على المريض");
                    return;
                }
                PatientDetailsHelper.ShowPatientDetails(this, patientInfo);
            }
        }

        private void DataGrid_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            if (sender is not DataGrid grid || grid.SelectedItem == null)
                return;

            int patientId = 0;
            dynamic selected = grid.SelectedItem;

            try
            {
                patientId = selected.PatientId;
            }
            catch
            {
                try
                {
                    patientId = selected.Pid;
                }
                catch { }
            }

            if (patientId > 0)
            {
                using var context = App.ServiceProvider.GetService<ClinicContext>();
                var patientInfo = context.Infos.FirstOrDefault(i => i.Id == patientId);
                if (patientInfo == null)
                {
                    MessageBox.Show("لم يتم العثور على بيانات المريض");
                    return;
                }
                var win = new PatientDetailsWindow(patientId.ToString(), patientInfo);
                win.Owner = this;
                win.ShowDialog();

                // بعد إغلاق نافذة المريض: إعادة حساب التقرير نفسه، لأن المستخدم ربما أضاف أو حذف
                // معالجات/جلسات، وإلا يبقى الجدول يعرض البيانات القديمة (ومنها المحذوفة)
                RefreshReportFor(grid);
            }
        }

        private void RefreshReportFor(DataGrid grid)
        {
            try
            {
                if (grid == FinanceReportGrid || grid == FinancePaymentsGrid)
                    ShowFinanceReport_Click(grid, new RoutedEventArgs());
                else if (grid == TypeReportGrid)
                    ShowTypeReport_Click(grid, new RoutedEventArgs());
                else if (grid == NewPatientsGrid || grid == MostVisitedGrid)
                    ShowPatientsStats_Click(grid, new RoutedEventArgs());
                else if (grid == DebtorsReportGrid)
                    ShowDebtorsReport_Click(grid, new RoutedEventArgs());
                else if (grid == CompletedReportGrid)
                    ShowCompletedReport_Click(grid, new RoutedEventArgs());
            }
            catch (Exception ex)
            {
                MessageBox.Show($"تعذر تحديث التقرير: {ex.Message}");
            }
        }
    }
}
