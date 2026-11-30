using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace FloatingBall.Core
{
    /// <summary>
    /// 从 holidays\yyyy.json 读取节假日安排。文件格式与 holiday-cn 一致：
    ///   { "year": 2027, "days": [ { "name": "春节", "date": "2027-02-05", "isOffDay": true }, ... ] }
    /// isOffDay = true 是放假日，false 是调休补班日；文件里没出现的日期按常规周末 / 工作日处理。
    /// 更新放假数据只需替换文件，不需要重新编译。单个文件损坏只跳过该年份。
    /// </summary>
    public sealed class HolidayFileSource : IHolidaySource
    {
        private readonly string _directory;
        private HolidayCalendar _calendar;

        public HolidayFileSource(string directory)
        {
            _directory = directory;
            Reload();
        }

        public HolidayCalendar GetCalendar()
        {
            return _calendar;
        }

        public void Reload()
        {
            HolidayCalendar cal = new HolidayCalendar();
            List<HolidayDay> all = new List<HolidayDay>();
            if (Directory.Exists(_directory))
            {
                string[] files = Directory.GetFiles(_directory, "*.json");
                Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                foreach (string file in files)
                {
                    int year;
                    if (!int.TryParse(Path.GetFileNameWithoutExtension(file), NumberStyles.None,
                            CultureInfo.InvariantCulture, out year))
                    {
                        continue;
                    }
                    try
                    {
                        List<HolidayDay> days;
                        if (TryParse(File.ReadAllText(file, Encoding.UTF8), year, out days))
                        {
                            all.AddRange(days);
                            cal.Years.Add(year);
                        }
                    }
                    catch (Exception)
                    {
                        // 单个年份的文件读不了不影响其他年份。
                    }
                }
            }
            Build(cal, all);
            _calendar = cal;
        }

        /// <summary>数据文件中的一天。</summary>
        public sealed class HolidayDay
        {
            public string Name;
            public DateTime Date;
            public bool IsOffDay;
        }

        /// <summary>
        /// 解析一个年份的数据。文件带 year 字段时必须与期望年份一致；
        /// days 为空或没有一条合法记录时视为「尚未发布」，返回 false。
        /// </summary>
        public static bool TryParse(string text, int expectedYear, out List<HolidayDay> days)
        {
            days = new List<HolidayDay>();
            JsonObject root;
            try
            {
                root = Json.Parse(text) as JsonObject;
            }
            catch (FormatException)
            {
                return false;
            }
            if (root == null)
            {
                return false;
            }
            double year = root.GetNumber("year", expectedYear);
            if ((int)year != expectedYear)
            {
                return false;
            }
            List<object> items = root.GetArray("days");
            if (items == null)
            {
                return false;
            }
            foreach (object item in items)
            {
                JsonObject o = item as JsonObject;
                if (o == null)
                {
                    continue;
                }
                object off;
                DateTime? date = CustomTarget.ParseDate(o.GetString("date", ""));
                string name = o.GetString("name", "").Trim();
                if (!date.HasValue || name.Length == 0 || !o.TryGet("isOffDay", out off) ||
                    !(off is bool))
                {
                    continue;
                }
                HolidayDay day = new HolidayDay();
                day.Name = name;
                day.Date = date.Value;
                day.IsOffDay = (bool)off;
                days.Add(day);
            }
            return days.Count > 0;
        }

        /// <summary>
        /// 放假日按名称分组，日期连续的一段算一次假期，首日即倒计时目标。
        /// 「国庆节、中秋节」这类合并名称拆开后各自成为一个节日（各对应一个勾选项），
        /// 但记住原名和先后（GroupName / GroupIndex），显示时再合并回一段假期。
        /// </summary>
        private static void Build(HolidayCalendar cal, List<HolidayDay> all)
        {
            Dictionary<string, List<DateTime>> offByName = new Dictionary<string, List<DateTime>>();
            foreach (HolidayDay day in all)
            {
                cal.DayOverrides[day.Date] = day.IsOffDay;
                if (!day.IsOffDay)
                {
                    continue;
                }
                List<DateTime> dates;
                if (!offByName.TryGetValue(day.Name, out dates))
                {
                    dates = new List<DateTime>();
                    offByName.Add(day.Name, dates);
                }
                if (!dates.Contains(day.Date))
                {
                    dates.Add(day.Date);
                }
            }

            foreach (KeyValuePair<string, List<DateTime>> entry in offByName)
            {
                List<DateTime> dates = entry.Value;
                dates.Sort();
                int start = 0;
                for (int i = 1; i <= dates.Count; i++)
                {
                    bool runEnds = i == dates.Count || (dates[i] - dates[i - 1]).Days != 1;
                    if (!runEnds)
                    {
                        continue;
                    }
                    int index = 0;
                    foreach (string part in HolidayKeys.SplitNames(entry.Key))
                    {
                        string name = part.Trim();
                        if (name.Length == 0)
                        {
                            continue;
                        }
                        cal.Holidays.Add(new Holiday(HolidayKeys.KeyOf(name), name,
                            dates[start], dates[i - 1], entry.Key, index));
                        index++;
                    }
                    start = i;
                }
            }
            // 同一天的按数据原名、再按在原名里的先后排，「国庆节、中秋节」里国庆节在前。
            cal.Holidays.Sort(delegate(Holiday a, Holiday b)
            {
                int byDate = a.Date.CompareTo(b.Date);
                if (byDate != 0)
                {
                    return byDate;
                }
                int byGroup = string.CompareOrdinal(a.GroupName, b.GroupName);
                return byGroup != 0 ? byGroup : a.GroupIndex.CompareTo(b.GroupIndex);
            });
        }
    }
}
