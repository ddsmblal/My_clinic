using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using My_clinic.Models;
using My_clinic.Services;
using System;
using System.IO;
using System.Windows;
using System.Globalization;
using System.Threading;
using System.Security.Cryptography;
using System.Text;
namespace My_clinic
{
    // في App.xaml.cs
    public partial class App : Application
    {
        public static IServiceProvider ServiceProvider { get; private set; } = null!;
        private AutoBackupService? _autoBackupService;

        public App()
        {
            // تسجيل أي خطأ غير معالج في ملف تقرير بدل الإغلاق الصامت
            My_clinic.Helpers.CrashLogger.Register(this);

            try
            {
                InitializeServices();
            }
            catch (Exception ex)
            {
                var path = My_clinic.Helpers.CrashLogger.WriteReport(ex, "App() - تهيئة البرنامج");
                MessageBox.Show($"❌ فشل تشغيل البرنامج.\n\nالخطأ: {ex.GetBaseException().Message}\n\n" +
                                (path != null ? $"تم حفظ تقرير مفصل في:\n{path}" : "تعذر حفظ ملف التقرير."),
                                "تقرير خطأ", MessageBoxButton.OK, MessageBoxImage.Error,
                                MessageBoxResult.OK, MessageBoxOptions.RtlReading);
                Environment.Exit(1);
            }
        }

        private void InitializeServices()
        {
            // استخدام مجلد البرنامج وليس مجلد العمل الحالي (يختلف عند التشغيل من اختصار)
            var builder = new ConfigurationBuilder()
                .SetBasePath(AppContext.BaseDirectory)
                .AddJsonFile("appsettings.json", optional: false, reloadOnChange: true);

            IConfiguration configuration = builder.Build();
            var services = new ServiceCollection();
            var connectionString = configuration.GetConnectionString("ClinicDb");
            bool initializeLocalDatabase = string.Equals(
                configuration["InitializeLocalDatabase"], "true", StringComparison.OrdinalIgnoreCase);
            if (initializeLocalDatabase)
            {
                var connection = new SqlConnectionStringBuilder(connectionString);
                connection.AttachDBFilename = connection.AttachDBFilename.Replace(
                    "|DataDirectory|", AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar));
                ResolveLocalDatabaseName(connection);
                connectionString = connection.ConnectionString;
            }

            // تحديث مهم: استخدام Transient للحصول على سياقات منفصلة
            services.AddDbContext<ClinicContext>(options =>
                // قاعدة البيانات بمستوى توافق قديم (أقل من 130) لا تدعم OPENJSON،
                // لذلك نُعلم EF Core بذلك حتى يولّد استعلامات IN (...) بدلاً منها
                options.UseSqlServer(connectionString,
                    sql => sql.UseCompatibilityLevel(120)),
                ServiceLifetime.Transient
            );

            services.AddSingleton<AutoBackupService>();
            ServiceProvider = services.BuildServiceProvider();
            if (initializeLocalDatabase)
            {
                using var context = ServiceProvider.GetRequiredService<ClinicContext>();
                context.Database.EnsureCreated();
            }

            // عمود name_en في قوائم الأسعار + تعبئة الترجمات (قبل أي استعلام على القوائم)
            using (var catalogContext = ServiceProvider.GetRequiredService<ClinicContext>())
                My_clinic.Helpers.CatalogSchemaHelper.EnsureEnglishNames(catalogContext);

            // عمود الزيارة القادمة: من int إلى تاريخ نصي (قبل أي استعلام على المرضى)
            using (var patientContext = ServiceProvider.GetRequiredService<ClinicContext>())
                My_clinic.Helpers.PatientSchemaHelper.EnsureNextVisitIsDate(patientContext);

            // جدول المصروفات (لحساب المردود الصافي)
            using (var expenseContext = ServiceProvider.GetRequiredService<ClinicContext>())
                My_clinic.Helpers.ExpenseSchemaHelper.EnsureExpensesTable(expenseContext);

            _autoBackupService = ServiceProvider.GetRequiredService<AutoBackupService>();
            _autoBackupService.Start();
        }

        private static void ResolveLocalDatabaseName(SqlConnectionStringBuilder connection)
        {
            string path = Path.GetFullPath(connection.AttachDBFilename);
            string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path.ToUpperInvariant())));
            string alternateName = $"MyClinic_{hash[..24]}";
            var master = new SqlConnectionStringBuilder(connection.ConnectionString)
            {
                InitialCatalog = "master",
                AttachDBFilename = ""
            };
            using var sql = new SqlConnection(master.ConnectionString);
            sql.Open();
            using var command = sql.CreateCommand();
            command.CommandText = "SELECT physical_name FROM sys.master_files WHERE database_id = DB_ID(@name) AND file_id = 1";
            var name = command.Parameters.Add("@name", System.Data.SqlDbType.NVarChar, 128);
            name.Value = alternateName;
            if (command.ExecuteScalar() is string alternatePath &&
                string.Equals(alternatePath, path, StringComparison.OrdinalIgnoreCase))
            {
                connection.InitialCatalog = alternateName;
                return;
            }

            name.Value = connection.InitialCatalog;
            if (command.ExecuteScalar() is string existingPath &&
                !string.Equals(existingPath, path, StringComparison.OrdinalIgnoreCase))
                connection.InitialCatalog = alternateName;
        }
        protected override void OnStartup(StartupEventArgs e)
        {
            // تغيير تنسيق التاريخ لكل البرنامج
            CultureInfo customCulture = (CultureInfo)CultureInfo.InvariantCulture.Clone();
            customCulture.DateTimeFormat.ShortDatePattern = "yyyy/MM/dd";
            customCulture.DateTimeFormat.LongDatePattern = "yyyy/MM/dd";

            Thread.CurrentThread.CurrentCulture = customCulture;
            Thread.CurrentThread.CurrentUICulture = customCulture;

            // لغة الواجهة (عربي/إنجليزي) - تُطبق على كل النوافذ عند تحميلها
            My_clinic.Localization.Loc.Initialize();

            base.OnStartup(e);
        }
        protected override void OnExit(ExitEventArgs e)
        {
            _autoBackupService?.Dispose();
            base.OnExit(e);
        }
    }
}
