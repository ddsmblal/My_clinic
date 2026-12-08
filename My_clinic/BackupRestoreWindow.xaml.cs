using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using My_clinic.Models;
using My_clinic.Helpers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Win32;

namespace My_clinic
{
    public partial class BackupRestoreWindow : Window
    {
        private readonly ClinicContext? _context;
        private readonly string _connectionString = string.Empty;

        public BackupRestoreWindow()
        {
            InitializeComponent();

            try
            {
                _context = App.ServiceProvider?.GetRequiredService<ClinicContext>();
                _connectionString = _context?.Database.GetConnectionString() ?? string.Empty;
            }
            catch (Exception ex)
            {
                UpdateStatus($"خطأ في تهيئة قاعدة البيانات: {ex.Message}", System.Windows.Media.Brushes.Red);
                return;
            }

            // تعيين مسار افتراضي للنسخ الاحتياطية
            string defaultBackupPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Clinic Backups");
            try
            {
                if (!Directory.Exists(defaultBackupPath))
                {
                    Directory.CreateDirectory(defaultBackupPath);
                }
                txtBackupPath.Text = defaultBackupPath;
            }
            catch (Exception ex)
            {
                UpdateStatus($"خطأ في إنشاء مجلد النسخ الاحتياطية: {ex.Message}", System.Windows.Media.Brushes.Red);
            }

            // تحميل معلومات قاعدة البيانات
            _ = LoadDatabaseInfoAsync();
        }

        private async Task LoadDatabaseInfoAsync()
        {
            try
            {
                if (_context == null)
                {
                    UpdateStatus("خطأ: لا يمكن الوصول لقاعدة البيانات", System.Windows.Media.Brushes.Red);
                    return;
                }

                var stats = await DatabaseHelper.GetDatabaseStatsAsync(_context);
                UpdateStatus($"المرضى: {stats.PatientsCount} | العلاجات: {stats.TreatmentsCount} | حجم قاعدة البيانات: {stats.DatabaseSizeFormatted}", System.Windows.Media.Brushes.Blue);
            }
            catch (Exception ex)
            {
                UpdateStatus($"خطأ في تحميل معلومات قاعدة البيانات: {ex.Message}", System.Windows.Media.Brushes.Red);
            }
        }

        // دالة آمنة لتحديث الواجهة
        private void UpdateStatus(string message, System.Windows.Media.Brush color)
        {
            if (txtStatus?.Dispatcher.CheckAccess() == true)
            {
                txtStatus.Text = message;
                txtStatus.Foreground = color;
            }
            else
            {
                txtStatus?.Dispatcher.Invoke(() =>
                {
                    txtStatus.Text = message;
                    txtStatus.Foreground = color;
                });
            }
        }

        // دالة آمنة لإظهار/إخفاء شريط التقدم
        private void UpdateProgress(bool show, string message = "")
        {
            if (progressBar?.Dispatcher.CheckAccess() == true)
            {
                progressBar.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
                progressBar.IsIndeterminate = show;

                if (show && !string.IsNullOrEmpty(message))
                {
                    txtStatus.Text = message;
                    txtStatus.Foreground = System.Windows.Media.Brushes.Blue;
                }
            }
            else
            {
                progressBar?.Dispatcher.Invoke(() =>
                {
                    progressBar.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
                    progressBar.IsIndeterminate = show;

                    if (show && !string.IsNullOrEmpty(message))
                    {
                        txtStatus.Text = message;
                        txtStatus.Foreground = System.Windows.Media.Brushes.Blue;
                    }
                });
            }
        }

