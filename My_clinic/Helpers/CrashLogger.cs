using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;

namespace My_clinic.Helpers
{
    /// <summary>
    /// تسجيل الأخطاء غير المعالجة في ملف تقرير بدل إغلاق البرنامج بصمت.
    /// التقارير تُحفظ في: المستندات\Clinic Logs
    /// </summary>
    public static class CrashLogger
    {
        private static readonly object _lock = new();
        private static bool _registered;

        public static string LogDirectory { get; private set; } = ResolveLogDirectory();

        /// <summary>
        /// يجب استدعاؤها في أول سطر من مُنشئ App
        /// </summary>
        public static void Register(Application app)
        {
            if (_registered) return;
            _registered = true;

            // أخطاء واجهة المستخدم (أزرار، نوافذ...) - يمكن منع الإغلاق هنا
            app.DispatcherUnhandledException += OnDispatcherUnhandledException;

            // أخطاء من خيوط أخرى (Timer وغيره) - لا يمكن منع الإغلاق لكن نسجل السبب
            AppDomain.CurrentDomain.UnhandledException += (s, e) =>
            {
                var path = WriteReport(e.ExceptionObject as Exception, "AppDomain.UnhandledException (خطأ قاتل)");
                ShowError(e.ExceptionObject as Exception, path, fatal: true);
            };

            // أخطاء المهام غير المتزامنة غير المراقبة
            TaskScheduler.UnobservedTaskException += (s, e) =>
            {
                WriteReport(e.Exception, "TaskScheduler.UnobservedTaskException");
                e.SetObserved();
            };
        }

        private static void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            var path = WriteReport(e.Exception, "DispatcherUnhandledException");
            e.Handled = true; // منع إغلاق البرنامج
            ShowError(e.Exception, path, fatal: false);
        }

        /// <summary>
        /// كتابة تقرير خطأ وإرجاع مسار الملف (أو null عند الفشل)
        /// </summary>
        public static string? WriteReport(Exception? ex, string source)
        {
            try
            {
                var sb = new StringBuilder();
                sb.AppendLine("==================== تقرير خطأ - برنامج العيادة ====================");
                sb.AppendLine($"الوقت: {DateTime.Now:yyyy/MM/dd HH:mm:ss}");
                sb.AppendLine($"المصدر: {source}");
                sb.AppendLine();
                sb.AppendLine("---------- معلومات الجهاز ----------");
                sb.AppendLine($"Windows: {Environment.OSVersion}  | 64bit OS: {Environment.Is64BitOperatingSystem} | 64bit Process: {Environment.Is64BitProcess}");
                sb.AppendLine($".NET: {Environment.Version}");
                sb.AppendLine($"المستخدم: {Environment.UserName}  | الجهاز: {Environment.MachineName}");
                sb.AppendLine($"مجلد البرنامج: {AppContext.BaseDirectory}");
                sb.AppendLine($"مجلد العمل الحالي: {Environment.CurrentDirectory}");
                sb.AppendLine($"مجلد البرنامج قابل للكتابة: {IsWritable(AppContext.BaseDirectory)}");
                AppendDatabaseInfo(sb);
                sb.AppendLine();
                sb.AppendLine("---------- تفاصيل الخطأ ----------");
                AppendException(sb, ex, 0);
                sb.AppendLine();
                sb.AppendLine("---------- التشخيص المقترح ----------");
                sb.AppendLine(Diagnose(ex));
                sb.AppendLine();

                var file = Path.Combine(LogDirectory, $"error_{DateTime.Now:yyyy-MM-dd_HH-mm-ss-fff}.txt");
                lock (_lock)
                {
                    Directory.CreateDirectory(LogDirectory);
                    File.WriteAllText(file, sb.ToString(), Encoding.UTF8);
                    // سجل تراكمي أيضاً
                    File.AppendAllText(Path.Combine(LogDirectory, "errors_all.log"), sb.ToString(), Encoding.UTF8);
                }
                return file;
            }
            catch
            {
                return null;
            }
        }

