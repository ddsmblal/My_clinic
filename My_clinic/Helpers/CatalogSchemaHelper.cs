using Microsoft.EntityFrameworkCore;
using My_clinic.Models;
using System;
using System.Linq;

namespace My_clinic.Helpers
{
    /// <summary>
    /// إنشاء جداول قوائم الأسعار الإضافية (list6/list7/list8) إن لم تكن موجودة في قاعدة البيانات،
    /// وتعبئتها بأصناف وأسعار افتراضية مرة واحدة فقط عند الإنشاء.
    /// لا توجد ترحيلات EF في المشروع، لذلك يُستدعى هذا قبل قراءة القوائم
    /// (يعمل أيضاً على قاعدة بيانات العيادة وعلى النسخ الاحتياطية القديمة بعد الاستعادة).
    /// </summary>
    public static class CatalogSchemaHelper
    {
        // الأسعار الافتراضية بنفس مقياس القوائم الحالية، ويمكن تعديلها من "إعدادات النظام"
        private static readonly (string Name, int Price)[] OrthoDefaults =
        {
            ("استشارة وتشخيص وسجلات تقويمية", 100000),
            ("تقويم ثابت معدني - فك واحد", 3000000),
            ("تقويم ثابت معدني - فكين", 5000000),
            ("تقويم ثابت خزفي تجميلي - فكين", 6500000),
            ("تقويم ذاتي الربط - فكين", 7000000),
            ("تقويم شفاف (Aligners)", 9000000),
            ("تقويم لساني - فكين", 10000000),
            ("جهاز تقويم متحرك", 1000000),
            ("جهاز وظيفي (Twin Block)", 1500000),
            ("جهاز توسيع الفك (RPE)", 1200000),
            ("قناع وجهي / جهاز خارج فموي", 1200000),
            ("حافظ مسافة", 400000),
            ("برغي تقويمي مصغر (Mini-screw)", 500000),
            ("زيارة متابعة وتفعيل", 75000),
            ("إعادة لصق براكيت", 50000),
            ("مثبت متحرك (Retainer) - فك", 400000),
            ("مثبت ثابت (سلك لساني) - فك", 300000),
        };

        private static readonly (string Name, int Price)[] PerioDefaults =
        {
            ("فحص وتقييم لثوي وتخطيط جيوب", 50000),
            ("تقليح وتلميع - كامل الفم", 150000),
            ("تجريف وتسوية جذور - ربع فك", 200000),
            ("تجريف مفتوح (جراحة سديلة) - ربع فك", 500000),
            ("قطع لثة / تشذيب لثة", 150000),
            ("تطويل تاج سريري", 300000),
            ("طعم لثوي حر", 600000),
            ("طعم نسيج ضام", 800000),
            ("تجديد عظمي موجه (GBR)", 1000000),
            ("تجبير أسنان متحركة", 250000),
            ("علاج داعم دوري", 100000),
        };

        private static readonly (string Name, int Price)[] RehabDefaults =
        {
            ("طقم كامل - فك واحد", 1500000),
            ("طقم كامل - فكين", 2800000),
            ("طقم فوري", 1200000),
            ("طقم جزئي متحرك أكريل", 800000),
            ("طقم جزئي هيكلي (كروم كوبالت)", 1500000),
            ("تبطين طقم", 200000),
            ("طقم على زرعات (Overdenture) - فك", 4000000),
            ("All-on-4 - فك واحد", 15000000),
            ("All-on-6 - فك واحد", 20000000),
            ("جسر ثابت كامل على زرعات - فك", 25000000),
            ("إعادة تأهيل إطباقي بالتيجان - فك", 12000000),
            ("جبيرة إطباقية (Night guard)", 300000),
        };

