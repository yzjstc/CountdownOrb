using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace FloatingBall.Core
{
    /// <summary>
    /// 自定义目标的唯一数据源：exe 同目录的 customtargets.json。
    /// 设置窗确定后整份覆盖写入，删除就是从文件里去掉，没有任何其他地方残留副本，
    /// 因此重启后读到的列表与关闭前完全一致（包括空列表）。
    ///   { "targets": [ { "alias": "…", "date": "2027-01-15", "calendar": "lunar", "repeat": "yearly" } ] }
    /// date 是在日历上选中的公历日期；calendar = solar / lunar；repeat = once / yearly。
    /// </summary>
    public sealed class CustomTargetStore
    {
        private readonly string _path;

        public CustomTargetStore()
        {
            _path = DataFiles.CustomTargetsPath;
        }

        public bool Exists
        {
            get { return File.Exists(_path); }
        }

        public List<CustomTarget> Load()
        {
            List<CustomTarget> list = new List<CustomTarget>();
            if (!File.Exists(_path))
            {
                return list;
            }
            try
            {
                JsonObject root = Json.Parse(File.ReadAllText(_path, Encoding.UTF8)) as JsonObject;
                List<object> items = root == null ? null : root.GetArray("targets");
                if (items == null)
                {
                    throw new FormatException("缺少 targets 数组。");
                }
                list.AddRange(FromJsonArray(items));
            }
            catch (Exception)
            {
                // 文件被手工改坏时先留一份副本，避免下一次保存把原内容整个覆盖掉。
                try
                {
                    File.Copy(_path, _path + ".broken", true);
                }
                catch (Exception)
                {
                }
            }
            return list;
        }

        public bool Save(IList<CustomTarget> targets)
        {
            try
            {
                List<object> items = new List<object>();
                if (targets != null)
                {
                    foreach (CustomTarget target in targets)
                    {
                        if (target != null && target.GetDate().HasValue)
                        {
                            items.Add(ToJson(target));
                        }
                    }
                }
                JsonObject root = new JsonObject();
                root.Set("targets", items);
                DataFiles.WriteAllTextAtomic(_path, Json.Serialize(root));
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>日期非法的条目直接丢弃。旧版 appsettings.json 的 customTargets 也是同样的字段。</summary>
        public static List<CustomTarget> FromJsonArray(List<object> items)
        {
            List<CustomTarget> list = new List<CustomTarget>();
            if (items == null)
            {
                return list;
            }
            foreach (object item in items)
            {
                JsonObject o = item as JsonObject;
                if (o == null)
                {
                    continue;
                }
                CustomTarget target = new CustomTarget();
                target.DateText = o.GetString("date", "").Trim();
                if (!target.GetDate().HasValue)
                {
                    continue;
                }
                target.Alias = o.GetString("alias", "").Trim();
                target.Repeat = o.GetString("repeat", "once") == "yearly"
                    ? TargetRepeat.Yearly : TargetRepeat.Once;
                target.Calendar = o.GetString("calendar", "solar") == "lunar"
                    ? TargetCalendar.Lunar : TargetCalendar.Solar;
                list.Add(target);
            }
            return list;
        }

        private static JsonObject ToJson(CustomTarget target)
        {
            JsonObject o = new JsonObject();
            o.Set("alias", target.Alias ?? "");
            o.Set("date", target.DateText);
            o.Set("calendar", target.Calendar == TargetCalendar.Lunar ? "lunar" : "solar");
            o.Set("repeat", target.Repeat == TargetRepeat.Yearly ? "yearly" : "once");
            return o;
        }
    }
}
