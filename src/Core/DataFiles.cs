using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace FloatingBall.Core
{
    /// <summary>
    /// 所有数据文件都放在 exe 同目录，整个文件夹拷走即可连同设置与数据一起迁移：
    ///   appsettings.json      外观与开关设置
    ///   customtargets.json    自定义目标（唯一数据源，删除即删干净）
    ///   holidays\yyyy.json    各年节假日安排（holiday-cn 格式，可自动更新或手动替换）
    /// BaseDirectory 在 mscorlib，Core 层无需依赖 WinForms，也不受快捷方式「起始位置」影响。
    /// </summary>
    public static class DataFiles
    {
        public static string BaseDirectory
        {
            get { return AppDomain.CurrentDomain.BaseDirectory; }
        }

        public static string SettingsPath
        {
            get { return Path.Combine(BaseDirectory, "appsettings.json"); }
        }

        public static string CustomTargetsPath
        {
            get { return Path.Combine(BaseDirectory, "customtargets.json"); }
        }

        public static string HolidayDirectory
        {
            get { return Path.Combine(BaseDirectory, "holidays"); }
        }

        public static string HolidayFilePath(int year)
        {
            return Path.Combine(HolidayDirectory,
                year.ToString(CultureInfo.InvariantCulture) + ".json");
        }

        /// <summary>
        /// 先写临时文件再替换，写到一半中断也不会留下半截文件。UTF-8 不带 BOM。
        /// </summary>
        public static void WriteAllTextAtomic(string path, string text)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }
            string temp = path + ".tmp";
            File.WriteAllText(temp, text, new UTF8Encoding(false));
            if (File.Exists(path))
            {
                try
                {
                    File.Replace(temp, path, null);
                    return;
                }
                catch (Exception)
                {
                    // 个别文件系统不支持 Replace，退回「删旧再改名」。
                }
                File.Delete(path);
            }
            File.Move(temp, path);
        }
    }
}