        public static void EnsureExtraCatalogs(ClinicContext context)
        {
            RegroupOldCatalogsOnce(context);

            try
            {
                bool created = false;
                if (CreateTableIfMissing(context, "list6"))
                {
                    Seed(context, context.List6s, OrthoDefaults, (n, p) => new List6 { Name = n, Price = p, TreatmentCode = "" });
                    created = true;
                }
                // أصناف التقويم الثابت (الحاصرات) تأخذ أيقونة البراكيت لتظهر على أسنان الفك في الخريطة
                context.Database.ExecuteSqlRaw(OrthoIconsSql);
                // صنف All-on-4 يأخذ أيقونته (جسر على لثة وردية + 4 زرعات) مرة واحدة
                context.Database.ExecuteSqlRaw(AllOn4IconSql);
                context.Database.ExecuteSqlRaw(AllOn6IconSql);
                // الجسر الكامل على زرعات: عند إضافته يُسأل عن عدد الزرعات وتُوزَّع على الفك
                context.Database.ExecuteSqlRaw(FullArchIconSql);
                if (CreateTableIfMissing(context, "list7"))
                {
                    Seed(context, context.List7s, PerioDefaults, (n, p) => new List7 { Name = n, Price = p, TreatmentCode = "" });
                    created = true;
                }
                if (CreateTableIfMissing(context, "list8"))
                {
                    Seed(context, context.List8s, RehabDefaults, (n, p) => new List8 { Name = n, Price = p, TreatmentCode = "" });
                    created = true;
                }
                // الأصناف المضافة الآن تحتاج أسماءها الإنجليزية
                if (created) EnsureEnglishNames(context);
            }
            catch (Exception ex)
            {
                // لا نوقف البرنامج: القوائم الجديدة ستظهر فارغة فقط
                CrashLogger.WriteReport(ex, "CatalogSchemaHelper - إنشاء قوائم التقويم/اللثة/إعادة التأهيل");
            }
        }

        /// <summary>
        /// إعادة توزيع أصناف القوائم القديمة (list1..list5) مرة واحدة فقط على تصنيفات جديدة:
        /// 1 الحشوات والتشخيص | 2 المعالجات اللبية | 3 التيجان والجسور والأوتاد | 4 التجميل | 5 الجراحة والقلع والزرع.
        /// يُصنَّف كل صنف حسب كلمات اسمه، والصنف غير المعروف يذهب للتصنيف الأقرب لقائمته القديمة.
        /// تُحذف الصفوف الفارغة والأصناف المكررة، وتُعطى أيقونة خريطة للأصناف التي بلا أيقونة.
        /// يُسجَّل التنفيذ في جدول app_migrations حتى لا يتكرر، ويتم كله داخل transaction واحدة.
        /// </summary>
        private static void RegroupOldCatalogsOnce(ClinicContext context)
        {
            try
            {
                context.Database.ExecuteSqlRaw(RegroupSql);
                // تصحيح لاحق لمن طُبّقت عنده إعادة التوزيع الأولى (مرة واحدة أيضاً)
                context.Database.ExecuteSqlRaw(RegroupFixSql);
            }
            catch (Exception ex)
            {
                // عند الفشل تُلغى العملية كاملة وتبقى القوائم كما كانت
                CrashLogger.WriteReport(ex, "CatalogSchemaHelper - إعادة توزيع القوائم القديمة");
            }
        }

        private const string AllOn4IconSql = @"
            IF OBJECT_ID(N'dbo.list8', N'U') IS NOT NULL AND OBJECT_ID(N'dbo.app_migrations', N'U') IS NOT NULL
               AND NOT EXISTS (SELECT 1 FROM dbo.app_migrations WHERE name = N'list8-allon4-icon')
            BEGIN
                UPDATE dbo.list8 SET TreatmentCode = N'allon4'
                WHERE ISNULL(LTRIM(RTRIM(TreatmentCode)), N'') = N''
                  AND REPLACE(REPLACE(name, N' ', N''), N'-', N'') LIKE N'%allon4%';
                INSERT INTO dbo.app_migrations (name) VALUES (N'list8-allon4-icon');
            END
";

        private const string AllOn6IconSql = @"
            IF OBJECT_ID(N'dbo.list8', N'U') IS NOT NULL AND OBJECT_ID(N'dbo.app_migrations', N'U') IS NOT NULL
               AND NOT EXISTS (SELECT 1 FROM dbo.app_migrations WHERE name = N'list8-allon6-icon')
            BEGIN
                UPDATE dbo.list8 SET TreatmentCode = N'allon6'
                WHERE ISNULL(LTRIM(RTRIM(TreatmentCode)), N'') = N''
                  AND REPLACE(REPLACE(name, N' ', N''), N'-', N'') LIKE N'%allon6%';
                INSERT INTO dbo.app_migrations (name) VALUES (N'list8-allon6-icon');
            END
";

        private const string FullArchIconSql = @"
            IF OBJECT_ID(N'dbo.list8', N'U') IS NOT NULL AND OBJECT_ID(N'dbo.app_migrations', N'U') IS NOT NULL
               AND NOT EXISTS (SELECT 1 FROM dbo.app_migrations WHERE name = N'list8-fullarch-icon')
            BEGIN
                UPDATE dbo.list8 SET TreatmentCode = N'fullarch'
                WHERE ISNULL(LTRIM(RTRIM(TreatmentCode)), N'') = N''
                  AND name LIKE N'%كامل على زرعات%';
                INSERT INTO dbo.app_migrations (name) VALUES (N'list8-fullarch-icon');
            END
";

