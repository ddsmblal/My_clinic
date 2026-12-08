using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using My_clinic.Models;
using My_clinic.Utils;
using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace My_clinic.Helpers
{
    /// <summary>نتيجة الاستيراد من نسخة البرنامج القديم</summary>
    public sealed class LegacyImportResult
    {
        public string BackupPath = "";
        public int PatientsImported, PatientsSkipped, Treatments, Sessions, Images, ImageFailures, PricesUpdated;
        public int ExpensesImported, ExpensesSkipped;
        public List<string> UnmatchedPrices = new();
    }

    /// <summary>
    /// استيراد بيانات البرنامج القديم (نسخة .bak أو ملف .mdf) إلى قاعدة البيانات الحالية.
    /// - الملف المختار لا يُعدَّل: يُستعاد/يُرفق في قاعدة مؤقتة منفصلة تُحذف في النهاية.
    /// - البيانات تُضاف (لا يُحذف شيء من القاعدة الحالية)، والمريض الموجود مسبقاً (نفس الاسم الثلاثي والجوال) يُتجاوز،
    ///   فإعادة الاستيراد لا تكرر المرضى.
    /// - تُؤخذ نسخة احتياطية (.bak) من القاعدة الحالية قبل أي تعديل، ويتوقف الاستيراد إن فشلت.
    /// - المرضى والمعالجات والجلسات في معاملة واحدة: إما كلها أو لا شيء. الصور القديمة (مخزنة داخل القاعدة)
    ///   تُكتب ملفات في مجلد المريض وتُسجّل في PatientFiles بعد ذلك.
    /// - الأعمدة تُقرأ بالاسم إن وُجدت، فيعمل مع البنية القديمة الأصلية ومع النسخ التي أُضيفت لها أعمدة لاحقاً.
    /// </summary>
    public static class LegacyImportHelper
    {
        private static readonly string[] CatalogTables =
            { "list1", "list2", "list3", "list4", "list5", "list6", "list7", "list8" };

        public static Task<LegacyImportResult> ImportAsync(string sourcePath, bool updatePrices, IProgress<string> progress) =>
            Task.Run(() => Import(sourcePath, updatePrices, progress));

        private static LegacyImportResult Import(string sourcePath, bool updatePrices, IProgress<string> progress)
        {
            var result = new LegacyImportResult();
            string ext = Path.GetExtension(sourcePath).ToLowerInvariant();
            if (ext != ".bak" && ext != ".mdf")
                throw new InvalidOperationException("يجب اختيار ملف نسخة احتياطية (.bak) أو ملف قاعدة بيانات (.mdf)");

            string appConnection;
            using (var ctx = NewContext())
                appConnection = ctx.Database.GetConnectionString()!;
            string masterConnection = new SqlConnectionStringBuilder(appConnection)
            {
                AttachDBFilename = "",
                InitialCatalog = "master"
            }.ConnectionString;

            string tempDb = "MyClinicImport_" + Guid.NewGuid().ToString("N");
            string tempDir = Path.Combine(Path.GetTempPath(), "MyClinicImport", tempDb);
            Directory.CreateDirectory(tempDir);

            try
            {
                progress.Report("جاري فتح النسخة القديمة...");
                if (ext == ".bak") RestoreToTemp(masterConnection, sourcePath, tempDb, tempDir);
                else AttachToTemp(masterConnection, sourcePath, tempDb, tempDir);

                string oldConnection = new SqlConnectionStringBuilder(masterConnection) { InitialCatalog = tempDb }.ConnectionString;
                using var old = new SqlConnection(oldConnection);
                old.Open();

                if (!TableExists(old, "info"))
                    throw new InvalidOperationException("الملف المختار ليس قاعدة بيانات لبرنامج العيادة (لا يوجد جدول المرضى info)");

                progress.Report("جاري أخذ نسخة احتياطية من البيانات الحالية...");
                result.BackupPath = BackupCurrent(appConnection);

                progress.Report("جاري استيراد المرضى والمعالجات والجلسات...");
                var idMap = ImportRows(old, result);

                progress.Report("جاري استيراد المصروفات...");
                ImportExpenses(old, result);

                progress.Report("جاري استيراد الصور...");
                ImportImages(old, "xrayimage", "أخرى", "أشعة_قديمة", idMap, result);
                ImportImages(old, "personal_images", "صورة فوتوغرافية", "صورة_قديمة", idMap, result);

                if (updatePrices)
                {
                    progress.Report("جاري تحديث الأسعار...");
                    UpdatePrices(old, result);
                }

                old.Close();
                SqlConnection.ClearPool(old);
                return result;
            }
            finally
            {
                DropTemp(masterConnection, tempDb);
                try { Directory.Delete(tempDir, true); } catch { }
            }
        }

        private static ClinicContext NewContext() => App.ServiceProvider.GetService<ClinicContext>()!;

        #region القاعدة المؤقتة

        private static string Q(string s) => s.Replace("'", "''");

        private static void RestoreToTemp(string master, string bakPath, string tempDb, string tempDir)
        {
            using var con = new SqlConnection(master);
            con.Open();

            // النسخة قد تحتوي عدة مجموعات: نأخذ الأحدث
            int position = 1;
            using (var cmd = new SqlCommand($"RESTORE HEADERONLY FROM DISK = N'{Q(bakPath)}'", con) { CommandTimeout = 300 })
            using (var r = cmd.ExecuteReader())
                while (r.Read())
                    position = Math.Max(position, Convert.ToInt32(r["Position"]));

            var moves = new List<string>();
            using (var cmd = new SqlCommand($"RESTORE FILELISTONLY FROM DISK = N'{Q(bakPath)}' WITH FILE = {position}", con) { CommandTimeout = 300 })
            using (var r = cmd.ExecuteReader())
            {
                int i = 0;
                while (r.Read())
                {
                    string logical = r["LogicalName"].ToString()!;
                    string type = r["Type"].ToString()!;
                    string file = Path.Combine(tempDir, $"f{i++}{(type == "L" ? ".ldf" : ".mdf")}");
                    moves.Add($"MOVE N'{Q(logical)}' TO N'{Q(file)}'");
                }
            }
            if (moves.Count == 0) throw new InvalidOperationException("ملف النسخة الاحتياطية فارغ أو تالف");

            string sql = $"RESTORE DATABASE [{tempDb}] FROM DISK = N'{Q(bakPath)}' WITH FILE = {position}, {string.Join(", ", moves)}, RECOVERY";
            using var restore = new SqlCommand(sql, con) { CommandTimeout = 600 };
            restore.ExecuteNonQuery();
        }

        private static void AttachToTemp(string master, string mdfPath, string tempDb, string tempDir)
        {
            // نعمل على نسخة: الملف الأصلي لا يُمس (والإرفاق قد يرقّي إصداره فلا يفتحه البرنامج القديم)
            string mdf = Path.Combine(tempDir, "old.mdf");
            File.Copy(mdfPath, mdf, true);

            string? ldfSource = new[]
            {
                Path.Combine(Path.GetDirectoryName(mdfPath)!, Path.GetFileNameWithoutExtension(mdfPath) + "_log.ldf"),
                Path.ChangeExtension(mdfPath, ".ldf")
            }.FirstOrDefault(File.Exists);

            using var con = new SqlConnection(master);
            con.Open();
            if (ldfSource != null)
            {
                string ldf = Path.Combine(tempDir, "old_log.ldf");
                File.Copy(ldfSource, ldf, true);
                try
                {
                    Exec(con, $"CREATE DATABASE [{tempDb}] ON (FILENAME = N'{Q(mdf)}'), (FILENAME = N'{Q(ldf)}') FOR ATTACH");
                    return;
                }
                catch (SqlException)
                {
                    // ملف السجل لا يطابق: نعيد بناءه
                    try { File.Delete(ldf); } catch { }
                }
            }
            Exec(con, $"CREATE DATABASE [{tempDb}] ON (FILENAME = N'{Q(mdf)}') FOR ATTACH_REBUILD_LOG");
        }

        private static void DropTemp(string master, string tempDb)
        {
            try
            {
                SqlConnection.ClearAllPools();
                using var con = new SqlConnection(master);
                con.Open();
                Exec(con, $"IF DB_ID(N'{tempDb}') IS NOT NULL BEGIN " +
                           $"ALTER DATABASE [{tempDb}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{tempDb}]; END");
            }
            catch { /* تنظيف فقط */ }
        }

        private static void Exec(SqlConnection con, string sql)
        {
            using var cmd = new SqlCommand(sql, con) { CommandTimeout = 600 };
            cmd.ExecuteNonQuery();
        }

        #endregion

        #region نسخة احتياطية من القاعدة الحالية

        private static string BackupCurrent(string appConnection)
        {
            string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Clinic Backups", "Before Import");
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, $"before_import_{DateTime.Now:yyyy-MM-dd_HH-mm-ss}.bak");

            using var con = new SqlConnection(appConnection);
            con.Open();
            string dbName;
            using (var cmd = new SqlCommand("SELECT DB_NAME()", con))
                dbName = (string)cmd.ExecuteScalar();

            Exec(con, $"BACKUP DATABASE [{dbName.Replace("]", "]]")}] TO DISK = N'{Q(path)}' WITH INIT, COPY_ONLY, NAME = N'Before legacy import'");

            if (!File.Exists(path) || new FileInfo(path).Length == 0)
                throw new InvalidOperationException("تعذر إنشاء نسخة احتياطية من البيانات الحالية، لم يتم الاستيراد");
            return path;
        }

        #endregion

        #region المرضى والمعالجات والجلسات

        private static bool TableExists(SqlConnection con, string table)
        {
            using var cmd = new SqlCommand("SELECT OBJECT_ID(@t, N'U')", con);
            cmd.Parameters.AddWithValue("@t", "dbo." + table);
            return cmd.ExecuteScalar() is not DBNull and not null;
        }

        private static DataTable Read(SqlConnection con, string table)
        {
            var t = new DataTable();
            if (!TableExists(con, table)) return t;
            using var a = new SqlDataAdapter($"SELECT * FROM dbo.[{table}]", con);
            a.SelectCommand.CommandTimeout = 600;
            a.Fill(t);
            return t;
        }

        private static string? Str(DataRow r, string col)
        {
            if (!r.Table.Columns.Contains(col) || r[col] is DBNull) return null;
            string s = Convert.ToString(r[col])!.Trim();
            return s.Length == 0 ? null : s;
        }

        private static int? Int(DataRow r, string col)
        {
            if (!r.Table.Columns.Contains(col) || r[col] is DBNull) return null;
            try { return Convert.ToInt32(r[col]); } catch { return null; }
        }

        private static decimal? Dec(DataRow r, string col)
        {
            if (!r.Table.Columns.Contains(col) || r[col] is DBNull) return null;
            try { return Convert.ToDecimal(r[col]); } catch { return null; }
        }

        private static string Clip(string? s, int max) => s == null ? null! : (s.Length <= max ? s : s[..max]);

        private static readonly Regex Spaces = new(@"\s+", RegexOptions.Compiled);
        private static string Norm(string? s) => Spaces.Replace(s ?? "", " ").Trim();

        private static string PatientKey(string? f, string? m, string? l, string? mobile) =>
            $"{Norm(f)}|{Norm(m)}|{Norm(l)}|{Norm(mobile)}";

        /// <summary>البرنامج القديم يحفظ المعالجات "اسم , اسم , " والحالي "اسم + اسم"</summary>
        private static List<string> SplitNames(string? text) =>
            (text ?? "").Split(new[] { ',', '،', '+' }, StringSplitOptions.RemoveEmptyEntries)
                        .Select(Norm).Where(n => n.Length > 0).ToList();

        private static Dictionary<string, string> CatalogCodes(ClinicContext ctx)
        {
            var map = new Dictionary<string, string>();
            var con = ctx.Database.GetDbConnection();
            bool wasOpen = con.State == ConnectionState.Open;
            if (!wasOpen) con.Open();
            try
            {
                foreach (string t in CatalogTables)
                {
                    try
                    {
                        using var cmd = con.CreateCommand();
                        cmd.CommandText = $"IF OBJECT_ID(N'dbo.{t}', N'U') IS NOT NULL SELECT name, TreatmentCode FROM dbo.{t}";
                        using var r = cmd.ExecuteReader();
                        while (r.Read())
                        {
                            string name = Norm(r.IsDBNull(0) ? "" : r.GetString(0));
                            string code = r.IsDBNull(1) ? "" : r.GetString(1).Trim();
                            if (name.Length > 0 && code.Length > 0) map.TryAdd(name, code);
                        }
                    }
                    catch { /* جدول بلا عمود TreatmentCode */ }
                }
            }
            finally
            {
                if (!wasOpen) con.Close();
            }
            return map;
        }

        private static Dictionary<int, int> ImportRows(SqlConnection old, LegacyImportResult result)
        {
            var patients = Read(old, "info");
            var treatments = Read(old, "Treatment");
            var sessions = Read(old, "current_treat");

            using var ctx = NewContext();
            var codes = CatalogCodes(ctx);
            var existing = ctx.Infos.AsNoTracking()
                .Select(i => new { i.Fname, i.Midname, i.Lastname, i.Mobile })
                .AsEnumerable()
                .Select(i => PatientKey(i.Fname, i.Midname, i.Lastname, i.Mobile))
                .ToHashSet();

            using var tx = ctx.Database.BeginTransaction();

            var added = new List<(int oldId, Info entity)>();
            foreach (DataRow r in patients.Rows)
            {
                int? oldId = Int(r, "id");
                if (oldId == null) continue;
                string? f = Str(r, "fname"), m = Str(r, "midname"), l = Str(r, "lastname"), mobile = Str(r, "mobile");
                if (f == null && m == null && l == null) continue;
                if (!existing.Add(PatientKey(f, m, l, mobile)))
                {
                    result.PatientsSkipped++;
                    continue;
                }

                // next_visit كان رقماً في البرنامج القديم: يُنقل فقط إن كان تاريخاً صحيحاً
                string? nextVisit = Str(r, "next_visit");
                nextVisit = NextVisitHelper.TryParse(nextVisit, out var nv) ? NextVisitHelper.Format(nv) : null;

                var info = new Info
                {
                    Fname = Clip(f, 30),
                    Midname = Clip(m, 30),
                    Lastname = Clip(l, 30),
                    Age = Int(r, "age"),
                    Mobile = Clip(mobile, 30),
                    Linephone = Clip(Str(r, "linephone"), 30),
                    Address = Str(r, "address"),
                    HealthSt = Str(r, "health_st"),
                    VisitDate = Clip(Str(r, "visit_date"), 30),
                    NextVisit = nextVisit,
                    Gender = Clip(Str(r, "gender"), 10),
                    Cycle = Math.Max(Int(r, "cycle") ?? 1, 1)
                };
                ctx.Infos.Add(info);
                added.Add((oldId.Value, info));
            }
            ctx.SaveChanges();
            var idMap = added.ToDictionary(a => a.oldId, a => a.entity.Id);
            result.PatientsImported = added.Count;

            foreach (DataRow r in treatments.Rows)
            {
                if (Int(r, "pid") is not int oldPid || !idMap.TryGetValue(oldPid, out int pid)) continue;

                var names = SplitNames(Str(r, "Treatment"));
                string? code = Str(r, "TreatmentCode");
                if (code == null)
                {
                    var derived = names.Select(n => codes.TryGetValue(n, out var c) ? c : null)
                                       .Where(c => c != null).Distinct().ToList();
                    code = derived.Count > 0 ? string.Join(".", derived) : null;
                }

                ctx.Treatments.Add(new Treatment
                {
                    Pid = pid,
                    Tooth = Clip(Str(r, "tooth"), 10),
                    Price = Dec(r, "price"),
                    Treatment1 = names.Count > 0 ? string.Join(" + ", names) : Str(r, "Treatment"),
                    TreatmentCode = Clip(code, 200),
                    TreatDate = Clip(Str(r, "treat_date"), 50),
                    Cycle = Math.Max(Int(r, "cycle") ?? 1, 1)
                });
                result.Treatments++;
            }

            foreach (DataRow r in sessions.Rows)
            {
                if (Int(r, "pid") is not int oldPid || !idMap.TryGetValue(oldPid, out int pid)) continue;

                string? nextVisit = Str(r, "next_visit");
                nextVisit = NextVisitHelper.TryParse(nextVisit, out var nv) ? NextVisitHelper.Format(nv) : null;

                ctx.CurrentTreats.Add(new CurrentTreat
                {
                    Pid = pid,
                    TreatDate = Clip(Str(r, "treat_date"), 50),
                    ToothNumber = Int(r, "tooth_number"),
                    CurrentTreat1 = Str(r, "current_treat"),
                    PaidAmount = Int(r, "paid_amount"),
                    Cycle = Math.Max(Int(r, "cycle") ?? 1, 1),
                    NextVisit = nextVisit
                });
                result.Sessions++;
            }

            ctx.SaveChanges();
            tx.Commit();
            return idMap;
        }

        /// <summary>
        /// مصروف المواد (n_masrof_mat) ومصروفات المخبر (n_masrofat_makh) من البرنامج القديم إلى جدول expenses.
        /// المصروف الموجود مسبقاً بنفس التاريخ والفئة والبيان والمبلغ يُتجاوز، فإعادة الاستيراد لا تكرره.
        /// </summary>
        private static void ImportExpenses(SqlConnection old, LegacyImportResult result)
        {
            var sources = new[]
            {
                (Table: "n_masrof_mat", TextColumn: "mat", Category: ExpenseSchemaHelper.Materials),
                (Table: "n_masrofat_makh", TextColumn: "job", Category: ExpenseSchemaHelper.Lab),
            };

            using var ctx = NewContext();
            ExpenseSchemaHelper.EnsureExpensesTable(ctx);

            static string Key(string date, string category, string? description, decimal amount) =>
                $"{date}|{category}|{description}|{amount:0.##}";

            var existing = ctx.Expenses.AsNoTracking()
                .Select(x => new { x.ExpenseDate, x.Category, x.Description, x.Amount })
                .AsEnumerable()
                .Select(x => Key(x.ExpenseDate.Trim(), x.Category, x.Description, x.Amount))
                .ToHashSet();

            foreach (var source in sources)
            {
                foreach (DataRow r in Read(old, source.Table).Rows)
                {
                    decimal amount = Dec(r, "price") ?? 0;
                    if (amount == 0) continue;

                    string date = Clip(Str(r, "date") ?? "", 20);
                    string? description = Clip(Str(r, source.TextColumn), 300);
                    if (!existing.Add(Key(date, source.Category, description, amount)))
                    {
                        result.ExpensesSkipped++;
                        continue;
                    }

                    ctx.Expenses.Add(new Expense
                    {
                        ExpenseDate = date,
                        Category = source.Category,
                        Description = description,
                        Amount = amount
                    });
                    result.ExpensesImported++;
                }
            }

            ctx.SaveChanges();
        }

        #endregion

        #region الصور

        private static void ImportImages(SqlConnection old, string table, string fileType, string namePrefix,
                                         Dictionary<int, int> idMap, LegacyImportResult result)
        {
            if (idMap.Count == 0 || !TableExists(old, table)) return;

            string tmp = Path.Combine(Path.GetTempPath(), "MyClinicImport", "img_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            try
            {
                // قراءة متتابعة: الصور قد تكون كبيرة فلا تُحمَّل كلها في الذاكرة
                using var cmd = new SqlCommand($"SELECT id, pid, images FROM dbo.[{table}] WHERE images IS NOT NULL", old) { CommandTimeout = 600 };
                using var r = cmd.ExecuteReader(CommandBehavior.SequentialAccess);
                while (r.Read())
                {
                    int id = r.GetInt32(0);
                    int oldPid = r.GetInt32(1);
                    byte[] bytes = (byte[])r[2];
                    if (!idMap.TryGetValue(oldPid, out int pid) || bytes.Length == 0) continue;

                    try
                    {
                        string file = Path.Combine(tmp, $"{namePrefix}_{id}{GuessExtension(bytes)}");
                        File.WriteAllBytes(file, bytes);
                        new PatientFilesManager(pid).AddFile(file, fileType);
                        File.Delete(file);
                        result.Images++;
                    }
                    catch
                    {
                        result.ImageFailures++;
                    }
                }
            }
            finally
            {
                try { Directory.Delete(tmp, true); } catch { }
            }
        }

        private static string GuessExtension(byte[] b)
        {
            if (b.Length > 3 && b[0] == 0xFF && b[1] == 0xD8) return ".jpg";
            if (b.Length > 8 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47) return ".png";
            if (b.Length > 2 && b[0] == 0x42 && b[1] == 0x4D) return ".bmp";
            if (b.Length > 4 && b[0] == 0x47 && b[1] == 0x49 && b[2] == 0x46) return ".gif";
            if (b.Length > 4 && ((b[0] == 0x49 && b[1] == 0x49) || (b[0] == 0x4D && b[1] == 0x4D))) return ".tif";
            if (b.Length > 132 && b[128] == 'D' && b[129] == 'I' && b[130] == 'C' && b[131] == 'M') return ".dcm";
            return ".jpg";
        }

        #endregion

        #region الأسعار

        /// <summary>يحدّث سعر المعالجة في القوائم الحالية إن وُجد اسمها مطابقاً تماماً؛ لا يضيف معالجات جديدة</summary>
        private static void UpdatePrices(SqlConnection old, LegacyImportResult result)
        {
            var oldPrices = new Dictionary<string, int>();
            foreach (string t in CatalogTables.Take(5))
                foreach (DataRow r in Read(old, t).Rows)
                {
                    string name = Norm(Str(r, "name"));
                    if (name.Length > 0 && Int(r, "price") is int p && p > 0) oldPrices[name] = p;
                }
            if (oldPrices.Count == 0) return;

            using var ctx = NewContext();
            var con = (SqlConnection)ctx.Database.GetDbConnection();
            con.Open();
            using var tx = con.BeginTransaction();
            foreach (var (name, price) in oldPrices)
            {
                int updated = 0;
                foreach (string t in CatalogTables)
                {
                    using var cmd = new SqlCommand(
                        $"IF OBJECT_ID(N'dbo.{t}', N'U') IS NOT NULL " +
                        $"UPDATE dbo.{t} SET price = @p WHERE LTRIM(RTRIM(name)) = @n", con, tx);
                    cmd.Parameters.AddWithValue("@p", price);
                    cmd.Parameters.AddWithValue("@n", name);
                    updated += Math.Max(cmd.ExecuteNonQuery(), 0);
                }
                if (updated > 0) result.PricesUpdated++;
                else result.UnmatchedPrices.Add(name);
            }
            tx.Commit();
        }

        #endregion
    }
}
