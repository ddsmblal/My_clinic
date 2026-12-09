using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Timers;
using Microsoft.Extensions.DependencyInjection;
using My_clinic.Models;
using My_clinic.Helpers;

namespace My_clinic.Services
{
    /// <summary>
    /// النسخ الاحتياطي التلقائي حسب المدى الذي يختاره المستخدم (ملف ← ⏱ النسخ الاحتياطي التلقائي).
    /// لا يعتمد على بقاء البرنامج مفتوحاً: يُقارن تاريخ آخر نسخة في المجلد بالمدى عند التشغيل ثم كل ساعة.
    /// المدى بالأيام (0 = متوقف) محفوظ في C:\ProgramData\MyClinic\backup_interval.txt
    /// </summary>
    public class AutoBackupService : IDisposable
    {
        private readonly System.Timers.Timer _timer;
        private readonly IServiceProvider _serviceProvider;
        private readonly string _backupDirectory;
        private bool _disposed = false;
        private int _running = 0;

        public const int DefaultIntervalDays = 1;

        public static string BackupDirectory => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Clinic Backups", "Auto");

        private static string SettingsFile => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "MyClinic", "backup_interval.txt");

        /// <summary>كل كم يوماً تؤخذ نسخة تلقائية (0 = متوقف)</summary>
        public static int IntervalDays
        {
            get
            {
                try
                {
                    if (File.Exists(SettingsFile) && int.TryParse(File.ReadAllText(SettingsFile).Trim(), out int d) && d >= 0)
                        return d;
                }
                catch { }
                return DefaultIntervalDays;
            }
            set
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(SettingsFile)!);
                    File.WriteAllText(SettingsFile, Math.Max(0, value).ToString());
                }
                catch { }
            }
        }

        private static void Log(string message)
        {
            try
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Clinic Logs");
                Directory.CreateDirectory(dir);
                File.AppendAllText(Path.Combine(dir, "backup.log"), $"{DateTime.Now:yyyy/MM/dd HH:mm:ss}  {message}{Environment.NewLine}");
            }
            catch { }
        }

        public AutoBackupService(IServiceProvider serviceProvider)
        {
            _serviceProvider = serviceProvider;
            _backupDirectory = BackupDirectory;

            if (!Directory.Exists(_backupDirectory))
            {
                Directory.CreateDirectory(_backupDirectory);
            }

            // فحص كل ساعة: هل حان وقت نسخة جديدة؟
            _timer = new System.Timers.Timer(TimeSpan.FromHours(1).TotalMilliseconds);
            _timer.Elapsed += OnTimerElapsed;
            _timer.AutoReset = true;
        }

        /// <summary>
        /// بدء خدمة النسخ الاحتياطي التلقائي
        /// </summary>
        public void Start()
        {
            if (!_disposed)
            {
                _timer.Start();

                // أول فحص بعد دقيقة حتى لا يتزامن مع تحميل البرنامج
                Task.Run(async () =>
                {
                    await Task.Delay(TimeSpan.FromMinutes(1));
                    await BackupIfDueAsync();
                });
            }
        }

        /// <summary>
        /// إيقاف خدمة النسخ الاحتياطي التلقائي
        /// </summary>
        public void Stop()
        {
            _timer?.Stop();
        }

        /// <summary>تاريخ آخر نسخة تلقائية في المجلد (أو null)</summary>
        public DateTime? LastBackupTime
        {
            get
            {
                try
                {
                    DateTime? last = null;
                    foreach (var f in GetAvailableBackups())
                        if (last == null || f.LastWriteTime > last) last = f.LastWriteTime;
                    return last;
                }
                catch { return null; }
            }
        }

        private async void OnTimerElapsed(object? sender, ElapsedEventArgs e)
        {
            await BackupIfDueAsync();
        }

        /// <summary>
        /// تأخذ نسخة إن كان النسخ مفعّلاً ومضى على آخر نسخة المدى المختار
        /// </summary>
        public async Task BackupIfDueAsync()
        {
            int days = IntervalDays;
            if (days <= 0 || _disposed) return;

            var last = LastBackupTime;
            // سماح ساعة حتى لا تتأخر النسخة يوماً كاملاً بسبب فرق دقائق
            if (last != null && DateTime.Now - last.Value < TimeSpan.FromDays(days) - TimeSpan.FromHours(1))
                return;

            if (Interlocked.Exchange(ref _running, 1) == 1) return;
            try
            {
                using var scope = _serviceProvider.CreateScope();
                var context = scope.ServiceProvider.GetRequiredService<ClinicContext>();

                var backupPath = await DatabaseHelper.CreateScheduledBackupAsync(context, _backupDirectory);
                Log($"auto backup ({days}d): {backupPath}");

                // الاحتفاظ بآخر 5 نسخ تقريباً (ولا أقل من 7 أيام)
                await DatabaseHelper.CleanOldBackupsAsync(_backupDirectory, Math.Max(7, days * 5));
            }
            catch (Exception ex)
            {
                Log($"auto backup failed: {ex.Message}");
            }
            finally
            {
                Interlocked.Exchange(ref _running, 0);
            }
        }

        /// <summary>
        /// إنشاء نسخة احتياطية فورية
        /// </summary>
        public async Task<string> CreateImmediateBackupAsync()
        {
            try
            {
                using var scope = _serviceProvider.CreateScope();
                var context = scope.ServiceProvider.GetRequiredService<ClinicContext>();

                return await DatabaseHelper.CreateScheduledBackupAsync(context, _backupDirectory);
            }
            catch (Exception ex)
            {
                throw new Exception($"فشل في إنشاء النسخة الاحتياطية الفورية: {ex.Message}");
            }
        }

        /// <summary>
        /// الحصول على قائمة بالنسخ الاحتياطية المتاحة
        /// </summary>
        public FileInfo[] GetAvailableBackups()
        {
            try
            {
                var directory = new DirectoryInfo(_backupDirectory);
                if (!directory.Exists)
                    return new FileInfo[0];

                return directory.GetFiles("clinic_*_backup_*.mdf", SearchOption.TopDirectoryOnly);
            }
            catch
            {
                return new FileInfo[0];
            }
        }

        public void Dispose()
        {
            if (!_disposed)
            {
                _timer?.Stop();
                _timer?.Dispose();
                _disposed = true;
            }
        }
    }

    /// <summary>
    /// إضافة خدمة النسخ الاحتياطي التلقائي إلى App.xaml.cs
    /// </summary>
    public static class ServiceCollectionExtensions
    {
        public static IServiceCollection AddAutoBackupService(this IServiceCollection services)
        {
            services.AddSingleton<AutoBackupService>();
            return services;
        }
    }
}

// كيفية استخدام الخدمة في App.xaml.cs:
/*
public partial class App : Application
{
    public static IServiceProvider ServiceProvider { get; private set; }
    private AutoBackupService _autoBackupService;

    public App()
    {
        var builder = new ConfigurationBuilder()
            .SetBasePath(Directory.GetCurrentDirectory())
            .AddJsonFile("appsettings.json", optional: false, reloadOnChange: true);

        IConfiguration configuration = builder.Build();
        var services = new ServiceCollection();

        services.AddDbContext<ClinicContext>(options =>
            options.UseSqlServer(configuration.GetConnectionString("ClinicDb")),
            ServiceLifetime.Transient
        );

        // إضافة خدمة النسخ الاحتياطي التلقائي
        services.AddAutoBackupService();

        ServiceProvider = services.BuildServiceProvider();

        // بدء خدمة النسخ الاحتياطي التلقائي
        _autoBackupService = ServiceProvider.GetRequiredService<AutoBackupService>();
        _autoBackupService.Start();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _autoBackupService?.Dispose();
        base.OnExit(e);
    }
}
*/