        private const string OrthoIconsSql = @"
            IF OBJECT_ID(N'dbo.app_migrations', N'U') IS NOT NULL
               AND NOT EXISTS (SELECT 1 FROM dbo.app_migrations WHERE name = N'list6-ortho-icons')
            BEGIN
                UPDATE dbo.list6 SET TreatmentCode = N'ortho'
                WHERE ISNULL(LTRIM(RTRIM(TreatmentCode)), N'') = N''
                  AND (name LIKE N'%تقويم ثابت%' OR name LIKE N'%ذاتي الربط%' OR name LIKE N'%براكيت%' OR name LIKE N'%حاصر%');
                INSERT INTO dbo.app_migrations (name) VALUES (N'list6-ortho-icons');
            END
";

        private const string RegroupFixSql = @"
            SET XACT_ABORT ON;
            IF NOT EXISTS (SELECT 1 FROM dbo.app_migrations WHERE name = N'regroup-fix-1')
            BEGIN
                BEGIN TRAN;
                -- تضحيك = فصل جذري الرحى السفلية: ينتقل من التجميل (list4) إلى الجراحة (list5)
                INSERT INTO dbo.list5 (name, price, TreatmentCode)
                    SELECT name, price, TreatmentCode FROM dbo.list4 WHERE name LIKE N'%تضحيك%'
                    AND NOT EXISTS (SELECT 1 FROM dbo.list5 WHERE name LIKE N'%تضحيك%');
                DELETE FROM dbo.list4 WHERE name LIKE N'%تضحيك%';
                -- أيقونات الخريطة الجديدة للأصناف التي ليس لها أيقونة
                UPDATE dbo.list1 SET TreatmentCode = N'bicusp' WHERE ISNULL(LTRIM(RTRIM(TreatmentCode)), N'') = N'' AND (name LIKE N'%تضحيك%');
                UPDATE dbo.list1 SET TreatmentCode = N'xray' WHERE ISNULL(LTRIM(RTRIM(TreatmentCode)), N'') = N'' AND (name LIKE N'%اشعة%' OR name LIKE N'%أشعة%');
                UPDATE dbo.list1 SET TreatmentCode = N'mta' WHERE ISNULL(LTRIM(RTRIM(TreatmentCode)), N'') = N'' AND (name LIKE N'%ذروة مفتوحة%' OR name LIKE N'%MTA%');
                UPDATE dbo.list1 SET TreatmentCode = N'perforation' WHERE ISNULL(LTRIM(RTRIM(TreatmentCode)), N'') = N'' AND (name LIKE N'%انثقاب%');
                UPDATE dbo.list1 SET TreatmentCode = N'screw' WHERE ISNULL(LTRIM(RTRIM(TreatmentCode)), N'') = N'' AND (name LIKE N'%برغي%');
                UPDATE dbo.list1 SET TreatmentCode = N'saddle' WHERE ISNULL(LTRIM(RTRIM(TreatmentCode)), N'') = N'' AND (name LIKE N'%سرج%');
                UPDATE dbo.list1 SET TreatmentCode = N'cement' WHERE ISNULL(LTRIM(RTRIM(TreatmentCode)), N'') = N'' AND (name LIKE N'%تثبيت تاج%');
                UPDATE dbo.list1 SET TreatmentCode = N'decement' WHERE ISNULL(LTRIM(RTRIM(TreatmentCode)), N'') = N'' AND (name LIKE N'%نزع تاج%');
                UPDATE dbo.list1 SET TreatmentCode = N'lengthening' WHERE ISNULL(LTRIM(RTRIM(TreatmentCode)), N'') = N'' AND (name LIKE N'%تطويل تاج%');
                UPDATE dbo.list1 SET TreatmentCode = N'gingivectomy' WHERE ISNULL(LTRIM(RTRIM(TreatmentCode)), N'') = N'' AND (name LIKE N'%تشذيب لثة%');
                UPDATE dbo.list1 SET TreatmentCode = N'curettage' WHERE ISNULL(LTRIM(RTRIM(TreatmentCode)), N'') = N'' AND (name LIKE N'%تجريف%');
                UPDATE dbo.list2 SET TreatmentCode = N'bicusp' WHERE ISNULL(LTRIM(RTRIM(TreatmentCode)), N'') = N'' AND (name LIKE N'%تضحيك%');
                UPDATE dbo.list2 SET TreatmentCode = N'xray' WHERE ISNULL(LTRIM(RTRIM(TreatmentCode)), N'') = N'' AND (name LIKE N'%اشعة%' OR name LIKE N'%أشعة%');
                UPDATE dbo.list2 SET TreatmentCode = N'mta' WHERE ISNULL(LTRIM(RTRIM(TreatmentCode)), N'') = N'' AND (name LIKE N'%ذروة مفتوحة%' OR name LIKE N'%MTA%');
                UPDATE dbo.list2 SET TreatmentCode = N'perforation' WHERE ISNULL(LTRIM(RTRIM(TreatmentCode)), N'') = N'' AND (name LIKE N'%انثقاب%');
                UPDATE dbo.list2 SET TreatmentCode = N'screw' WHERE ISNULL(LTRIM(RTRIM(TreatmentCode)), N'') = N'' AND (name LIKE N'%برغي%');
                UPDATE dbo.list2 SET TreatmentCode = N'saddle' WHERE ISNULL(LTRIM(RTRIM(TreatmentCode)), N'') = N'' AND (name LIKE N'%سرج%');
                UPDATE dbo.list2 SET TreatmentCode = N'cement' WHERE ISNULL(LTRIM(RTRIM(TreatmentCode)), N'') = N'' AND (name LIKE N'%تثبيت تاج%');
                UPDATE dbo.list2 SET TreatmentCode = N'decement' WHERE ISNULL(LTRIM(RTRIM(TreatmentCode)), N'') = N'' AND (name LIKE N'%نزع تاج%');
                UPDATE dbo.list2 SET TreatmentCode = N'lengthening' WHERE ISNULL(LTRIM(RTRIM(TreatmentCode)), N'') = N'' AND (name LIKE N'%تطويل تاج%');
                UPDATE dbo.list2 SET TreatmentCode = N'gingivectomy' WHERE ISNULL(LTRIM(RTRIM(TreatmentCode)), N'') = N'' AND (name LIKE N'%تشذيب لثة%');
                UPDATE dbo.list2 SET TreatmentCode = N'curettage' WHERE ISNULL(LTRIM(RTRIM(TreatmentCode)), N'') = N'' AND (name LIKE N'%تجريف%');
                UPDATE dbo.list3 SET TreatmentCode = N'bicusp' WHERE ISNULL(LTRIM(RTRIM(TreatmentCode)), N'') = N'' AND (name LIKE N'%تضحيك%');
                UPDATE dbo.list3 SET TreatmentCode = N'xray' WHERE ISNULL(LTRIM(RTRIM(TreatmentCode)), N'') = N'' AND (name LIKE N'%اشعة%' OR name LIKE N'%أشعة%');
                UPDATE dbo.list3 SET TreatmentCode = N'mta' WHERE ISNULL(LTRIM(RTRIM(TreatmentCode)), N'') = N'' AND (name LIKE N'%ذروة مفتوحة%' OR name LIKE N'%MTA%');
                UPDATE dbo.list3 SET TreatmentCode = N'perforation' WHERE ISNULL(LTRIM(RTRIM(TreatmentCode)), N'') = N'' AND (name LIKE N'%انثقاب%');
                UPDATE dbo.list3 SET TreatmentCode = N'screw' WHERE ISNULL(LTRIM(RTRIM(TreatmentCode)), N'') = N'' AND (name LIKE N'%برغي%');
                UPDATE dbo.list3 SET TreatmentCode = N'saddle' WHERE ISNULL(LTRIM(RTRIM(TreatmentCode)), N'') = N'' AND (name LIKE N'%سرج%');
                UPDATE dbo.list3 SET TreatmentCode = N'cement' WHERE ISNULL(LTRIM(RTRIM(TreatmentCode)), N'') = N'' AND (name LIKE N'%تثبيت تاج%');
                UPDATE dbo.list3 SET TreatmentCode = N'decement' WHERE ISNULL(LTRIM(RTRIM(TreatmentCode)), N'') = N'' AND (name LIKE N'%نزع تاج%');
                UPDATE dbo.list3 SET TreatmentCode = N'lengthening' WHERE ISNULL(LTRIM(RTRIM(TreatmentCode)), N'') = N'' AND (name LIKE N'%تطويل تاج%');
                UPDATE dbo.list3 SET TreatmentCode = N'gingivectomy' WHERE ISNULL(LTRIM(RTRIM(TreatmentCode)), N'') = N'' AND (name LIKE N'%تشذيب لثة%');
                UPDATE dbo.list3 SET TreatmentCode = N'curettage' WHERE ISNULL(LTRIM(RTRIM(TreatmentCode)), N'') = N'' AND (name LIKE N'%تجريف%');
                UPDATE dbo.list4 SET TreatmentCode = N'bicusp' WHERE ISNULL(LTRIM(RTRIM(TreatmentCode)), N'') = N'' AND (name LIKE N'%تضحيك%');
                UPDATE dbo.list4 SET TreatmentCode = N'xray' WHERE ISNULL(LTRIM(RTRIM(TreatmentCode)), N'') = N'' AND (name LIKE N'%اشعة%' OR name LIKE N'%أشعة%');
                UPDATE dbo.list4 SET TreatmentCode = N'mta' WHERE ISNULL(LTRIM(RTRIM(TreatmentCode)), N'') = N'' AND (name LIKE N'%ذروة مفتوحة%' OR name LIKE N'%MTA%');
                UPDATE dbo.list4 SET TreatmentCode = N'perforation' WHERE ISNULL(LTRIM(RTRIM(TreatmentCode)), N'') = N'' AND (name LIKE N'%انثقاب%');
                UPDATE dbo.list4 SET TreatmentCode = N'screw' WHERE ISNULL(LTRIM(RTRIM(TreatmentCode)), N'') = N'' AND (name LIKE N'%برغي%');
                UPDATE dbo.list4 SET TreatmentCode = N'saddle' WHERE ISNULL(LTRIM(RTRIM(TreatmentCode)), N'') = N'' AND (name LIKE N'%سرج%');
                UPDATE dbo.list4 SET TreatmentCode = N'cement' WHERE ISNULL(LTRIM(RTRIM(TreatmentCode)), N'') = N'' AND (name LIKE N'%تثبيت تاج%');
                UPDATE dbo.list4 SET TreatmentCode = N'decement' WHERE ISNULL(LTRIM(RTRIM(TreatmentCode)), N'') = N'' AND (name LIKE N'%نزع تاج%');
                UPDATE dbo.list4 SET TreatmentCode = N'lengthening' WHERE ISNULL(LTRIM(RTRIM(TreatmentCode)), N'') = N'' AND (name LIKE N'%تطويل تاج%');
                UPDATE dbo.list4 SET TreatmentCode = N'gingivectomy' WHERE ISNULL(LTRIM(RTRIM(TreatmentCode)), N'') = N'' AND (name LIKE N'%تشذيب لثة%');
                UPDATE dbo.list4 SET TreatmentCode = N'curettage' WHERE ISNULL(LTRIM(RTRIM(TreatmentCode)), N'') = N'' AND (name LIKE N'%تجريف%');
                UPDATE dbo.list5 SET TreatmentCode = N'bicusp' WHERE ISNULL(LTRIM(RTRIM(TreatmentCode)), N'') = N'' AND (name LIKE N'%تضحيك%');
                UPDATE dbo.list5 SET TreatmentCode = N'xray' WHERE ISNULL(LTRIM(RTRIM(TreatmentCode)), N'') = N'' AND (name LIKE N'%اشعة%' OR name LIKE N'%أشعة%');
                UPDATE dbo.list5 SET TreatmentCode = N'mta' WHERE ISNULL(LTRIM(RTRIM(TreatmentCode)), N'') = N'' AND (name LIKE N'%ذروة مفتوحة%' OR name LIKE N'%MTA%');
                UPDATE dbo.list5 SET TreatmentCode = N'perforation' WHERE ISNULL(LTRIM(RTRIM(TreatmentCode)), N'') = N'' AND (name LIKE N'%انثقاب%');
                UPDATE dbo.list5 SET TreatmentCode = N'screw' WHERE ISNULL(LTRIM(RTRIM(TreatmentCode)), N'') = N'' AND (name LIKE N'%برغي%');
                UPDATE dbo.list5 SET TreatmentCode = N'saddle' WHERE ISNULL(LTRIM(RTRIM(TreatmentCode)), N'') = N'' AND (name LIKE N'%سرج%');
                UPDATE dbo.list5 SET TreatmentCode = N'cement' WHERE ISNULL(LTRIM(RTRIM(TreatmentCode)), N'') = N'' AND (name LIKE N'%تثبيت تاج%');
                UPDATE dbo.list5 SET TreatmentCode = N'decement' WHERE ISNULL(LTRIM(RTRIM(TreatmentCode)), N'') = N'' AND (name LIKE N'%نزع تاج%');
                UPDATE dbo.list5 SET TreatmentCode = N'lengthening' WHERE ISNULL(LTRIM(RTRIM(TreatmentCode)), N'') = N'' AND (name LIKE N'%تطويل تاج%');
                UPDATE dbo.list5 SET TreatmentCode = N'gingivectomy' WHERE ISNULL(LTRIM(RTRIM(TreatmentCode)), N'') = N'' AND (name LIKE N'%تشذيب لثة%');
                UPDATE dbo.list5 SET TreatmentCode = N'curettage' WHERE ISNULL(LTRIM(RTRIM(TreatmentCode)), N'') = N'' AND (name LIKE N'%تجريف%');
                INSERT INTO dbo.app_migrations (name) VALUES (N'regroup-fix-1');
                COMMIT;
            END
";

