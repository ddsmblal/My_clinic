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
    public class AutoBackupService : IDisposable
    {
        private readonly System.Timers.Timer _timer;
        private readonly IServiceProvider _serviceProvider;
        private readonly string _backupDirectory;
        private bool _disposed = false;

        public AutoBackupService(IServiceProvider serviceProvider)
        {
            _serviceProvider = serviceProvider;

            // إنشاء مجلد النسخ الاحتياطية التلقائية
            _backupDirectory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                "Clinic Backups",
                "Auto"
            );

            if (!Directory.Exists(_backupDirectory))
            {
                Directory.CreateDirectory(_backupDirectory);
            }

            // إعداد Timer للنسخ الاحتياطي اليومي (كل 24 ساعة)
            _timer = new System.Timers.Timer(TimeSpan.FromHours(24).TotalMilliseconds);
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

                // إنشاء نسخة احتياطية فورية عند بدء الخدمة
                Task.Run(async () => await CreateBackupAsync());
            }
        }

        /// <summary>
        /// إيقاف خدمة النسخ الاحتياطي التلقائي
        /// </summary>
        public void Stop()
        {
            _timer?.Stop();
        }

        /// <summary>
        /// تعيين توقيت النسخ الاحتياطي (بالساعات)
        /// </summary>
        public void SetInterval(double hours)
        {
            if (hours > 0 && !_disposed)
            {
                _timer.Stop();
                _timer.Interval = TimeSpan.FromHours(hours).TotalMilliseconds;
                _timer.Start();
            }
        }

        private async void OnTimerElapsed(object sender, ElapsedEventArgs e)
        {
            await CreateBackupAsync();
        }

        private async Task CreateBackupAsync()
        {
            try
            {
                using var scope = _serviceProvider.CreateScope();
                var context = scope.ServiceProvider.GetRequiredService<ClinicContext>();

                var backupPath = await DatabaseHelper.CreateScheduledBackupAsync(context, _backupDirectory);

                // تنظيف النسخ القديمة (الاحتفاظ بـ 7 أيام للنسخ التلقائية)
                await DatabaseHelper.CleanOldBackupsAsync(_backupDirectory, 7);

                // تسجيل النجاح (يمكن إضافة نظام تسجيل هنا)
                Console.WriteLine($"تم إنشاء نسخة احتياطية تلقائية: {backupPath}");
            }
            catch (Exception ex)
            {
                // تسجيل الخطأ (يمكن إضافة نظام تسجيل هنا)
                Console.WriteLine($"خطأ في النسخ الاحتياطي التلقائي: {ex.Message}");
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