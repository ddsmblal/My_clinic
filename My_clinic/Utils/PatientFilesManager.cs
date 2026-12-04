using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using My_clinic.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace My_clinic.Utils
{
    /// <summary>
    /// صور الأشعة (وملفات المريض): نسخ الملف إلى مجلد المريض وتسجيله في جدول PatientFiles.
    /// - المجلد الجذر: PatientsFiles بجانب البرنامج إن كان قابلاً للكتابة، وإلا
    ///   C:\ProgramData\MyClinic\PatientsFiles (التثبيت في Program Files للقراءة فقط).
    /// - المسار يُحسب من اسم الملف عند العرض، فلا تضيع الملفات إذا نُقل البرنامج.
    /// - سياق قاعدة بيانات جديد لكل عملية (نمط المشروع: لا سياق طويل العمر).
    /// </summary>
    public class PatientFilesManager
    {
        public static readonly string[] XrayTypes =
        {
            "صورة ذروية",
            "صورة مجنحة",
            "بانوراما",
            "سيفالومترية",
            "CBCT",
            "صورة فوتوغرافية",
            "أخرى"
        };

        public static readonly string[] ImageExtensions =
            { ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".tif", ".tiff" };

        /// <summary>الامتدادات المقبولة عند الإضافة: صور + DICOM (يُفتح بالبرنامج الافتراضي)</summary>
        /// (.iosb = صورة السنسور المضغوطة: تُحوَّل إلى PNG قبل الإضافة)
        public static readonly string[] AcceptedExtensions = ImageExtensions.Concat(new[] { ".iosb", ".dcm", ".pdf" }).ToArray();

        private readonly int patientId;

        public PatientFilesManager(int patientId)
        {
            this.patientId = patientId;
        }

        #region مكان الحفظ

        private static string? _root;

        private static string AppFolderRoot => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "PatientsFiles");

        private static string ProgramDataRoot => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "MyClinic", "PatientsFiles");

        /// <summary>المجلد الجذر القابل للكتابة (يُحدد مرة واحدة)</summary>
        public static string StorageRoot => _root ??= IsWritable(AppFolderRoot) ? AppFolderRoot : ProgramDataRoot;

        private static bool IsWritable(string dir)
        {
            try
            {
                Directory.CreateDirectory(dir);
                string test = Path.Combine(dir, $".write_test_{Guid.NewGuid():N}");
                File.WriteAllText(test, "");
                File.Delete(test);
                return true;
            }
            catch
            {
                return false;
            }
        }

        public string GetPatientFolderPath()
        {
            string dir = Path.Combine(StorageRoot, patientId.ToString());
            Directory.CreateDirectory(dir);
            return dir;
        }

        /// <summary>
        /// المسار الفعلي للملف: المسار المسجل إن وُجد، وإلا اسم الملف داخل مجلد المريض
        /// (في الجذر الحالي أو بجانب البرنامج أو في ProgramData) — للملفات المسجلة بمسار قديم
        /// </summary>
        public static string ResolvePath(PatientFile file)
        {
            if (!string.IsNullOrEmpty(file.FilePath) && File.Exists(file.FilePath))
                return file.FilePath;
            if (!string.IsNullOrEmpty(file.FileName))
            {
                foreach (string root in new[] { StorageRoot, AppFolderRoot, ProgramDataRoot }.Distinct())
                {
                    string candidate = Path.Combine(root, file.Pid.ToString(), file.FileName);
                    if (File.Exists(candidate)) return candidate;
                }
            }
            return file.FilePath ?? "";
        }

        /// <summary>صورة تُعرض داخل البرنامج (المعرض والعارض): الصيغ المعروفة و DICOM</summary>
        public static bool IsImage(string? path) =>
            ImageExtensions.Contains(Path.GetExtension(path ?? "").ToLowerInvariant()) || DicomReader.IsDicomPath(path);

        #endregion

        #region عمود السن (يُضاف تلقائياً)

        private static bool _schemaChecked;

        /// <summary>
        /// عمود Tooth لربط صورة الأشعة بسن؛ يُضاف لقاعدة البيانات إن لم يكن موجوداً
        /// </summary>
        public static void EnsureSchema(ClinicContext context)
        {
            if (_schemaChecked) return;
            context.Database.ExecuteSqlRaw(
                "IF COL_LENGTH(N'dbo.PatientFiles', N'Tooth') IS NULL " +
                "ALTER TABLE dbo.PatientFiles ADD Tooth NVARCHAR(20) NULL;");
            _schemaChecked = true;
        }

        /// <summary>بعد استعادة نسخة احتياطية قديمة قد يختفي العمود: نعيد الفحص</summary>
        public static void ResetSchemaCheck() => _schemaChecked = false;

        private static ClinicContext NewContext()
        {
            var context = App.ServiceProvider.GetService<ClinicContext>()!;
            try
            {
                EnsureSchema(context);
            }
            catch
            {
                _schemaChecked = false;
                throw;
            }
            return context;
        }

        #endregion

        public List<PatientFile> GetAllFiles()
        {
            using var context = NewContext();
            return context.PatientFiles
                .Where(f => f.Pid == patientId)
                .OrderByDescending(f => f.UploadDate)
                .ThenByDescending(f => f.Id)
                .ToList();
        }

        /// <summary>عدد صور الأشعة لكل سن (لتلميح خريطة الأسنان)</summary>
        public Dictionary<int, int> CountByTooth()
        {
            using var context = NewContext();
            return context.PatientFiles
                .Where(f => f.Pid == patientId && f.Tooth != null)
                .Select(f => f.Tooth!)
                .ToList()
                .SelectMany(t => t.Split(new[] { ',', '،', ' ' }, StringSplitOptions.RemoveEmptyEntries))
                .Select(t => int.TryParse(t, out int n) ? n : 0)
                .Where(n => n > 0)
                .GroupBy(n => n)
                .ToDictionary(g => g.Key, g => g.Count());
        }

        /// <summary>
        /// نسخ الملف إلى مجلد المريض باسم غير مكرر وتسجيله. لا يستبدل ملفاً موجوداً أبداً.
        /// </summary>
        public PatientFile AddFile(string sourcePath, string fileType, string? tooth = null)
        {
            string folder = GetPatientFolderPath();
            string destPath = UniquePath(folder, Path.GetFileName(sourcePath));
            File.Copy(sourcePath, destPath, overwrite: false);

            try
            {
                using var context = NewContext();
                var patientFile = new PatientFile
                {
                    Pid = patientId,
                    FileName = Path.GetFileName(destPath),
                    FilePath = destPath,
                    FileType = fileType,
                    Tooth = string.IsNullOrWhiteSpace(tooth) ? null : tooth.Trim(),
                    UploadDate = DateTime.Now
                };
                context.PatientFiles.Add(patientFile);
                context.SaveChanges();
                return patientFile;
            }
            catch
            {
                // فشل التسجيل: لا نترك نسخة يتيمة في المجلد
                try { File.Delete(destPath); } catch { }
                throw;
            }
        }

        public void DeleteFile(int fileId)
        {
            using var context = NewContext();
            var file = context.PatientFiles.FirstOrDefault(f => f.Id == fileId && f.Pid == patientId);
            if (file == null) return;

            string path = ResolvePath(file);
            if (File.Exists(path)) File.Delete(path);
            context.PatientFiles.Remove(file);
            context.SaveChanges();
        }

        /// <summary>
        /// تعديل بيانات الملف: الاسم (يُحافظ على الامتداد ولا يتكرر) والنوع والسن
        /// </summary>
        public void UpdateFile(int fileId, string newName, string fileType, string? tooth)
        {
            using var context = NewContext();
            var file = context.PatientFiles.FirstOrDefault(f => f.Id == fileId && f.Pid == patientId);
            if (file == null) return;

            string currentPath = ResolvePath(file);
            string ext = Path.GetExtension(currentPath);
            string cleanName = string.Concat(newName.Trim().Split(Path.GetInvalidFileNameChars()));
            if (cleanName.Length > 0 && !cleanName.EndsWith(ext, StringComparison.OrdinalIgnoreCase))
                cleanName += ext;

            if (cleanName.Length > 0 && !cleanName.Equals(Path.GetFileName(currentPath), StringComparison.OrdinalIgnoreCase)
                && File.Exists(currentPath))
            {
                string newPath = UniquePath(Path.GetDirectoryName(currentPath)!, cleanName);
                File.Move(currentPath, newPath);
                file.FileName = Path.GetFileName(newPath);
                file.FilePath = newPath;
            }

            file.FileType = fileType;
            file.Tooth = string.IsNullOrWhiteSpace(tooth) ? null : tooth.Trim();
            context.SaveChanges();
        }

        /// <summary>اسم غير مكرر: صورة.jpg → صورة (2).jpg</summary>
        private static string UniquePath(string folder, string fileName)
        {
            string name = Path.GetFileNameWithoutExtension(fileName), ext = Path.GetExtension(fileName);
            string path = Path.Combine(folder, fileName);
            for (int i = 2; File.Exists(path); i++)
                path = Path.Combine(folder, $"{name} ({i}){ext}");
            return path;
        }
    }
}