        private const string RegroupSql = @"
            SET XACT_ABORT ON;
            IF OBJECT_ID(N'dbo.app_migrations', N'U') IS NULL
                CREATE TABLE dbo.app_migrations (name NVARCHAR(100) NOT NULL PRIMARY KEY, applied_at DATETIME NOT NULL DEFAULT GETDATE());

            IF NOT EXISTS (SELECT 1 FROM dbo.app_migrations WHERE name = N'regroup-list1-5')
            BEGIN
                BEGIN TRAN;

                DECLARE @all TABLE (seq INT IDENTITY(1,1), src INT, name NVARCHAR(100), price INT, code NVARCHAR(100), target INT);

                INSERT INTO @all (src, name, price, code)
                SELECT src, name, price, code FROM (
                    SELECT 1 AS src, id, name, price, TreatmentCode AS code FROM dbo.list1
                    UNION ALL SELECT 2, id, name, price, TreatmentCode FROM dbo.list2
                    UNION ALL SELECT 3, id, name, price, TreatmentCode FROM dbo.list3
                    UNION ALL SELECT 4, id, name, price, TreatmentCode FROM dbo.list4
                    UNION ALL SELECT 5, id, name, price, TreatmentCode FROM dbo.list5
                ) x ORDER BY src, id;

                -- تنظيف: حذف الصفوف الفارغة وتوحيد المسافات
                DELETE FROM @all WHERE name IS NULL OR LTRIM(RTRIM(name)) = N'';
                UPDATE @all SET name = LTRIM(RTRIM(REPLACE(REPLACE(name, N'  ', N' '), N'  ', N' ')));
                UPDATE @all SET code = LTRIM(RTRIM(ISNULL(code, N'')));

