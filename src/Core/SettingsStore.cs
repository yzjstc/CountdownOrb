using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace FloatingBall.Core
{
    /// <summary>
    /// 外观与开关设置：exe 同目录的 appsettings.json。自定义目标与节假日数据不在这里，各有独立文件。
    /// 兼容旧版：
    ///   1) 新文件不存在而 %AppData%\FloatingBall\config.json 存在时，读一次并迁移到新路径；
    ///   2) 旧版把自定义目标写在本文件的 customTargets（更早是 customDate/customAlias）里，
    ///      读取时收进 LegacyCustomTargets，由编排层一次性迁到 customtargets.json；
    ///      之后保存不再写这些字段。
    /// 读取失败或缺字段一律回退默认值，不阻断启动。
    /// </summary>
    public sealed class SettingsStore
    {
        private readonly string _path;
        private readonly string _legacyPath;
        private List<CustomTarget> _legacyTargets;

        public SettingsStore()
        {
            _path = DataFiles.SettingsPath;
            string root = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            _legacyPath = Path.Combine(Path.Combine(root, "FloatingBall"), "config.json");
            _legacyTargets = new List<CustomTarget>();
        }

        public string FilePath
        {
            get { return _path; }
        }

        /// <summary>最近一次 Load 从旧字段里读到的自定义目标；没有则为空列表。</summary>
        public List<CustomTarget> LegacyCustomTargets
        {
            get { return _legacyTargets; }
        }

        public AppSettings Load()
        {
            _legacyTargets = new List<CustomTarget>();
            try
            {
                string text;
                bool fromLegacy = false;
                if (File.Exists(_path))
                {
                    text = File.ReadAllText(_path, Encoding.UTF8);
                }
                else if (File.Exists(_legacyPath))
                {
                    text = File.ReadAllText(_legacyPath, Encoding.UTF8);
                    fromLegacy = true;
                }
                else
                {
                    return AppSettings.CreateDefault();
                }

                JsonObject root = Json.Parse(text) as JsonObject;
                if (root == null)
                {
                    return AppSettings.CreateDefault();
                }

                AppSettings s = AppSettings.CreateDefault();
                s.IdleOpacity = root.GetNumber("idleOpacity", s.IdleOpacity);
                s.ActiveOpacity = root.GetNumber("activeOpacity", s.ActiveOpacity);
                s.WindowX = (int)root.GetNumber("windowX", s.WindowX);
                s.WindowY = (int)root.GetNumber("windowY", s.WindowY);
                s.BallDiameter = (int)root.GetNumber("ballDiameter", s.BallDiameter);
                s.TopMost = root.GetBool("topMost", s.TopMost);
                s.ShowCustomDates = root.GetBool("showCustomDates", s.ShowCustomDates);
                s.EdgeHide = root.GetBool("edgeHide", s.EdgeHide);
                s.WidgetEnabled = root.GetBool("widgetEnabled", s.WidgetEnabled);
                s.WidgetOpacity = root.GetNumber("widgetOpacity", s.WidgetOpacity);
                s.WidgetActiveOpacity = root.GetNumber("widgetActiveOpacity", s.WidgetActiveOpacity);
                s.WidgetTopMost = root.GetBool("widgetTopMost", s.WidgetTopMost);
                s.WidgetX = (int)root.GetNumber("widgetX", s.WidgetX);
                s.WidgetY = (int)root.GetNumber("widgetY", s.WidgetY);
                s.HasWidgetPosition = root.GetBool("hasWidgetPosition", s.HasWidgetPosition);
                s.HasSavedPosition = root.GetBool("hasSavedPosition", s.HasSavedPosition);
                s.HolidayUrlTemplate = root.GetString("holidayUrlTemplate", s.HolidayUrlTemplate);
                s.ThemeMode = ParseThemeMode(root.GetString("theme", "system"));
                s.Accent = root.GetString("accent", s.Accent);
                s.BallStyle = root.GetString("ballStyle", "accent") == "neutral" ? BallStyle.Neutral : BallStyle.Accent;

                JsonObject enabled = root.GetObject("holidayEnabled");
                if (enabled != null)
                {
                    foreach (KeyValuePair<string, object> item in enabled.Items)
                    {
                        if (item.Value is bool)
                        {
                            s.HolidayEnabled[item.Key] = (bool)item.Value;
                        }
                    }
                }

                _legacyTargets = ReadLegacyTargets(root);

                AppSettings loaded = Normalize(s);
                if (fromLegacy)
                {
                    // 迁移一次：把旧值写到 exe 同目录，下次启动就只认 appsettings.json。
                    Save(loaded);
                }
                return loaded;
            }
            catch (Exception)
            {
                return AppSettings.CreateDefault();
            }
        }

        /// <summary>
        /// 有 customTargets 键就以它为准（哪怕是空数组，代表用户已经删光），
        /// 只有完全没有这个键的更老版本才看 customDate/customAlias。
        /// </summary>
        private static List<CustomTarget> ReadLegacyTargets(JsonObject root)
        {
            if (root.Contains("customTargets"))
            {
                return CustomTargetStore.FromJsonArray(root.GetArray("customTargets"));
            }
            List<CustomTarget> list = new List<CustomTarget>();
            CustomTarget single = new CustomTarget();
            single.DateText = root.GetString("customDate", "").Trim();
            single.Alias = root.GetString("customAlias", "").Trim();
            if (single.GetDate().HasValue)
            {
                list.Add(single);
            }
            return list;
        }

        public bool Save(AppSettings settings)
        {
            try
            {
                JsonObject root = new JsonObject();
                root.Set("idleOpacity", Math.Round(settings.IdleOpacity, 3));
                root.Set("activeOpacity", Math.Round(settings.ActiveOpacity, 3));
                root.Set("topMost", settings.TopMost);
                root.Set("showCustomDates", settings.ShowCustomDates);
                root.Set("edgeHide", settings.EdgeHide);
                root.Set("widgetEnabled", settings.WidgetEnabled);
                root.Set("widgetOpacity", Math.Round(settings.WidgetOpacity, 3));
                root.Set("widgetActiveOpacity", Math.Round(settings.WidgetActiveOpacity, 3));
                root.Set("widgetTopMost", settings.WidgetTopMost);
                root.Set("hasWidgetPosition", settings.HasWidgetPosition);
                root.Set("widgetX", (double)settings.WidgetX);
                root.Set("widgetY", (double)settings.WidgetY);
                root.Set("hasSavedPosition", settings.HasSavedPosition);
                root.Set("windowX", (double)settings.WindowX);
                root.Set("windowY", (double)settings.WindowY);
                root.Set("ballDiameter", (double)settings.BallDiameter);
                root.Set("holidayUrlTemplate", settings.HolidayUrlTemplate ??
                    AppSettings.DefaultHolidayUrlTemplate);
                root.Set("theme", ThemeModeText(settings.ThemeMode));
                root.Set("accent", string.IsNullOrEmpty(settings.Accent) ? AppSettings.DefaultAccent : settings.Accent);
                root.Set("ballStyle", settings.BallStyle == BallStyle.Neutral ? "neutral" : "accent");

                JsonObject enabled = new JsonObject();
                foreach (string key in HolidayKeys.Known)
                {
                    enabled.Set(key, settings.IsHolidayEnabled(key));
                }
                if (settings.HolidayEnabled != null)
                {
                    foreach (KeyValuePair<string, bool> item in settings.HolidayEnabled)
                    {
                        enabled.Set(item.Key, item.Value);
                    }
                }
                root.Set("holidayEnabled", enabled);

                DataFiles.WriteAllTextAtomic(_path, Json.Serialize(root));
                return true;
            }
            catch (Exception)
            {
                // 配置写入失败不影响程序运行与退出。
                return false;
            }
        }

        private static ThemeMode ParseThemeMode(string text)
        {
            switch (text)
            {
                case "light": return ThemeMode.Light;
                case "dark": return ThemeMode.Dark;
                default: return ThemeMode.System;
            }
        }

        private static string ThemeModeText(ThemeMode mode)
        {
            switch (mode)
            {
                case ThemeMode.Light: return "light";
                case ThemeMode.Dark: return "dark";
                default: return "system";
            }
        }

        private static AppSettings Normalize(AppSettings s)
        {
            if (string.IsNullOrEmpty(s.Accent))
            {
                s.Accent = AppSettings.DefaultAccent;
            }
            if (s.IdleOpacity < 0.1 || s.IdleOpacity > 1.0)
            {
                s.IdleOpacity = 0.30;
            }
            if (s.ActiveOpacity < 0.1 || s.ActiveOpacity > 1.0)
            {
                s.ActiveOpacity = 0.70;
            }
            if (s.WidgetOpacity < 0.1 || s.WidgetOpacity > 1.0)
            {
                s.WidgetOpacity = 0.90;
            }
            if (s.WidgetActiveOpacity < 0.1 || s.WidgetActiveOpacity > 1.0)
            {
                s.WidgetActiveOpacity = 1.0;
            }
            if (s.BallDiameter < AppSettings.MinDiameter ||
                s.BallDiameter > AppSettings.MaxDiameter)
            {
                s.BallDiameter = AppSettings.DefaultDiameter;
            }
            if (string.IsNullOrEmpty(s.HolidayUrlTemplate) ||
                s.HolidayUrlTemplate.IndexOf("{year}", StringComparison.Ordinal) < 0)
            {
                s.HolidayUrlTemplate = AppSettings.DefaultHolidayUrlTemplate;
            }
            if (s.HolidayEnabled == null)
            {
                s.HolidayEnabled = AppSettings.CreateDefault().HolidayEnabled;
            }
            return s;
        }
    }
}
