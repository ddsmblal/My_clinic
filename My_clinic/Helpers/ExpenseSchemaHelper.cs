using Microsoft.EntityFrameworkCore;
using My_clinic.Models;
using System;
using System.Diagnostics;
using System.Linq;

namespace My_clinic.Helpers
{
    /// <summary>
    /// إنشاء جدول المصروفات (expenses) إن لم يكن موجوداً. لا توجد ترحيلات EF في المشروع،
    /// لذلك يُستدعى عند بدء البرنامج وعند فتح نافذة المصروفات (بعد استعادة نسخة احتياطية قديمة مثلاً).
    /// عند الإنشاء تُنقل مرة واحدة سجلات جدولي البرنامج القديم:
    /// n_masrof_mat (مصروف المواد) و n_masrofat_makh (مصروفات المخبر) إن وُجدت فيهما بيانات.
    /// </summary>
    public static class ExpenseSchemaHelper
    {
        public const string Materials = "مواد";
        public const string Lab = "مخبر";

        /// <summary>فئات المصروفات (تُخزّن بالعربية وتُترجم عند العرض فقط)</summary>
        public static readonly string[] Categories =
        {
            Materials,
            Lab,
            "إيجار",
            "رواتب وأجور",
            "كهرباء وماء وإنترنت",
            "صيانة وأجهزة",
            "أخرى",
        };

        public static void EnsureExpensesTable(ClinicContext context)
        {
            try
            {
                if (TableExists(context, "expenses")) return;

                context.Database.ExecuteSqlRaw(
                    "CREATE TABLE dbo.expenses (" +
                    "id INT IDENTITY(1,1) NOT NULL PRIMARY KEY, " +
                    "expense_date NVARCHAR(20) NOT NULL, " +
                    "category NVARCHAR(50) NOT NULL, " +
                    "description NVARCHAR(300) NULL, " +
                    "amount DECIMAL(18,2) NOT NULL, " +
                    "pid INT NULL)");

                CopyLegacy(context, "n_masrof_mat", "mat", Materials);
                CopyLegacy(context, "n_masrofat_makh", "job", Lab);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"EnsureExpensesTable: {ex.Message}");
            }
        }

        private static bool TableExists(ClinicContext context, string table) =>
            context.Database
                .SqlQuery<int>($"SELECT CASE WHEN OBJECT_ID({"dbo." + table}, N'U') IS NULL THEN 0 ELSE 1 END AS Value")
                .AsEnumerable()
                .First() == 1;

        private static void CopyLegacy(ClinicContext context, string table, string textColumn, string category)
        {
            try
            {
                if (!TableExists(context, table)) return;

                // أسماء الجداول والأعمدة ثوابت داخلية وليست إدخالاً من المستخدم
#pragma warning disable EF1002
                context.Database.ExecuteSqlRaw(
                    "INSERT INTO dbo.expenses (expense_date, category, description, amount) " +
                    $"SELECT ISNULL(RTRIM([date]), N''), {{0}}, [{textColumn}], ISNULL([price], 0) " +
                    $"FROM dbo.{table} WHERE ISNULL([price], 0) <> 0",
                    category);
#pragma warning restore EF1002
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"CopyLegacy {table}: {ex.Message}");
            }
        }
    }
}
