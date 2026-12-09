using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using My_clinic.Models;

namespace My_clinic.Helpers
{
    public static class DatabaseHelper
    {
        /// <summary>
        /// فحص إمكانية الاتصال بقاعدة البيانات
        /// </summary>
        public static async Task<bool> TestConnectionAsync(string connectionString)
        {
            try
            {
                using var connection = new SqlConnection(connectionString);
                await connection.OpenAsync();
                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// الحصول على حجم قاعدة البيانات
        /// </summary>
        public static async Task<long> GetDatabaseSizeAsync(ClinicContext context)
        {
            try
            {
                var dbPath = GetDatabasePath(context.Database.GetConnectionString());
                if (File.Exists(dbPath))
                {
                    var fileInfo = new FileInfo(dbPath);
                    return fileInfo.Length;
                }
                return 0;
            }
            catch
            {
                return 0;
            }
        }

        /// <summary>
        /// الحصول على عدد السجلات في الجداول الرئيسية
        /// </summary>
        public static async Task<DatabaseStats> GetDatabaseStatsAsync(ClinicContext context)
        {
            try
            {
                var stats = new DatabaseStats
                {
                    PatientsCount = await context.Infos.CountAsync(),
                    TreatmentsCount = await context.Treatments.CountAsync(),
                    CurrentTreatmentsCount = await context.CurrentTreats.CountAsync(),
                    UsersCount = await context.Users.CountAsync(),
                    DatabaseSize = await GetDatabaseSizeAsync(context)
                };
                return stats;
            }
            catch (Exception ex)
            {
                throw new Exception($"فشل في الحصول على إحصائيات قاعدة البيانات: {ex.Message}");
            }
        }

        /// <summary>
        /// التحقق من صحة ملف النسخة الاحتياطية
        /// </summary>
        public static bool ValidateBackupFile(string filePath)
        {
            try
            {
                if (!File.Exists(filePath))
                    return false;

                var fileInfo = new FileInfo(filePath);

                // التحقق من امتداد الملف
                if (!filePath.EndsWith(".mdf", StringComparison.OrdinalIgnoreCase))
                    return false;

                // التحقق من حجم الملف (يجب أن يكون أكبر من 1 MB)
                if (fileInfo.Length < 1024 * 1024)
                    return false;

                return true;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// إنشاء نسخة احتياطية تلقائية مجدولة مع حل مشكلة الملفات المقفلة
        /// </summary>
        public static async Task<string> CreateScheduledBackupAsync(ClinicContext context, string backupDirectory)
        {
            try
            {
                var timestamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss");
                var backupFileName = $"clinic_auto_backup_{timestamp}.mdf";
                var backupPath = Path.Combine(backupDirectory, backupFileName);

                var connectionString = context.Database.GetConnectionString()!;
                await context.DisposeAsync();

                // نسخة واحدة في كل مرة (المؤقت اليومي والتحديث قد يتزامنان)
                await _backupLock.WaitAsync();
                try
                {
                    await CreateOfflineCopyBackupAsync(connectionString, backupPath);
                }
                finally
                {
                    _backupLock.Release();
                }

                return backupPath;
            }
            catch (Exception ex)
            {
                throw new Exception($"فشل في إنشاء النسخة الاحتياطية التلقائية: {ex.Message}");
            }
        }

        private static readonly System.Threading.SemaphoreSlim _backupLock = new(1, 1);

        /// <summary>
        /// نسخة احتياطية بصيغة ملفات (mdf + _log.ldf) مثل النسخ اليدوية حتى تقبلها نافذة الاستعادة.
        /// SQL Server يقفل ملفات القاعدة ما دامت متصلة، لذلك نجعلها Offline لثوانٍ أثناء النسخ
        /// ثم نعيدها Online دائماً. اسم القاعدة الحقيقي مع AttachDBFilename هو مسار الملف، فنقرؤه من DB_NAME().
        /// </summary>
        private static async Task CreateOfflineCopyBackupAsync(string connectionString, string backupPath)
        {
            string dbName;
            string? dataFile = null, logFile = null;

            using (var con = new SqlConnection(connectionString))
            {
                await con.OpenAsync();
                using (var cmd = new SqlCommand("SELECT DB_NAME()", con))
                    dbName = (string)(await cmd.ExecuteScalarAsync())!;
                using (var cmd = new SqlCommand("SELECT type, physical_name FROM sys.database_files", con))
                using (var r = await cmd.ExecuteReaderAsync())
                {
                    while (await r.ReadAsync())
                    {
                        if (r.GetByte(0) == 0 && dataFile == null) dataFile = r.GetString(1);
                        else if (r.GetByte(0) == 1 && logFile == null) logFile = r.GetString(1);
                    }
                }
            }

            dataFile ??= GetDatabasePath(connectionString);

            // إغلاق الاتصالات المحفوظة في المجمّع، فهي التي تبقي الملف مقفلاً
            SqlConnection.ClearAllPools();

            var masterBuilder = new SqlConnectionStringBuilder(connectionString) { InitialCatalog = "master", Pooling = false };
            masterBuilder.Remove("AttachDbFilename");
            string quoted = "[" + dbName.Replace("]", "]]") + "]";

            using var master = new SqlConnection(masterBuilder.ConnectionString);
            await master.OpenAsync();

            // ننتظر حتى 10 ثوانٍ لانتهاء أي عملية جارية قبل إغلاقها
            using (var cmd = new SqlCommand($"ALTER DATABASE {quoted} SET OFFLINE WITH ROLLBACK AFTER 10 SECONDS", master) { CommandTimeout = 120 })
                await cmd.ExecuteNonQueryAsync();

            try
            {
                await CopyFileWithRetryAsync(dataFile, backupPath);
                if (!string.IsNullOrEmpty(logFile) && File.Exists(logFile))
                    await CopyFileWithRetryAsync(logFile, backupPath.Replace(".mdf", "_log.ldf"));
            }
            catch
            {
                try { if (File.Exists(backupPath)) File.Delete(backupPath); } catch { }
                throw;
            }
            finally
            {
                using var online = new SqlCommand($"ALTER DATABASE {quoted} SET ONLINE", master) { CommandTimeout = 120 };
                await online.ExecuteNonQueryAsync();
            }
        }

        /// <summary>
        /// نسخ ملف مع إعادة المحاولة في حالة فشل النسخ
        /// </summary>
        private static async Task CopyFileWithRetryAsync(string sourcePath, string destinationPath, int maxRetries = 5)
        {
            if (!File.Exists(sourcePath))
                throw new FileNotFoundException("ملف قاعدة البيانات غير موجود", sourcePath);

            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    // FileShare.ReadWrite: الملف قد يكون مفتوحاً من LocalDB
                    await using (var source = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    await using (var destination = new FileStream(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None))
                        await source.CopyToAsync(destination);

                    if (new FileInfo(destinationPath).Length != new FileInfo(sourcePath).Length)
                        throw new IOException("حجم النسخة لا يطابق حجم الملف الأصلي");
                    return;
                }
                catch (IOException) when (attempt < maxRetries)
                {
                    await Task.Delay(1000 * attempt);
                }
                catch (UnauthorizedAccessException) when (attempt < maxRetries)
                {
                    await Task.Delay(1000 * attempt);
                }
                catch
                {
                    // لا نترك نسخة ناقصة تبدو كأنها سليمة
                    try { if (File.Exists(destinationPath)) File.Delete(destinationPath); } catch { }
                    throw;
                }
            }
        }

        /// <summary>
        /// التحقق من أن قاعدة البيانات غير قيد الاستخدام
        /// </summary>
        public static async Task<bool> IsDatabaseInUseAsync(string connectionString)
        {
            try
            {
                var dbPath = GetDatabasePath(connectionString);

                // محاولة فتح الملف للكتابة
                using var fileStream = File.OpenWrite(dbPath);
                return false; // الملف غير قيد الاستخدام
            }
            catch (IOException)
            {
                return true; // الملف قيد الاستخدام
            }
            catch
            {
                return false; // خطأ آخر، نعتبر الملف متاح
            }
        }

        /// <summary>
        /// الحصول على قائمة بالعمليات التي تستخدم ملف قاعدة البيانات
        /// </summary>
        public static async Task<List<string>> GetProcessesUsingDatabaseAsync(string connectionString)
        {
            var processes = new List<string>();

            try
            {
                var dbPath = GetDatabasePath(connectionString);

                // استخدام Handle.exe أو طريقة أخرى للعثور على العمليات
                // هذا مثال مبسط
                await Task.Run(() =>
                {
                    var allProcesses = System.Diagnostics.Process.GetProcesses();
                    foreach (var process in allProcesses)
                    {
                        try
                        {
                            if (process.ProcessName.Contains("sqlservr") ||
                                process.ProcessName.Contains("ssms") ||
                                process.MainWindowTitle.Contains("SQL"))
                            {
                                processes.Add($"{process.ProcessName} (ID: {process.Id})");
                            }
                        }
                        catch
                        {
                            // تجاهل الأخطاء في قراءة معلومات العملية
                        }
                    }
                });
            }
            catch
            {
                // تجاهل الأخطاء
            }

            return processes;
        }

        /// <summary>
        /// إجبار إغلاق جميع اتصالات قاعدة البيانات
        /// </summary>
        public static async Task ForceCloseAllConnectionsAsync(string connectionString)
        {
            try
            {
                var builder = new SqlConnectionStringBuilder(connectionString);
                string databaseName = GetDatabaseNameFromPath(builder);

                var masterConnectionString = new SqlConnectionStringBuilder(connectionString)
                {
                    InitialCatalog = "master",
                    AttachDBFilename = ""
                }.ToString();

                using var connection = new SqlConnection(masterConnectionString);
                await connection.OpenAsync();

                // إغلاق جميع الاتصالات بقوة
                string killConnectionsCommand = $@"
                    ALTER DATABASE [{databaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                    ALTER DATABASE [{databaseName}] SET MULTI_USER;";

                using var command = new SqlCommand(killConnectionsCommand, connection);
                command.CommandTimeout = 60;
                await command.ExecuteNonQueryAsync();
            }
            catch
            {
                // تجاهل الأخطاء
            }
        }

        /// <summary>
        /// حذف النسخ الاحتياطية القديمة
        /// </summary>
        public static async Task CleanOldBackupsAsync(string backupDirectory, int keepDays = 30)
        {
            try
            {
                await Task.Run(() =>
                {
                    var directory = new DirectoryInfo(backupDirectory);
                    if (!directory.Exists) return;

                    var cutoffDate = DateTime.Now.AddDays(-keepDays);
                    var backupFiles = directory.GetFiles("clinic_*_backup_*.mdf");

                    foreach (var file in backupFiles)
                    {
                        if (file.CreationTime < cutoffDate)
                        {
                            try
                            {
                                file.Delete();

                                // حذف ملف Log المقترن إذا كان موجوداً
                                var logFile = new FileInfo(file.FullName.Replace(".mdf", "_log.ldf"));
                                if (logFile.Exists)
                                    logFile.Delete();
                            }
                            catch
                            {
                                // تجاهل الأخطاء في حذف الملفات المفردة
                            }
                        }
                    }
                });
            }
            catch (Exception ex)
            {
                throw new Exception($"فشل في تنظيف النسخ الاحتياطية القديمة: {ex.Message}");
            }
        }

        /// <summary>
        /// الحصول على مسار قاعدة البيانات من connection string
        /// </summary>
        public static string GetDatabasePath(string connectionString)
        {
            try
            {
                var builder = new SqlConnectionStringBuilder(connectionString);
                string attachDbFilename = builder.AttachDBFilename;

                if (attachDbFilename.Contains("|DataDirectory|"))
                {
                    string dataDirectory = AppDomain.CurrentDomain.GetData("DataDirectory") as string
                                         ?? AppDomain.CurrentDomain.BaseDirectory;
                    attachDbFilename = attachDbFilename.Replace("|DataDirectory|", dataDirectory);
                }

                return attachDbFilename;
            }
            catch (Exception ex)
            {
                throw new Exception($"فشل في استخراج مسار قاعدة البيانات: {ex.Message}");
            }
        }

        /// <summary>
        /// الحصول على اسم قاعدة البيانات من المسار
        /// </summary>
        private static string GetDatabaseNameFromPath(SqlConnectionStringBuilder builder)
        {
            if (!string.IsNullOrEmpty(builder.InitialCatalog))
                return builder.InitialCatalog;

            if (!string.IsNullOrEmpty(builder.AttachDBFilename))
            {
                var fileName = Path.GetFileNameWithoutExtension(builder.AttachDBFilename);
                return fileName.Replace("|DataDirectory|", "").Trim('\\', '/');
            }

            return "dent_db"; // اسم افتراضي
        }

        /// <summary>
        /// تنسيق حجم الملف للعرض
        /// </summary>
        public static string FormatFileSize(long bytes)
        {
            string[] sizes = { "B", "KB", "MB", "GB" };
            double len = bytes;
            int order = 0;
            while (len >= 1024 && order < sizes.Length - 1)
            {
                order++;
                len = len / 1024;
            }
            return $"{len:0.##} {sizes[order]}";
        }
    }

    /// <summary>
    /// فئة لحفظ إحصائيات قاعدة البيانات
    /// </summary>
    public class DatabaseStats
    {
        public int PatientsCount { get; set; }
        public int TreatmentsCount { get; set; }
        public int CurrentTreatmentsCount { get; set; }
        public int UsersCount { get; set; }
        public long DatabaseSize { get; set; }

        public string DatabaseSizeFormatted => DatabaseHelper.FormatFileSize(DatabaseSize);
    }
}