                -- 1 حشوات وتشخيص | 2 لبية | 3 تيجان وجسور وأوتاد | 4 تجميل | 5 جراحة وقلع وزرع
                -- الافتراضي (لصنف غير معروف) حسب معنى القائمة القديمة
                UPDATE @all SET target = CASE src WHEN 1 THEN 2 WHEN 2 THEN 3 WHEN 3 THEN 1 WHEN 4 THEN 3 ELSE 5 END;

                -- قواعد حسب الاسم (الترتيب مهم: القاعدة اللاحقة تغلب)
                UPDATE @all SET target = 1 WHERE name LIKE N'%حشو%' OR name LIKE N'%محافظ%' OR name LIKE N'%اسمنت%' OR name LIKE N'%إسمنت%'
                                              OR name LIKE N'%املغم%' OR name LIKE N'%أملغم%' OR name LIKE N'%اشعة%' OR name LIKE N'%أشعة%';
                UPDATE @all SET target = 2 WHERE name LIKE N'%لبي%' OR name LIKE N'%اعادة معالجة%' OR name LIKE N'%إعادة معالجة%'
                                              OR name LIKE N'%تغطية%' OR name LIKE N'%ذروة مفتوحة%' OR name LIKE N'%انثقاب%';
                UPDATE @all SET target = 3 WHERE name LIKE N'%تاج%' OR name LIKE N'%وتد%' OR name LIKE N'%برغي%' OR name LIKE N'%دمية%'
                                              OR name LIKE N'%سرج%' OR name LIKE N'%جسر%' OR name LIKE N'%زيركون%' OR name LIKE N'%خزف%';
                UPDATE @all SET target = 4 WHERE name LIKE N'%فينير%' OR name LIKE N'%تبي%ض%';
                UPDATE @all SET target = 5 WHERE name LIKE N'%قلع%' OR name LIKE N'%زرع%' OR name LIKE N'%قطع ذروة%' OR name LIKE N'%تطويل تاج%'
                                              OR name LIKE N'%لثة%' OR name LIKE N'%تجريف%'
                                  OR name LIKE N'%تضحيك%'; -- تضحيك = فصل جذري الرحى السفلية (Bicuspidization)