        private static void AppendDatabaseInfo(StringBuilder sb)
        {
            try
            {
                var mdf = Path.Combine(AppContext.BaseDirectory, "dent_db.mdf");
                var ldf = Path.Combine(AppContext.BaseDirectory, "dent_db_log.ldf");
                sb.AppendLine($"ملف القاعدة: {mdf} | موجود: {File.Exists(mdf)}" +
                              (File.Exists(mdf) ? $" | للقراءة فقط: {new FileInfo(mdf).IsReadOnly}" : ""));
                sb.AppendLine($"ملف السجل: {ldf} | موجود: {File.Exists(ldf)}" +
                              (File.Exists(ldf) ? $" | للقراءة فقط: {new FileInfo(ldf).IsReadOnly}" : ""));
                sb.AppendLine($"appsettings.json موجود: {File.Exists(Path.Combine(AppContext.BaseDirectory, "appsettings.json"))}");
                sb.AppendLine($"LocalDB مثبت: {IsLocalDbInstalled()}");
            }
            catch (Exception e)
            {
                sb.AppendLine($"تعذر فحص قاعدة البيانات: {e.Message}");
            }
        }

        private static void AppendException(StringBuilder sb, Exception? ex, int level)
        {
            if (ex == null) { sb.AppendLine("(لا يوجد كائن خطأ)"); return; }
            var indent = new string(' ', level * 2);
            sb.AppendLine($"{indent}[{level}] النوع: {ex.GetType().FullName}");
            sb.AppendLine($"{indent}الرسالة: {ex.Message}");
            if (ex is Microsoft.Data.SqlClient.SqlException sqlEx)
                sb.AppendLine($"{indent}SQL Error Number: {sqlEx.Number}");
            sb.AppendLine($"{indent}Stack Trace:");
            sb.AppendLine(ex.StackTrace);

            if (ex is AggregateException agg)
            {
                foreach (var inner in agg.InnerExceptions)
                    AppendException(sb, inner, level + 1);
            }
            else if (ex.InnerException != null)
            {
                sb.AppendLine($"{indent}--- الخطأ الداخلي ---");
                AppendException(sb, ex.InnerException, level + 1);
            }
        }

        /// <summary>
        /// تشخيص مبسط لأشهر أسباب الأعطال على أجهزة العملاء
        /// </summary>
        private static string Diagnose(Exception? ex)
        {
            var all = new StringBuilder();
            for (var e = ex; e != null; e = e.InnerException) all.AppendLine(e.Message);
            var text = all.ToString();

            if (!IsLocalDbInstalled() || text.Contains("LocalDB", StringComparison.OrdinalIgnoreCase)
                || text.Contains("error: 50", StringComparison.OrdinalIgnoreCase)
                || text.Contains("error: 52", StringComparison.OrdinalIgnoreCase))
                return "يبدو أن SQL Server Express LocalDB غير مثبت أو لا يعمل على هذا الجهاز. ثبّت SqlLocalDB.msi (SQL Server Express LocalDB).";

            if (text.Contains("read-only", StringComparison.OrdinalIgnoreCase)
                || text.Contains("Access is denied", StringComparison.OrdinalIgnoreCase)
                || text.Contains("denied", StringComparison.OrdinalIgnoreCase)
                || !IsWritable(AppContext.BaseDirectory))
                return "لا توجد صلاحية كتابة على ملف قاعدة البيانات أو مجلد البرنامج (غالباً لأنه مثبت داخل Program Files). " +
                       "ثبّت البرنامج في مجلد آخر مثل C:\\MyClinic أو امنح المستخدم صلاحية الكتابة على المجلد، وتأكد أن ملفات .mdf/.ldf ليست للقراءة فقط.";

            if (text.Contains("Cannot attach", StringComparison.OrdinalIgnoreCase)
                || text.Contains("already exists", StringComparison.OrdinalIgnoreCase)
                || text.Contains("Unable to open the physical file", StringComparison.OrdinalIgnoreCase))
                return "تعذر ربط ملف قاعدة البيانات. قد يكون مفتوحاً من برنامج آخر أو مسجلاً مسبقاً بمسار مختلف في LocalDB.";

            if (text.Contains("Invalid column name", StringComparison.OrdinalIgnoreCase)
                || text.Contains("Invalid object name", StringComparison.OrdinalIgnoreCase))
                return "بنية قاعدة البيانات على هذا الجهاز لا تطابق نسخة البرنامج (عمود أو جدول ناقص). انسخ ملف dent_db.mdf الصحيح.";

            if (text.Contains("Incorrect syntax near '$'", StringComparison.OrdinalIgnoreCase)
                || text.Contains("OPENJSON", StringComparison.OrdinalIgnoreCase))
                return "استعلام يستخدم OPENJSON على قاعدة بيانات بمستوى توافق قديم (أقل من 130). " +
                       "تأكد من إعداد UseCompatibilityLevel(120) في App.xaml.cs.";

            if (text.Contains("appsettings.json", StringComparison.OrdinalIgnoreCase))
                return "ملف appsettings.json غير موجود في مجلد البرنامج.";

            return "لا يوجد تشخيص تلقائي - راجع تفاصيل الخطأ أعلاه.";
        }