        // دالة آمنة لتعطيل/تفعيل الأزرار
        private void UpdateButtonState(bool enabled)
        {
            if (btnCreateBackup?.Dispatcher.CheckAccess() == true)
            {
                btnCreateBackup.IsEnabled = enabled;
                btnForceClose.IsEnabled = enabled;
                btnExternalBackup.IsEnabled = enabled;
                btnRestoreDatabase.IsEnabled = enabled;
                btnImportLegacy.IsEnabled = enabled;
            }
            else
            {
                btnCreateBackup?.Dispatcher.Invoke(() =>
                {
                    btnCreateBackup.IsEnabled = enabled;
                    btnForceClose.IsEnabled = enabled;
                    btnExternalBackup.IsEnabled = enabled;
                    btnRestoreDatabase.IsEnabled = enabled;
                    btnImportLegacy.IsEnabled = enabled;
                });
            }
        }

        private void BtnBrowseBackup_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var folderDialog = new OpenFolderDialog
                {
                    Title = Localization.Loc.T("اختر مجلد حفظ النسخة الاحتياطية"),
                    InitialDirectory = txtBackupPath.Text
                };

                if (folderDialog.ShowDialog() == true)
                {
                    txtBackupPath.Text = folderDialog.FolderName;
                }
            }
            catch (Exception ex)
            {
                // استخدام input dialog بديل في حالة فشل folder dialog
                var result = Microsoft.VisualBasic.Interaction.InputBox(
                    "أدخل مسار مجلد النسخ الاحتياطية:",
                    "اختيار المجلد",
                    txtBackupPath.Text);

                if (!string.IsNullOrEmpty(result))
                {
                    txtBackupPath.Text = result;
                }
            }
        }

        private void BtnBrowseRestore_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var openFileDialog = new OpenFileDialog
                {
                    Title = Localization.Loc.T("اختر ملف النسخة الاحتياطية"),
                    Filter = Localization.Loc.T("ملفات قاعدة البيانات (*.mdf)|*.mdf|جميع الملفات (*.*)|*.*"),
                    InitialDirectory = txtBackupPath.Text
                };

                if (openFileDialog.ShowDialog() == true)
                {
                    txtRestorePath.Text = openFileDialog.FileName;
                }
            }
            catch (Exception ex)
            {
                UpdateStatus($"خطأ في اختيار الملف: {ex.Message}", System.Windows.Media.Brushes.Red);
            }
        }

        private async void BtnPreviewBackup_Click(object sender, RoutedEventArgs e)
        {
            string restoreFilePath = txtRestorePath.Text;

            if (string.IsNullOrWhiteSpace(restoreFilePath))
            {
                MessageBox.Show("يرجى اختيار ملف النسخة الاحتياطية أولاً", "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (!File.Exists(restoreFilePath))
            {
                MessageBox.Show("ملف النسخة الاحتياطية غير موجود", "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            try
            {
                UpdateProgress(true, "جاري فحص الملف...");

                var fileInfo = new FileInfo(restoreFilePath);
                var fileName = Path.GetFileName(restoreFilePath);

                bool isValid = await ValidateBackupFileAsync(restoreFilePath);

                string logFile = restoreFilePath.Replace(".mdf", "_log.ldf");
                bool hasLogFile = File.Exists(logFile);
                long logFileSize = hasLogFile ? new FileInfo(logFile).Length : 0;

                string backupDate = "غير محدد";
                try
                {
                    var nameWithoutExt = Path.GetFileNameWithoutExtension(fileName);
                    var parts = nameWithoutExt.Split('_');
                    if (parts.Length >= 3)
                    {
                        var datePart = parts[parts.Length - 2];
                        var timePart = parts[parts.Length - 1];
                        if (DateTime.TryParseExact($"{datePart}_{timePart}", "yyyy-MM-dd_HH-mm-ss", null, System.Globalization.DateTimeStyles.None, out DateTime backupDateTime))
                        {
                            backupDate = backupDateTime.ToString("yyyy/MM/dd - HH:mm:ss");
                        }
                    }
                }
                catch { }

                var message = "📋 معلومات النسخة الاحتياطية\n";
                message += "═══════════════════════════════\n\n";
                message += $"📁 اسم الملف: {fileName}\n";
                message += $"📅 تاريخ النسخة: {backupDate}\n";
                message += $"📊 حجم الملف: {DatabaseHelper.FormatFileSize(fileInfo.Length)}\n";
                message += $"⏰ تاريخ إنشاء الملف: {fileInfo.CreationTime:yyyy/MM/dd - HH:mm:ss}\n";
                message += $"🔄 آخر تعديل: {fileInfo.LastWriteTime:yyyy/MM/dd - HH:mm:ss}\n";
                message += $"✅ صحة الملف: {(isValid ? "سليم ✓" : "تالف ✗")}\n";
                message += $"📝 ملف Log: {(hasLogFile ? $"موجود ({DatabaseHelper.FormatFileSize(logFileSize)})" : "غير موجود")}\n\n";

                if (isValid)
                {
                    message += "🟢 هذا الملف صالح للاستعادة\n";
                    message += "يمكنك المتابعة بأمان لاستعادة قاعدة البيانات.";
                }
                else
                {
                    message += "🔴 تحذير: هذا الملف قد يكون تالف!\n";
                    message += "قد تفشل عملية الاستعادة أو تؤدي إلى فقدان البيانات.\n";
                    message += "تأكد من سلامة الملف قبل المتابعة.";
                }

                MessageBox.Show(message, "معاينة النسخة الاحتياطية", MessageBoxButton.OK,
                    isValid ? MessageBoxImage.Information : MessageBoxImage.Warning);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في قراءة معلومات الملف:\n{ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                UpdateProgress(false);
            }
        }

        private async void BtnCreateBackup_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(txtBackupPath.Text))
            {
                MessageBox.Show("يرجى اختيار مجلد للنسخة الاحتياطية", "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (string.IsNullOrWhiteSpace(txtBackupFileName.Text))
            {
                MessageBox.Show("يرجى إدخال اسم للنسخة الاحتياطية", "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (string.IsNullOrEmpty(_connectionString))
            {
                MessageBox.Show("خطأ في الاتصال بقاعدة البيانات", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            UpdateButtonState(false);

            try
            {
                await CreateBackupSimpleAsync();
            }
            catch (Exception ex)
            {
                UpdateStatus($"خطأ: {ex.Message}", System.Windows.Media.Brushes.Red);
                MessageBox.Show($"حدث خطأ أثناء إنشاء النسخة الاحتياطية:\n{ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                UpdateButtonState(true);
                UpdateProgress(false);
            }
        }

        private async Task CreateBackupSimpleAsync()
        {
            UpdateProgress(true, "جاري إنشاء النسخة الاحتياطية...");

            // احفظ القيم من الواجهة قبل تشغيل المهام المنفصلة
            string backupPath = txtBackupPath.Text;
            string backupFileName = txtBackupFileName.Text;

            // إنشاء اسم الملف
            string timestamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss");
            string fullBackupFileName = $"{backupFileName}_{timestamp}.mdf";
            string fullBackupPath = Path.Combine(backupPath, fullBackupFileName);

            // إنشاء المجلد إذا لم يكن موجود
            if (!Directory.Exists(backupPath))
            {
                Directory.CreateDirectory(backupPath);
            }

            // إغلاق الاتصالات
            try
            {
                UpdateProgress(true, "إغلاق اتصالات قاعدة البيانات...");
                if (_context != null)
                {
                    await _context.Database.CloseConnectionAsync();
                    await _context.DisposeAsync();
                }
            }
            catch { }

            // تنظيف الذاكرة
            UpdateProgress(true, "تنظيف الذاكرة...");
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            await Task.Delay(2000);

            // نسخ الملف
            try
            {
                UpdateProgress(true, "نسخ ملف قاعدة البيانات...");
                var currentDbPath = DatabaseHelper.GetDatabasePath(_connectionString);

                await Task.Run(() => File.Copy(currentDbPath, fullBackupPath, true));

                // نسخ ملف Log إذا كان موجود
                string logPath = currentDbPath.Replace(".mdf", "_log.ldf");
                if (File.Exists(logPath))
                {
                    string backupLogPath = fullBackupPath.Replace(".mdf", "_log.ldf");
                    await Task.Run(() => File.Copy(logPath, backupLogPath, true));
                }

                var backupFileInfo = new FileInfo(fullBackupPath);
                string backupSize = DatabaseHelper.FormatFileSize(backupFileInfo.Length);

                UpdateStatus($"تم إنشاء النسخة الاحتياطية بنجاح ({backupSize})", System.Windows.Media.Brushes.Green);

                // استخدام Dispatcher للوصول الآمن للواجهة
                await Dispatcher.InvokeAsync(() =>
                {
                    MessageBox.Show($"تم إنشاء النسخة الاحتياطية بنجاح!\nالمسار: {fullBackupPath}\nالحجم: {backupSize}",
                                   "نجح", MessageBoxButton.OK, MessageBoxImage.Information);
                });
            }
            catch (Exception ex)
            {
                throw new Exception($"فشل في نسخ قاعدة البيانات: {ex.Message}");
            }
        }

        private async Task<bool> ValidateBackupFileAsync(string filePath)
        {
            try
            {
                return await Task.Run(() => DatabaseHelper.ValidateBackupFile(filePath));
            }
            catch
            {
                return false;
            }
        }

        private async void BtnForceClose_Click(object sender, RoutedEventArgs e)
        {
            var result = MessageBox.Show(
                "سيتم إغلاق جميع اتصالات قاعدة البيانات بقوة.\nهل تريد المتابعة؟",
                "تحذير",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);

            if (result != MessageBoxResult.Yes)
                return;

            UpdateButtonState(false);

            try
            {
                UpdateProgress(true, "إغلاق الاتصالات بقوة...");

                // إغلاق Entity Framework
                try
                {
                    if (_context != null)
                    {
                        await _context.Database.CloseConnectionAsync();
                        await _context.DisposeAsync();
                    }
                }
                catch { }

                // تنظيف قوي للذاكرة
                for (int i = 0; i < 5; i++)
                {
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    await Task.Delay(500);
                }

                // إيقاف وإعادة تشغيل LocalDB
                UpdateProgress(true, "إعادة تشغيل SQL LocalDB...");
                await RestartLocalDBAsync();

                await Task.Delay(3000);

                // محاولة النسخ الاحتياطي
                await CreateBackupSimpleAsync();

                UpdateStatus("تم إنشاء النسخة الاحتياطية بنجاح بعد إغلاق الاتصالات", System.Windows.Media.Brushes.Green);
            }
            catch (Exception ex)
            {
                UpdateStatus($"فشل: {ex.Message}", System.Windows.Media.Brushes.Red);
                MessageBox.Show($"فشل في العملية:\n{ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                UpdateButtonState(true);
                UpdateProgress(false);
            }
        }

        private async Task RestartLocalDBAsync()
        {
            await Task.Run(() =>
            {
                try
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = "sqllocaldb",
                        Arguments = "stop MSSQLLocalDB",
                        WindowStyle = ProcessWindowStyle.Hidden,
                        CreateNoWindow = true
                    })?.WaitForExit(10000);

                    System.Threading.Thread.Sleep(3000);

                    Process.Start(new ProcessStartInfo
                    {
                        FileName = "sqllocaldb",
                        Arguments = "start MSSQLLocalDB",
                        WindowStyle = ProcessWindowStyle.Hidden,
                        CreateNoWindow = true
                    })?.WaitForExit(10000);
                }
                catch { }
            });
        }

        private async void BtnExternalBackup_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var dbPath = DatabaseHelper.GetDatabasePath(_connectionString);
                var backupDir = txtBackupPath.Text;

                if (string.IsNullOrWhiteSpace(backupDir))
                {
                    MessageBox.Show("يرجى اختيار مجلد النسخ الاحتياطية أولاً", "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                var result = MessageBox.Show(
                    "سيتم إنشاء ملف .bat لنسخ قاعدة البيانات من خارج التطبيق.\n" +
                    "يجب عليك إغلاق التطبيق وتشغيل الملف المُنشأ.\n\n" +
                    "هل تريد إنشاء ملف النسخ؟",
                    "نسخ خارجي",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Information);

                if (result != MessageBoxResult.Yes)
                    return;

                await CreateExternalBackupScriptAsync(dbPath, backupDir);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"خطأ في إنشاء النسخ الخارجي: {ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async Task CreateExternalBackupScriptAsync(string dbPath, string backupDir)
        {
            await Task.Run(() =>
            {
                var timestamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss");
                var backupFileName = $"clinic_external_backup_{timestamp}.mdf";
                var backupPath = Path.Combine(backupDir, backupFileName);

                var scriptPath = Path.Combine(backupDir, "backup_database.bat");

                var scriptContent = $@"@echo off
echo ====================================
echo      restrastion
echo ====================================
echo.
echo جاري إيقاف SQL LocalDB...
sqllocaldb stop MSSQLLocalDB
timeout /t 3 /nobreak > nul

echo ...
copy ""{dbPath}"" ""{backupPath}""

if exist ""{dbPath.Replace(".mdf", "_log.ldf")}"" (
    echo cope files Log...
    copy ""{dbPath.Replace(".mdf", "_log.ldf")}"" ""{backupPath.Replace(".mdf", "_log.ldf")}""
)

echo re start SQL LocalDB...
sqllocaldb start MSSQLLocalDB

echo.
if exist ""{backupPath}"" (
    echo ✓ sucseed!
    echo path: {backupPath}
) else (
    echo ✗ filed
)

echo.
echo اضغط أي مفتاح للإغلاق...
pause > nul
";

                File.WriteAllText(scriptPath, scriptContent, Encoding.UTF8);

                Dispatcher.Invoke(() =>
                {
                    var result = MessageBox.Show(
                        $"تم إنشاء ملف النسخ الاحتياطي:\n{scriptPath}\n\n" +
                        "هل تريد إغلاق التطبيق وتشغيل ملف النسخ؟",
                        "تم إنشاء ملف النسخ",
                        MessageBoxButton.YesNo,
                        MessageBoxImage.Question);

                    if (result == MessageBoxResult.Yes)
                    {
                        Process.Start(new ProcessStartInfo
                        {
                            FileName = scriptPath,
                            UseShellExecute = true,
                            WorkingDirectory = backupDir
                        });

                        Application.Current.Shutdown();
                    }
                    else
                    {
                        Process.Start(new ProcessStartInfo
                        {
                            FileName = "explorer.exe",
                            Arguments = $"/select,\"{scriptPath}\"",
                            UseShellExecute = true
                        });
                    }
                });
            });
        }
        // أضف هذه الدالة في ملف BackupRestoreWindow.xaml.cs

        private async void BtnForceRestore_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(txtRestorePath.Text))
            {
                MessageBox.Show("يرجى اختيار ملف النسخة الاحتياطية", "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (!File.Exists(txtRestorePath.Text))
            {
                MessageBox.Show("ملف النسخة الاحتياطية غير موجود", "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (chkConfirmRestore.IsChecked != true)
            {
                MessageBox.Show("يرجى تأكيد عملية الاستعادة", "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var result = MessageBox.Show(
                "هل أنت متأكد من الاستعادة القسرية؟\n" +
                "سيتم إغلاق جميع الاتصالات بقوة ثم استعادة قاعدة البيانات!\n" +
                "سيتم حذف جميع البيانات الحالية!",
                "تأكيد الاستعادة القسرية",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);

            if (result != MessageBoxResult.Yes)
                return;

            UpdateButtonState(false);

            try
            {
                await ForceRestoreDatabaseAsync();
            }
            catch (Exception ex)
            {
                UpdateStatus($"فشل في الاستعادة القسرية: {ex.Message}", System.Windows.Media.Brushes.Red);
                MessageBox.Show($"حدث خطأ أثناء الاستعادة القسرية:\n{ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                UpdateButtonState(true);
                UpdateProgress(false);
            }
        }

        
        private async void BtnRestoreDatabase_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(txtRestorePath.Text))
            {
                MessageBox.Show("يرجى اختيار ملف النسخة الاحتياطية", "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (!File.Exists(txtRestorePath.Text))
            {
                MessageBox.Show("ملف النسخة الاحتياطية غير موجود", "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (chkConfirmRestore.IsChecked != true)
            {
                MessageBox.Show("يرجى تأكيد عملية الاستعادة", "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            var result = MessageBox.Show(
                "هل أنت متأكد من استعادة قاعدة البيانات؟\nسيتم حذف جميع البيانات الحالية!",
                "تأكيد الاستعادة",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (result != MessageBoxResult.Yes)
                return;

            UpdateButtonState(false);

            try
            {
                await RestoreDatabaseSimpleAsync();
            }
            catch (Exception ex)
            {
                UpdateStatus($"فشل في الاستعادة: {ex.Message}", System.Windows.Media.Brushes.Red);
                MessageBox.Show($"حدث خطأ أثناء استعادة قاعدة البيانات:\n{ex.Message}", "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                UpdateButtonState(true);
                UpdateProgress(false);
            }
        }

        private async Task RestoreDatabaseSimpleAsync()
        {
            UpdateProgress(true, "جاري استعادة قاعدة البيانات...");

            // احفظ القيم من الواجهة قبل تشغيل المهام المنفصلة
            string restoreFilePath = txtRestorePath.Text;
            var currentDbPath = DatabaseHelper.GetDatabasePath(_connectionString);

            // إغلاق الاتصالات
            try
            {
                if (_context != null)
                {
                    await _context.Database.CloseConnectionAsync();
                    await _context.DisposeAsync();
                }
            }
            catch { }

            // تنظيف الذاكرة
            GC.Collect();
            GC.WaitForPendingFinalizers();
            await Task.Delay(2000);

            // نسخ ملف الاستعادة
            try
            {
                await Task.Run(() => File.Copy(restoreFilePath, currentDbPath, true));

                // نسخ ملف Log إذا كان موجود
                string restoreLogPath = restoreFilePath.Replace(".mdf", "_log.ldf");
                if (File.Exists(restoreLogPath))
                {
                    string currentLogPath = currentDbPath.Replace(".mdf", "_log.ldf");
                    await Task.Run(() => File.Copy(restoreLogPath, currentLogPath, true));
                }

                // النسخة المستعادة قد تكون أقدم من عمود السن في PatientFiles: نعيد فحصه
                My_clinic.Utils.PatientFilesManager.ResetSchemaCheck();
                UpdateStatus("تم استعادة قاعدة البيانات بنجاح!", System.Windows.Media.Brushes.Green);

                // استخدام Dispatcher للوصول الآمن للواجهة
                await Dispatcher.InvokeAsync(() =>
                {
                    var restartResult = MessageBox.Show(
                        "تم استعادة قاعدة البيانات بنجاح!\n\nهل تريد إعادة تشغيل التطبيق الآن؟",
                        "نجحت الاستعادة",
                        MessageBoxButton.YesNo,
                        MessageBoxImage.Information);

                    if (restartResult == MessageBoxResult.Yes)
                    {
                        // إعادة تشغيل التطبيق
                        Process.Start(Process.GetCurrentProcess().MainModule?.FileName ?? "");
                        Application.Current.Shutdown();
                    }
                });
            }
            catch (Exception ex)
            {
                throw new Exception($"فشل في استعادة قاعدة البيانات: {ex.Message}");
            }
        }

        private async Task ForceRestoreDatabaseAsync()
        {
            UpdateProgress(true, "جاري الاستعادة القسرية...");

            // احفظ القيم من الواجهة قبل تشغيل المهام المنفصلة
            string restoreFilePath = txtRestorePath.Text;
            var currentDbPath = DatabaseHelper.GetDatabasePath(_connectionString);

            // إغلاق جميع الاتصالات بقوة
            try
            {
                UpdateProgress(true, "إغلاق جميع اتصالات قاعدة البيانات...");
                if (_context != null)
                {
                    await _context.Database.CloseConnectionAsync();
                    await _context.DisposeAsync();
                }
            }
            catch { }

            // تنظيف قوي للذاكرة
            UpdateProgress(true, "تنظيف الذاكرة...");
            for (int i = 0; i < 5; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                await Task.Delay(500);
            }

            // إيقاف وإعادة تشغيل LocalDB
            UpdateProgress(true, "إعادة تشغيل SQL LocalDB...");
            await RestartLocalDBAsync();
            await Task.Delay(3000);

            // محاولة نسخ الملف بقوة
            try
            {
                UpdateProgress(true, "نسخ ملف قاعدة البيانات...");

                // محاولة حذف الملف الحالي إذا كان موجود
                if (File.Exists(currentDbPath))
                {
                    try
                    {
                        await Task.Run(() => File.Delete(currentDbPath));
                    }
                    catch
                    {
                        // إذا فشل الحذف، جرب نسخ الملف مع الكتابة الفوقية
                    }
                }

                // نسخ ملف قاعدة البيانات
                await Task.Run(() => File.Copy(restoreFilePath, currentDbPath, true));

                // نسخ ملف Log إذا كان موجود
                string restoreLogPath = restoreFilePath.Replace(".mdf", "_log.ldf");
                if (File.Exists(restoreLogPath))
                {
                    string currentLogPath = currentDbPath.Replace(".mdf", "_log.ldf");

                    // حذف ملف Log الحالي إذا كان موجود
                    if (File.Exists(currentLogPath))
                    {
                        try
                        {
                            await Task.Run(() => File.Delete(currentLogPath));
                        }
                        catch { }
                    }

                    await Task.Run(() => File.Copy(restoreLogPath, currentLogPath, true));
                }

                // النسخة المستعادة قد تكون أقدم من عمود السن في PatientFiles: نعيد فحصه
                My_clinic.Utils.PatientFilesManager.ResetSchemaCheck();
                UpdateStatus("تم الاستعادة القسرية بنجاح!", System.Windows.Media.Brushes.Green);

                // استخدام Dispatcher للوصول الآمن للواجهة
                await Dispatcher.InvokeAsync(() =>
                {
                    var restartResult = MessageBox.Show(
                        "تم استعادة قاعدة البيانات بنجاح!\n\nهل تريد إعادة تشغيل التطبيق الآن؟",
                        "نجحت الاستعادة",
                        MessageBoxButton.YesNo,
                        MessageBoxImage.Information);

                    if (restartResult == MessageBoxResult.Yes)
                    {
                        // إعادة تشغيل التطبيق
                        Process.Start(Process.GetCurrentProcess().MainModule?.FileName ?? "");
                        Application.Current.Shutdown();
                    }
                });
            }
            catch (Exception ex)
            {
                throw new Exception($"فشل في الاستعادة القسرية: {ex.Message}");
            }
        }



        private async void BtnTroubleshoot_Click(object sender, RoutedEventArgs e)
        {
            var result = MessageBox.Show(
                "هل تريد إعادة تشغيل SQL LocalDB لحل المشاكل؟",
                "استكشاف الأخطاء",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);

            if (result == MessageBoxResult.Yes)
            {
                UpdateProgress(true, "إعادة تشغيل SQL LocalDB...");

                try
                {
                    await RestartLocalDBAsync();
                    UpdateStatus("تم إعادة تشغيل SQL LocalDB بنجاح", System.Windows.Media.Brushes.Green);
                }
                catch (Exception ex)
                {
                    UpdateStatus($"فشل في إعادة التشغيل: {ex.Message}", System.Windows.Media.Brushes.Red);
                }
                finally
                {
                    UpdateProgress(false);
                }
            }
        }

        // ===== استيراد من البرنامج القديم =====

        private void BtnBrowseLegacy_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Title = Localization.Loc.T("اختر نسخة البرنامج القديم"),
                Filter = Localization.Loc.T("نسخ البرنامج القديم (*.bak;*.mdf)|*.bak;*.mdf|جميع الملفات (*.*)|*.*")
            };
            if (dialog.ShowDialog() == true)
                txtLegacyPath.Text = dialog.FileName;
        }

        private async void BtnImportLegacy_Click(object sender, RoutedEventArgs e)
        {
            string path = txtLegacyPath.Text;
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                MessageBox.Show("يرجى اختيار ملف نسخة البرنامج القديم أولاً", "خطأ", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (MessageBox.Show(
                    "سيتم استيراد المرضى والمعالجات والجلسات والصور من الملف المختار وإضافتها إلى البيانات الحالية.\n" +
                    "لن يُحذف شيء من البيانات الحالية، وستُؤخذ نسخة احتياطية قبل البدء.\n\nهل تريد المتابعة؟",
                    "استيراد من البرنامج القديم", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
                return;

            UpdateButtonState(false);
            try
            {
                var progress = new Progress<string>(msg => UpdateProgress(true, msg));
                var r = await LegacyImportHelper.ImportAsync(path, chkLegacyPrices.IsChecked == true, progress);

                var sb = new StringBuilder();
                sb.AppendLine("✅ تم الاستيراد بنجاح");
                sb.AppendLine();
                sb.AppendLine($"المرضى المستوردون: {r.PatientsImported}");
                if (r.PatientsSkipped > 0)
                    sb.AppendLine($"مرضى موجودون مسبقاً (لم يتكرروا): {r.PatientsSkipped}");
                sb.AppendLine($"المعالجات: {r.Treatments}");
                sb.AppendLine($"الجلسات: {r.Sessions}");
                if (r.ExpensesImported > 0 || r.ExpensesSkipped > 0)
                    sb.AppendLine($"المصروفات (مواد ومخبر): {r.ExpensesImported}");
                if (r.ExpensesSkipped > 0)
                    sb.AppendLine($"مصروفات موجودة مسبقاً (لم تتكرر): {r.ExpensesSkipped}");
                sb.AppendLine($"الصور: {r.Images}");
                if (r.ImageFailures > 0)
                    sb.AppendLine($"صور تعذر استيرادها: {r.ImageFailures}");
                if (chkLegacyPrices.IsChecked == true)
                {
                    sb.AppendLine($"الأسعار المحدّثة: {r.PricesUpdated}");
                    if (r.UnmatchedPrices.Count > 0)
                        sb.AppendLine($"معالجات قديمة بلا اسم مطابق (لم تُضف): {string.Join("، ", r.UnmatchedPrices)}");
                }
                sb.AppendLine();
                sb.AppendLine($"النسخة الاحتياطية قبل الاستيراد: {r.BackupPath}");
                sb.AppendLine();
                sb.Append("هل تريد إعادة تشغيل البرنامج الآن لعرض البيانات المستوردة؟");

                UpdateStatus("تم الاستيراد بنجاح", System.Windows.Media.Brushes.Green);
                if (MessageBox.Show(sb.ToString(), "نجح الاستيراد", MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes)
                {
                    Process.Start(Process.GetCurrentProcess().MainModule?.FileName ?? "");
                    Application.Current.Shutdown();
                }
            }
            catch (Exception ex)
            {
                CrashLogger.WriteReport(ex, "LegacyImport");
                UpdateStatus($"فشل الاستيراد: {ex.Message}", System.Windows.Media.Brushes.Red);
                MessageBox.Show($"فشل الاستيراد:\n{ex.Message}\n\nالنسخة الاحتياطية المأخوذة قبل الاستيراد (إن وُجدت) في مجلد:\nDocuments\\Clinic Backups\\Before Import",
                    "خطأ", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                UpdateButtonState(true);
                UpdateProgress(false);
            }
        }

        private void BtnClose_Click(object sender, RoutedEventArgs e)
        {
            this.Close();
        }

        protected override void OnClosed(EventArgs e)
        {
            try
            {
                _context?.Dispose();
            }
            catch { }
            base.OnClosed(e);
        }
    }
}