                -- حذف التكرار (نفس الاسم في نفس القائمة الجديدة) مع إبقاء الأول
                ;WITH d AS (SELECT ROW_NUMBER() OVER (PARTITION BY target, name ORDER BY seq) AS rn FROM @all)
                DELETE FROM d WHERE rn > 1;

                -- أيقونات الخريطة للأصناف التي ليس لها أيقونة
                UPDATE @all SET code = N'post'      WHERE code = N'' AND name LIKE N'%وتد%';
                UPDATE @all SET code = N'apico'     WHERE code = N'' AND name LIKE N'%قطع ذروة%';
                UPDATE @all SET code = N'veneer'    WHERE code = N'' AND name LIKE N'%فينير%';
                UPDATE @all SET code = N'whitening' WHERE code = N'' AND name LIKE N'%تبي%ض%';
                UPDATE @all SET code = N'pulpotomy' WHERE code = N'' AND name LIKE N'%تغطية%';
                UPDATE @all SET code = N'fill'      WHERE code = N'' AND (name LIKE N'%حشو%' OR name LIKE N'%اسمنت%' OR name LIKE N'%املغم%');
                UPDATE @all SET code = N'ex'        WHERE code = N'' AND name LIKE N'%قلع%';
            UPDATE @all SET code = N'bicusp' WHERE code = N'' AND (name LIKE N'%تضحيك%');
            UPDATE @all SET code = N'xray' WHERE code = N'' AND (name LIKE N'%اشعة%' OR name LIKE N'%أشعة%');
            UPDATE @all SET code = N'mta' WHERE code = N'' AND (name LIKE N'%ذروة مفتوحة%' OR name LIKE N'%MTA%');
            UPDATE @all SET code = N'perforation' WHERE code = N'' AND (name LIKE N'%انثقاب%');
            UPDATE @all SET code = N'screw' WHERE code = N'' AND (name LIKE N'%برغي%');
            UPDATE @all SET code = N'saddle' WHERE code = N'' AND (name LIKE N'%سرج%');
            UPDATE @all SET code = N'cement' WHERE code = N'' AND (name LIKE N'%تثبيت تاج%');
            UPDATE @all SET code = N'decement' WHERE code = N'' AND (name LIKE N'%نزع تاج%');
            UPDATE @all SET code = N'lengthening' WHERE code = N'' AND (name LIKE N'%تطويل تاج%');
            UPDATE @all SET code = N'gingivectomy' WHERE code = N'' AND (name LIKE N'%تشذيب لثة%');
            UPDATE @all SET code = N'curettage' WHERE code = N'' AND (name LIKE N'%تجريف%');