        private static void ShowError(Exception? ex, string? reportPath, bool fatal)
        {
            try
            {
                var msg = new StringBuilder();
                msg.AppendLine(fatal ? "❌ حدث خطأ قاتل وسيتم إغلاق البرنامج." : "❌ حدث خطأ غير متوقع.");
                msg.AppendLine();
                msg.AppendLine($"الخطأ: {GetInnermost(ex)?.Message}");
                msg.AppendLine();
                msg.AppendLine(Diagnose(ex));
                msg.AppendLine();
                msg.AppendLine(reportPath != null
                    ? $"تم حفظ تقرير مفصل في:\n{reportPath}\n\nأرسل هذا الملف للدعم الفني."
                    : "تعذر حفظ ملف التقرير.");
                if (reportPath != null) msg.AppendLine("\nهل تريد فتح مجلد التقارير؟");

                void show()
                {
                    var r = MessageBox.Show(msg.ToString(), "تقرير خطأ",
                        reportPath != null ? MessageBoxButton.YesNo : MessageBoxButton.OK,
                        MessageBoxImage.Error, MessageBoxResult.No, MessageBoxOptions.RtlReading);
                    if (r == MessageBoxResult.Yes && reportPath != null)
                        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{reportPath}\"") { UseShellExecute = true });
                }

                var dispatcher = Application.Current?.Dispatcher;
                if (dispatcher != null && !dispatcher.CheckAccess() && !fatal)
                    dispatcher.Invoke(show);
                else
                    show();
            }
            catch
            {
                // لا شيء - لا نريد خطأ داخل معالج الأخطاء
            }
        }

        private static Exception? GetInnermost(Exception? ex)
        {
            while (ex?.InnerException != null) ex = ex.InnerException;
            return ex;
        }

        private static bool IsLocalDbInstalled()
        {
            try
            {
                using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(
                    @"SOFTWARE\Microsoft\Microsoft SQL Server Local DB\Installed Versions");
                return key != null && key.GetSubKeyNames().Length > 0;
            }
            catch
            {
                return false;
            }
        }

        private static bool IsWritable(string dir)
        {
            try
            {
                var test = Path.Combine(dir, $".write_test_{Guid.NewGuid():N}");
                File.WriteAllText(test, "");
                File.Delete(test);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static string ResolveLogDirectory()
        {
            try
            {
                var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                if (!string.IsNullOrEmpty(docs))
                    return Path.Combine(docs, "Clinic Logs");
            }
            catch { }
            return Path.Combine(Path.GetTempPath(), "Clinic Logs");
        }
    }
}
