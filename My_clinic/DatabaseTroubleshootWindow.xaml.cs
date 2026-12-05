using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using My_clinic.Helpers;
using My_clinic.Models;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using WinForms = System.Windows.Forms;

namespace My_clinic
{
    public partial class DatabaseTroubleshootWindow : Window
    {
        private readonly ClinicContext _context;
        private readonly string _connectionString;
        private readonly StringBuilder _logBuilder;

        public DatabaseTroubleshootWindow()
        {
            InitializeComponent();
            _context = App.ServiceProvider.GetRequiredService<ClinicContext>();
            _connectionString = _context.Database.GetConnectionString();
            _logBuilder = new StringBuilder();

            LogMessage("=== بدء جلسة استكشاف الأخطاء ===");
            LogMessage($"الوقت: {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            LogMessage($"مسار قاعدة البيانات: {DatabaseHelper.GetDatabasePath(_connectionString)}");
            LogMessage("");
        }

        private void LogMessage(string message)
        {
            var timestamp = DateTime.Now.ToString("HH:mm:ss");
            var logEntry = $"[{timestamp}] {message}";

            _logBuilder.AppendLine(logEntry);
            txtLog.Text = _logBuilder.ToString();
            txtLog.ScrollToEnd();
        }

        private async void BtnCheckConnection_Click(object sender, RoutedEventArgs e)
        {
            LogMessage("جاري فحص الاتصال بقاعدة البيانات...");
            SetStatus("فحص الاتصال...", System.Windows.Media.Brushes.Blue);

            try
            {
                var status = await ConnectionManager.GetConnectionStatusAsync();

                LogMessage($"حالة الاتصال: {(status.IsHealthy ? "سليم" : "يوجد مشاكل")}");
                LogMessage($"إمكانية الاتصال: {status.CanConnect}");
                LogMessage($"وجود قاعدة البيانات: {status.DatabaseExists}");
                LogMessage($"الاستجابة: {status.IsResponding}");

                if (status.IsHealthy)
                {
                    LogMessage($"عدد السجلات: {status.RecordCount}");
                    SetStatus("الاتصال سليم", System.Windows.Media.Brushes.Green);
                }
                else
                {
                    LogMessage($"رسالة الخطأ: {status.ErrorMessage}");
                    SetStatus("يوجد مشاكل في الاتصال", System.Windows.Media.Brushes.Red);
                }

                // فحص إضافي للملف
                var dbPath = DatabaseHelper.GetDatabasePath(_connectionString);
                if (File.Exists(dbPath))
                {
                    var fileInfo = new FileInfo(dbPath);
                    LogMessage($"حجم ملف قاعدة البيانات: {DatabaseHelper.FormatFileSize(fileInfo.Length)}");
                    LogMessage($"تاريخ آخر تعديل: {fileInfo.LastWriteTime:yyyy-MM-dd HH:mm:ss}");

                    // فحص حالة الملف
                    var isInUse = await DatabaseHelper.IsDatabaseInUseAsync(_connectionString);
                    LogMessage($"حالة الملف: {(isInUse ? "قيد الاستخدام" : "متاح")}");
                }
                else
                {
                    LogMessage("تحذير: ملف قاعدة البيانات غير موجود!");
                }
            }
            catch (Exception ex)
            {
                LogMessage($"خطأ في فحص الاتصال: {ex.Message}");
                SetStatus("فشل فحص الاتصال", System.Windows.Media.Brushes.Red);
            }

            LogMessage("");
        }

        private async void BtnForceCloseConnections_Click(object sender, RoutedEventArgs e)
        {
            LogMessage("جاري إغلاق جميع الاتصالات بقوة...");
            SetStatus("إغلاق الاتصالات...", System.Windows.Media.Brushes.Orange);

            try
            {
                await ConnectionManager.ForceCloseAllEntityFrameworkConnectionsAsync();
                LogMessage("تم إغلاق اتصالات Entity Framework بنجاح");

                await DatabaseHelper.ForceCloseAllConnectionsAsync(_connectionString);
                LogMessage("تم إغلاق جميع اتصالات SQL Server");

                // انتظار للتأكد
                await Task.Delay(3000);
                LogMessage("انتهت عملية إغلاق الاتصالات");

                SetStatus("تم إغلاق الاتصالات", System.Windows.Media.Brushes.Green);
            }
            catch (Exception ex)
            {
                LogMessage($"خطأ في إغلاق الاتصالات: {ex.Message}");
                SetStatus("فشل إغلاق الاتصالات", System.Windows.Media.Brushes.Red);
            }

            LogMessage("");
        }

        private async void BtnFindBlockingProcesses_Click(object sender, RoutedEventArgs e)
        {
            LogMessage("البحث عن العمليات التي تستخدم قاعدة البيانات...");
            SetStatus("البحث عن العمليات...", System.Windows.Media.Brushes.Blue);

            try
            {
                var processes = await DatabaseHelper.GetProcessesUsingDatabaseAsync(_connectionString);

                if (processes.Any())
                {
                    LogMessage($"تم العثور على {processes.Count} عملية:");
                    foreach (var process in processes)
                    {
                        LogMessage($"  - {process}");
                    }
                    SetStatus($"تم العثور على {processes.Count} عملية", System.Windows.Media.Brushes.Orange);
                }
                else
                {
                    LogMessage("لم يتم العثور على عمليات تستخدم قاعدة البيانات");
                    SetStatus("لا توجد عمليات مانعة", System.Windows.Media.Brushes.Green);
                }

                // فحص العمليات العامة
                LogMessage("فحص العمليات العامة:");
                var allProcesses = Process.GetProcesses();
                var sqlProcesses = allProcesses.Where(p =>
                    p.ProcessName.Contains("sql", StringComparison.OrdinalIgnoreCase) ||
                    p.ProcessName.Contains("localdb", StringComparison.OrdinalIgnoreCase))
                    .ToList();

                foreach (var process in sqlProcesses)
                {
                    try
                    {
                        LogMessage($"  SQL Process: {process.ProcessName} (ID: {process.Id})");
                    }
                    catch
                    {
                        // تجاهل الأخطاء في قراءة العملية
                    }
                }
            }
            catch (Exception ex)
            {
                LogMessage($"خطأ في البحث عن العمليات: {ex.Message}");
                SetStatus("فشل البحث عن العمليات", System.Windows.Media.Brushes.Red);
            }

            LogMessage("");
        }

        private async void BtnRepairDatabase_Click(object sender, RoutedEventArgs e)
        {
            var result = MessageBox.Show(
                "هل أنت متأكد من إصلاح قاعدة البيانات؟\nقد تستغرق هذه العملية وقتاً طويلاً.",
                "تأكيد الإصلاح",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (result != MessageBoxResult.Yes)
                return;

            LogMessage("بدء عملية إصلاح قاعدة البيانات...");
            SetStatus("إصلاح قاعدة البيانات...", System.Windows.Media.Brushes.Blue);

            try
            {
                // محاولة إصلاح قاعدة البيانات باستخدام DBCC
                var builder = new SqlConnectionStringBuilder(_connectionString);
                var databaseName = Path.GetFileNameWithoutExtension(builder.AttachDBFilename);

                var masterConnectionString = new SqlConnectionStringBuilder(_connectionString)
                {
                    InitialCatalog = "master",
                    AttachDBFilename = ""
                }.ToString();

                using var connection = new SqlConnection(masterConnectionString);
                await connection.OpenAsync();

                // فحص سلامة قاعدة البيانات
                LogMessage("فحص سلامة قاعدة البيانات...");
                string checkCommand = $"DBCC CHECKDB('{databaseName}') WITH NO_INFOMSGS";

                using var checkCmd = new SqlCommand(checkCommand, connection);
                checkCmd.CommandTimeout = 600; // 10 دقائق
                await checkCmd.ExecuteNonQueryAsync();

                LogMessage("تم فحص قاعدة البيانات بنجاح");

                // إصلاح الأخطاء إذا وُجدت
                LogMessage("إصلاح الأخطاء المكتشفة...");
                string repairCommand = $"DBCC CHECKDB('{databaseName}', REPAIR_ALLOW_DATA_LOSS) WITH NO_INFOMSGS";

                using var repairCmd = new SqlCommand(repairCommand, connection);
                repairCmd.CommandTimeout = 600;
                await repairCmd.ExecuteNonQueryAsync();

                LogMessage("تم إصلاح قاعدة البيانات بنجاح");
                SetStatus("تم الإصلاح بنجاح", System.Windows.Media.Brushes.Green);
            }
            catch (Exception ex)
            {
                LogMessage($"خطأ في إصلاح قاعدة البيانات: {ex.Message}");
                SetStatus("فشل الإصلاح", System.Windows.Media.Brushes.Red);
            }

            LogMessage("");
        }

        private async void BtnRestartServices_Click(object sender, RoutedEventArgs e)
        {
            LogMessage("إعادة تشغيل خدمات قاعدة البيانات...");
            SetStatus("إعادة تشغيل الخدمات...", System.Windows.Media.Brushes.Blue);

            try
            {
                await ConnectionManager.RestartDatabaseServicesAsync();
                LogMessage("تم إعادة تشغيل خدمات قاعدة البيانات بنجاح");

                // اختبار الاتصال بعد إعادة التشغيل
                var isHealthy = await ConnectionManager.TestConnectionHealthAsync();
                LogMessage($"حالة الاتصال بعد إعادة التشغيل: {(isHealthy ? "سليم" : "يوجد مشاكل")}");

                SetStatus("تم إعادة التشغيل بنجاح", System.Windows.Media.Brushes.Green);
            }
            catch (Exception ex)
            {
                LogMessage($"خطأ في إعادة تشغيل الخدمات: {ex.Message}");
                SetStatus("فشل إعادة التشغيل", System.Windows.Media.Brushes.Red);
            }

            LogMessage("");
        }

        private void BtnClearLog_Click(object sender, RoutedEventArgs e)
        {
            _logBuilder.Clear();
            txtLog.Text = "";
            LogMessage("=== تم مسح السجل ===");
            SetStatus("تم مسح السجل", System.Windows.Media.Brushes.Gray);
        }

        private void BtnSaveLog_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                using var saveDialog = new WinForms.SaveFileDialog();
                saveDialog.Title = Localization.Loc.T("حفظ سجل استكشاف الأخطاء");
                saveDialog.Filter = Localization.Loc.T("ملفات نصية (*.txt)|*.txt|جميع الملفات (*.*)|*.*");
                saveDialog.FileName = $"database_troubleshoot_{DateTime.Now:yyyy-MM-dd_HH-mm-ss}.txt";

                if (saveDialog.ShowDialog() == WinForms.DialogResult.OK)
                {
                    File.WriteAllText(saveDialog.FileName, _logBuilder.ToString(), Encoding.UTF8);
                    LogMessage($"تم حفظ السجل في: {saveDialog.FileName}");
                    SetStatus("تم حفظ السجل", System.Windows.Media.Brushes.Green);
                }
            }
            catch (Exception ex)
            {
                LogMessage($"خطأ في حفظ السجل: {ex.Message}");
                SetStatus("فشل حفظ السجل", System.Windows.Media.Brushes.Red);
            }
        }

        private void SetStatus(string message, System.Windows.Media.Brush color)
        {
            txtStatus.Text = message;
            txtStatus.Foreground = color;
        }

        private void BtnClose_Click(object sender, RoutedEventArgs e)
        {
            this.Close();
        }

        protected override void OnClosed(EventArgs e)
        {
            LogMessage("=== انتهاء جلسة استكشاف الأخطاء ===");
            _context?.Dispose();
            base.OnClosed(e);
        }
    }
}