                DELETE FROM dbo.list1; DELETE FROM dbo.list2; DELETE FROM dbo.list3; DELETE FROM dbo.list4; DELETE FROM dbo.list5;

                INSERT INTO dbo.list1 (name, price, TreatmentCode) SELECT name, price, code FROM @all WHERE target = 1 ORDER BY seq;
                INSERT INTO dbo.list2 (name, price, TreatmentCode) SELECT name, price, code FROM @all WHERE target = 2 ORDER BY seq;
                INSERT INTO dbo.list3 (name, price, TreatmentCode) SELECT name, price, code FROM @all WHERE target = 3 ORDER BY seq;
                INSERT INTO dbo.list4 (name, price, TreatmentCode) SELECT name, price, code FROM @all WHERE target = 4 ORDER BY seq;
                INSERT INTO dbo.list5 (name, price, TreatmentCode) SELECT name, price, code FROM @all WHERE target = 5 ORDER BY seq;

                INSERT INTO dbo.app_migrations (name) VALUES (N'regroup-list1-5');
                COMMIT;
            END
";

        /// <summary>
        /// الأسماء الإنجليزية لأصناف قوائم الأسعار (list1..list8):
        /// 1) يضيف العمود name_en إن لم يكن موجوداً.
        /// 2) يملأ الأسماء الفارغة من قاموس الترجمة (Localization/en.tsv) حين يكون الاسم العربي معروفاً.
        ///    الأسماء التي يكتبها المستخدم بنفسه في الإعدادات لا تُستبدل أبداً.
        /// 3) يسجل كل الأزواج (عربي ← إنجليزي) في Loc فتُعرض أسماء المعالجات بالإنجليزية في كل البرنامج
        ///    (القوائم، المعالجات والجلسات المحفوظة، التقارير) مع بقاء الاسم العربي هو المخزن.
        /// </summary>
        public static void EnsureEnglishNames(ClinicContext context)
        {
            try
            {
                var connection = context.Database.GetDbConnection();
                bool opened = false;
                if (connection.State != System.Data.ConnectionState.Open)
                {
                    connection.Open();
                    opened = true;
                }
                try
                {
                    var pairs = new List<KeyValuePair<string, string>>();
                    for (int n = 1; n <= 8; n++)
                    {
                        string table = "dbo.list" + n; // ثابت داخلي وليس إدخالاً من المستخدم
                        using (var cmd = connection.CreateCommand())
                        {
                            cmd.CommandText =
                                $"IF OBJECT_ID(N'{table}', N'U') IS NULL SELECT 0 ELSE BEGIN " +
                                $"IF COL_LENGTH(N'{table}', N'name_en') IS NULL ALTER TABLE {table} ADD name_en NVARCHAR(100) NULL; " +
                                "SELECT 1 END";
                            if (Convert.ToInt32(cmd.ExecuteScalar()) == 0) continue;
                        }

                        var rows = new List<(int Id, string Name, string? NameEn)>();
                        using (var cmd = connection.CreateCommand())
                        {
                            cmd.CommandText = $"SELECT id, name, name_en FROM {table} WHERE name IS NOT NULL";
                            using var reader = cmd.ExecuteReader();
                            while (reader.Read())
                                rows.Add((reader.GetInt32(0), reader.GetString(1).Trim(),
                                          reader.IsDBNull(2) ? null : reader.GetString(2).Trim()));
                        }

                        foreach (var row in rows)
                        {
                            string? english = row.NameEn;
                            if (string.IsNullOrEmpty(english))
                            {
                                english = Localization.Loc.Lookup(row.Name);
                                if (english == null) continue;
                                using var cmd = connection.CreateCommand();
                                cmd.CommandText = $"UPDATE {table} SET name_en = @en WHERE id = @id";
                                var pEn = cmd.CreateParameter(); pEn.ParameterName = "@en"; pEn.Value = english; cmd.Parameters.Add(pEn);
                                var pId = cmd.CreateParameter(); pId.ParameterName = "@id"; pId.Value = row.Id; cmd.Parameters.Add(pId);
                                cmd.ExecuteNonQuery();
                            }
                            if (row.Name.Length > 0)
                                pairs.Add(new(row.Name, english));
                        }
                    }
                    Localization.Loc.SetDataTranslations(pairs);
                }
                finally
                {
                    if (opened) connection.Close();
                }
            }
            catch (Exception ex)
            {
                // لا نوقف البرنامج: تبقى أسماء المعالجات بالعربية فقط
                CrashLogger.WriteReport(ex, "CatalogSchemaHelper - الأسماء الإنجليزية لقوائم الأسعار");
            }
        }

