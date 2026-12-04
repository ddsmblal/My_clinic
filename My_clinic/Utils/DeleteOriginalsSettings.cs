using System;
using System.IO;

namespace My_clinic.Utils
{
    /// <summary>
    /// ماذا نفعل بالصورة الأصلية بعد سحبها وإفلاتها في صفحة المريض:
    /// null = نسأل في كل مرة، Delete = تُحذف دائماً، Keep = تبقى دائماً.
    /// يُحفظ في C:\ProgramData\MyClinic\delete_originals.txt
    /// (الضغط على Shift أثناء الإفلات يُظهر السؤال مرة أخرى)
    /// </summary>
    public static class DeleteOriginalsSettings
    {
        public enum Choice { Delete, Keep }

        private static string SettingsFile => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "MyClinic", "delete_originals.txt");

        public static Choice? Remembered
        {
            get
            {
                try
                {
                    if (File.Exists(SettingsFile) && Enum.TryParse(File.ReadAllText(SettingsFile).Trim(), true, out Choice c))
                        return c;
                }
                catch { }
                return null;
            }
            set
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(SettingsFile)!);
                    if (value == null) File.Delete(SettingsFile);
                    else File.WriteAllText(SettingsFile, value.Value.ToString());
                }
                catch { }
            }
        }

        /// <summary>
        /// هل يمكن حذف الملف من مكانه؟ لا: إن كان على قرص CD/DVD، أو للقراءة فقط
        /// </summary>
        public static bool CanDelete(string path)
        {
            try
            {
                string? root = Path.GetPathRoot(Path.GetFullPath(path));
                if (!string.IsNullOrEmpty(root) && !root.StartsWith(@"\\"))
                {
                    var drive = new DriveInfo(root);
                    if (drive.DriveType == DriveType.CDRom) return false;
                }
                if (new FileInfo(path).Attributes.HasFlag(FileAttributes.ReadOnly)) return false;
                return true;
            }
            catch
            {
                return false;
            }
        }
    }
}
