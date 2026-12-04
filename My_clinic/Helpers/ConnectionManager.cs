using System;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using My_clinic.Models;

namespace My_clinic.Helpers
{
    /// <summary>
    /// فئة لإدارة اتصالات قاعدة البيانات وحل مشاكل الملفات المقفلة
    /// </summary>
    public static class ConnectionManager
    {
        /// <summary>
        /// إغلاق جميع اتصالات Entity Framework بقوة
        /// </summary>
        public static async Task ForceCloseAllEntityFrameworkConnectionsAsync()
        {
            try
            {
                // الحصول على جميع الخدمات المسجلة
                var serviceProvider = App.ServiceProvider;

                // محاولة الوصول إلى جميع السياقات المفتوحة وإغلاقها
                using (var scope = serviceProvider.CreateScope())
                {
                    var context = scope.ServiceProvider.GetService<ClinicContext>();
                    if (context != null)
                    {
                        await context.Database.CloseConnectionAsync();
                        await context.DisposeAsync();
                    }
                }

                // تطبيق Garbage Collection بقوة
                for (int i = 0; i < 3; i++)
                {
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    await Task.Delay(1000);
                }
            }
            catch (Exception ex)
            {
                // تسجيل الخطأ لكن لا نرمي استثناء
                System.Diagnostics.Debug.WriteLine($"خطأ في إغلاق اتصالات Entity Framework: {ex.Message}");
            }
        }

        /// <summary>
        /// إنشاء سياق جديد مع إعدادات محسنة
        /// </summary>
        public static ClinicContext CreateOptimizedContext()
        {
            var serviceProvider = App.ServiceProvider;

            // إنشاء scope جديد لضمان سياق منفصل
            var scope = serviceProvider.CreateScope();
            var context = scope.ServiceProvider.GetRequiredService<ClinicContext>();

            // تطبيق إعدادات محسنة
            context.Database.SetCommandTimeout(TimeSpan.FromMinutes(5));

            return context;
        }

        /// <summary>
        /// تنفيذ عملية آمنة مع قاعدة البيانات
        /// </summary>
        public static async Task<T> ExecuteSafeOperationAsync<T>(Func<ClinicContext, Task<T>> operation)
        {
            ClinicContext context = null;
            try
            {
                context = CreateOptimizedContext();
                return await operation(context);
            }
            finally
            {
                if (context != null)
                {
                    await context.Database.CloseConnectionAsync();
                    await context.DisposeAsync();
                }
            }
        }

        /// <summary>
        /// تنفيذ عملية آمنة بدون إرجاع قيمة
        /// </summary>
        public static async Task ExecuteSafeOperationAsync(Func<ClinicContext, Task> operation)
        {
            ClinicContext context = null;
            try
            {
                context = CreateOptimizedContext();
                await operation(context);
            }
            finally
            {
                if (context != null)
                {
                    await context.Database.CloseConnectionAsync();
                    await context.DisposeAsync();
                }
            }
        }

        /// <summary>
        /// إعادة تشغيل خدمات قاعدة البيانات
        /// </summary>
        public static async Task RestartDatabaseServicesAsync()
        {
            try
            {
                await ForceCloseAllEntityFrameworkConnectionsAsync();

                // انتظار إضافي لضمان إغلاق جميع الاتصالات
                await Task.Delay(5000);

                // محاولة إنشاء اتصال اختباري جديد
                using var testContext = CreateOptimizedContext();
                await testContext.Database.CanConnectAsync();
            }
            catch (Exception ex)
            {
                throw new Exception($"فشل في إعادة تشغيل خدمات قاعدة البيانات: {ex.Message}");
            }
        }

        /// <summary>
        /// التحقق من صحة الاتصال بقاعدة البيانات
        /// </summary>
        public static async Task<bool> TestConnectionHealthAsync()
        {
            try
            {
                using var context = CreateOptimizedContext();
                return await context.Database.CanConnectAsync();
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// الحصول على معلومات حالة الاتصال
        /// </summary>
        public static async Task<ConnectionStatus> GetConnectionStatusAsync()
        {
            var status = new ConnectionStatus();

            try
            {
                using var context = CreateOptimizedContext();

                status.CanConnect = await context.Database.CanConnectAsync();
                status.DatabaseExists = await context.Database.CanConnectAsync();

                if (status.CanConnect)
                {
                    // اختبار استعلام بسيط
                    var count = await context.Infos.CountAsync();
                    status.IsResponding = true;
                    status.RecordCount = count;
                }
            }
            catch (Exception ex)
            {
                status.ErrorMessage = ex.Message;
                status.CanConnect = false;
                status.IsResponding = false;
            }

            return status;
        }
    }

    /// <summary>
    /// فئة لحفظ معلومات حالة الاتصال
    /// </summary>
    public class ConnectionStatus
    {
        public bool CanConnect { get; set; }
        public bool DatabaseExists { get; set; }
        public bool IsResponding { get; set; }
        public int RecordCount { get; set; }
        public string ErrorMessage { get; set; }

        public bool IsHealthy => CanConnect && DatabaseExists && IsResponding;

        public string StatusDescription
        {
            get
            {
                if (IsHealthy)
                    return $"الاتصال سليم - {RecordCount} سجل";

                if (!CanConnect)
                    return "فشل الاتصال بقاعدة البيانات";

                if (!DatabaseExists)
                    return "قاعدة البيانات غير موجودة";

                if (!IsResponding)
                    return "قاعدة البيانات لا تستجيب";

                return "حالة غير معروفة";
            }
        }
    }
}