        /// <returns>true إذا أُنشئ الجدول الآن (جدول جديد يحتاج تعبئة)</returns>
        private static bool CreateTableIfMissing(ClinicContext context, string table)
        {
            bool exists = context.Database
                .SqlQuery<int>($"SELECT CASE WHEN OBJECT_ID({"dbo." + table}, N'U') IS NULL THEN 0 ELSE 1 END AS Value")
                .AsEnumerable()
                .First() == 1;
            if (exists) return false;

            // اسم الجدول ثابت داخلي (list6/list7/list8) وليس إدخالاً من المستخدم
#pragma warning disable EF1002
            context.Database.ExecuteSqlRaw(
                $"CREATE TABLE dbo.{table} (" +
                "id INT IDENTITY(1,1) NOT NULL PRIMARY KEY, " +
                "name NVARCHAR(100) NULL, " +
                "name_en NVARCHAR(100) NULL, " +
                "price INT NULL, " +
                "TreatmentCode NVARCHAR(100) NULL)");
#pragma warning restore EF1002
            return true;
        }

        private static void Seed<T>(ClinicContext context, DbSet<T> set, (string Name, int Price)[] items,
                                    Func<string, int, T> create) where T : class
        {
            set.AddRange(items.Select(i => create(i.Name, i.Price)));
            context.SaveChanges();
        }
    }
}
