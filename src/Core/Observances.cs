using System;
using System.Collections.Generic;

namespace FloatingBall.Core
{
    /// <summary>
    /// 法定节假日之外的两类提示：二十四节气、传统节日。日期都是算出来的，不需要数据文件：
    /// 节气见 SolarTerms；传统节日按农历月日，由系统日历（Lunar）换算成公历。
    /// 勾选键分别是「term:节气名」「fest:节日名」，存在 appsettings.json 的 holidayEnabled 里，默认不勾选。
    /// </summary>
    public static class Observances
    {
        private sealed class Festival
        {
            public string Name;
            public int Month;
            public int Day;   // 0 表示「腊月最后一天」（除夕，腊月有大小月）

            public Festival(string name, int month, int day)
            {
                Name = name;
                Month = month;
                Day = day;
            }
        }

        // 春节、端午、中秋已在法定节假日里，这里不重复。
        private static readonly Festival[] Festivals = new Festival[]
        {
            new Festival("元宵节", 1, 15),
            new Festival("龙抬头", 2, 2),
            new Festival("七夕节", 7, 7),
            new Festival("中元节", 7, 15),
            new Festival("重阳节", 9, 9),
            new Festival("腊八节", 12, 8),
            new Festival("小年", 12, 23),
            new Festival("除夕", 12, 0)
        };

        /// <summary>二十四节气的（键，名称），从立春到大寒。</summary>
        public static List<KeyValuePair<string, string>> SolarTermKinds()
        {
            List<KeyValuePair<string, string>> list = new List<KeyValuePair<string, string>>();
            foreach (string name in SolarTerms.Names)
            {
                list.Add(new KeyValuePair<string, string>(HolidayKeys.TermPrefix + name, name));
            }
            return list;
        }

        /// <summary>传统节日的（键，名称），按一年里的先后。</summary>
        public static List<KeyValuePair<string, string>> FestivalKinds()
        {
            List<KeyValuePair<string, string>> list = new List<KeyValuePair<string, string>>();
            foreach (Festival f in Festivals)
            {
                list.Add(new KeyValuePair<string, string>(HolidayKeys.FestivalPrefix + f.Name, f.Name));
            }
            return list;
        }

        /// <summary>传统节日的农历写法，如「九月初九」「腊月最后一天」，用于设置窗提示。</summary>
        public static string FestivalRule(string key)
        {
            Festival f = FindFestival(key);
            if (f == null)
            {
                return "";
            }
            return f.Day == 0 ? "腊月最后一天" : Lunar.MonthName(f.Month, false) + Lunar.DayName(f.Day);
        }

        /// <summary>
        /// 节气或传统节日在 day 当天或之后最近的一次，作为一天长的 Holiday 返回；
        /// 不是这两类的键、或超出可计算范围时返回 null。
        /// </summary>
        public static Holiday Next(string key, DateTime day)
        {
            DateTime? date = null;
            string name = null;
            if (key != null && key.StartsWith(HolidayKeys.TermPrefix, StringComparison.Ordinal))
            {
                name = key.Substring(HolidayKeys.TermPrefix.Length);
                date = SolarTerms.NextDate(SolarTerms.IndexOf(name), day);
            }
            else
            {
                Festival f = FindFestival(key);
                if (f != null)
                {
                    name = f.Name;
                    date = NextFestivalDate(f, day.Date);
                }
            }
            if (!date.HasValue)
            {
                return null;
            }
            return new Holiday(key, name, date.Value, date.Value);
        }

        private static Festival FindFestival(string key)
        {
            if (key == null || !key.StartsWith(HolidayKeys.FestivalPrefix, StringComparison.Ordinal))
            {
                return null;
            }
            string name = key.Substring(HolidayKeys.FestivalPrefix.Length);
            foreach (Festival f in Festivals)
            {
                if (f.Name == name)
                {
                    return f;
                }
            }
            return null;
        }

        private static DateTime? NextFestivalDate(Festival f, DateTime day)
        {
            if (f.Day == 0)
            {
                // 除夕 = 下一个正月初一的前一天；今天是除夕时，明天就是正月初一。
                DateTime? newYear = Lunar.NextOccurrence(1, 1, false, day);
                return newYear.HasValue ? newYear.Value.AddDays(-1) : (DateTime?)null;
            }
            // NextOccurrence 求的是严格晚于参数的日期，往前挪一天让今天也算。
            return Lunar.NextOccurrence(f.Month, f.Day, false, day.AddDays(-1));
        }
    }
}
