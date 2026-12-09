using System;
using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using My_clinic.Models;

namespace My_clinic.Helpers
{
    /// <summary>
    /// تعديلات مخطط جدول المرضى (info) عند بدء التشغيل، لأن البرنامج لا يستخدم migrations
    /// </summary>
    public static class PatientSchemaHelper
    {
        /// <summary>
        /// العمود next_visit كان int فلا يقبل تاريخاً (كان يُحفظ فارغاً دائماً).
        /// يُحوَّل إلى نص بصيغة yyyy/MM/dd مثل visit_date. التحويل من int إلى nvarchar لا يفقد أي قيمة.
        /// </summary>
        public static void EnsureNextVisitIsDate(ClinicContext context)
        {
            try
            {
                // استعلام واحد للفحصين (أجزاء من الألف من الثانية بعد أول تشغيل)
                context.Database.ExecuteSqlRaw(
                    "IF EXISTS (SELECT 1 FROM INFORMATION_SCHEMA.COLUMNS " +
                    "WHERE TABLE_NAME = 'info' AND COLUMN_NAME = 'next_visit' AND DATA_TYPE = 'int') " +
                    "ALTER TABLE dbo.info ALTER COLUMN next_visit NVARCHAR(20) NULL; " +
                    // الموعد القادم الذي حُدد مع كل جلسة (يُعرض على بطاقتها)
                    "IF COL_LENGTH(N'dbo.current_treat', N'next_visit') IS NULL " +
                    "ALTER TABLE dbo.current_treat ADD next_visit NVARCHAR(20) NULL; " +
                    // قواعد بيانات النسخ القديمة لا تحتوي عمود الجنس، فيتعطل تحميل قائمة المرضى
                    "IF COL_LENGTH(N'dbo.info', N'gender') IS NULL " +
                    "ALTER TABLE dbo.info ADD gender NVARCHAR(10) NULL;");
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"EnsureNextVisitIsDate failed: {ex.Message}");
            }
        }
    }
}
