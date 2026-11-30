using System;
using System.Globalization;

namespace FloatingBall.Core
{
    /// <summary>
    /// 农历日期。Month 是常规月序 1–12（闰月与它所跟随的月同号，由 IsLeap 区分）。
    /// </summary>
    public struct LunarDate
    {
        public int Year;
        public int Month;
        public int Day;
        public bool IsLeap;
    }

    /// <summary>
    /// 农历换算全部交给系统自带的 ChineseLunisolarCalendar（.NET Framework 内置，随 Windows 提供），
    /// 本类只做两件事：把系统日历的月份编号翻译成「正月…腊月 / 闰X月」，以及按日扫描求下一次出现日。
    /// 系统日历的约定：有闰月的年份共 13 个月，GetLeapMonth 返回闰月所在的月份编号，
    /// 闰月紧跟在同名普通月之后（例如闰六月编号 7，七月编号 8）。
    /// 支持范围 1901-02-19 至 2101-01-28，超出范围一律视为无法换算。
    /// </summary>
    public static class Lunar
    {
        private static readonly ChineseLunisolarCalendar Calendar = new ChineseLunisolarCalendar();

        private static readonly string[] MonthNames = new string[]
        {
            "正", "二", "三", "四", "五", "六", "七", "八", "九", "十", "冬", "腊"
        };

        private static readonly string[] DayNames = new string[]
        {
            "初一", "初二", "初三", "初四", "初五", "初六", "初七", "初八", "初九", "初十",
            "十一", "十二", "十三", "十四", "十五", "十六", "十七", "十八", "十九", "二十",
            "廿一", "廿二", "廿三", "廿四", "廿五", "廿六", "廿七", "廿八", "廿九", "三十"
        };

        public static DateTime MinDate
        {
            get { return Calendar.MinSupportedDateTime.Date; }
        }

        public static DateTime MaxDate
        {
            get { return Calendar.MaxSupportedDateTime.Date; }
        }

        public static bool IsSupported(DateTime date)
        {
            DateTime d = date.Date;
            return d >= MinDate && d <= MaxDate;
        }

        public static bool TryFromSolar(DateTime date, out LunarDate result)
        {
            result = new LunarDate();
            DateTime d = date.Date;
            if (!IsSupported(d))
            {
                return false;
            }
            int year = Calendar.GetYear(d);
            int raw = Calendar.GetMonth(d);
            int leap = Calendar.GetLeapMonth(year);
            result.Year = year;
            result.IsLeap = leap > 0 && raw == leap;
            result.Month = (leap > 0 && raw >= leap) ? raw - 1 : raw;
            result.Day = Calendar.GetDayOfMonth(d);
            return true;
        }

        /// <summary>该公历日期所在农历月的天数（大月 30、小月 29）。</summary>
        public static int DaysInLunarMonth(DateTime date)
        {
            DateTime d = date.Date;
            int year = Calendar.GetYear(d);
            return Calendar.GetDaysInMonth(year, Calendar.GetMonth(d));
        }

        private const string Stems = "甲乙丙丁戊己庚辛壬癸";
        private const string Branches = "子丑寅卯辰巳午未申酉戌亥";

        /// <summary>农历年的干支，如 2026 →「丙午」。</summary>
        public static string YearName(int year)
        {
            int n = ((year - 4) % 60 + 60) % 60;
            return Stems[n % 10].ToString() + Branches[n % 12];
        }

        /// <summary>该农历年闰几月（常规月序），没有闰月或超出系统日历范围返回 0。</summary>
        public static int LeapMonthOf(int year)
        {
            try
            {
                int leap = Calendar.GetLeapMonth(year);
                return leap > 0 ? leap - 1 : 0;
            }
            catch (ArgumentOutOfRangeException)
            {
                return 0;
            }
        }

        /// <summary>
        /// 农历年月日 → 公历。leap 为 true 但那一年没有这个闰月时取同名普通月；
        /// 当月没有 day 这一天（小月没有三十）时取当月最后一天。超出系统日历范围返回 false。
        /// </summary>
        public static bool TryToSolar(int year, int month, bool leap, int day, out DateTime result)
        {
            result = DateTime.MinValue;
            if (month < 1 || month > 12 || day < 1 || day > 30)
            {
                return false;
            }
            try
            {
                int leapRaw = Calendar.GetLeapMonth(year);
                int raw;
                if (leap && leapRaw > 0 && leapRaw == month + 1)
                {
                    raw = leapRaw;
                }
                else
                {
                    raw = (leapRaw > 0 && month >= leapRaw) ? month + 1 : month;
                }
                int days = Calendar.GetDaysInMonth(year, raw);
                result = Calendar.ToDateTime(year, raw, Math.Min(day, days), 0, 0, 0, 0);
                return true;
            }
            catch (ArgumentOutOfRangeException)
            {
                return false;
            }
        }

        public static string MonthName(int month, bool leap)
        {
            if (month < 1 || month > 12)
            {
                return "";
            }
            return (leap ? "闰" : "") + MonthNames[month - 1] + "月";
        }

        public static string DayName(int day)
        {
            if (day < 1 || day > 30)
            {
                return "";
            }
            return DayNames[day - 1];
        }

        public static string Format(LunarDate date)
        {
            return MonthName(date.Month, date.IsLeap) + DayName(date.Day);
        }

        /// <summary>公历日期的农历写法，如「腊月初八」；超出系统日历范围返回空串。</summary>
        public static string FormatSolar(DateTime date)
        {
            LunarDate lunar;
            return TryFromSolar(date, out lunar) ? Format(lunar) : "";
        }

        /// <summary>日历格子里的小字：初一显示月名（如「腊月」），其余显示日名。</summary>
        public static string CellText(DateTime date)
        {
            LunarDate lunar;
            if (!TryFromSolar(date, out lunar))
            {
                return "";
            }
            return lunar.Day == 1 ? MonthName(lunar.Month, lunar.IsLeap) : DayName(lunar.Day);
        }

        /// <summary>
        /// 求 after 之后（严格晚于 after）第一次出现的农历 month 月 day 日。
        /// leap 为 true 时：那一农历年有这个闰月就取闰月，没有就取同名普通月。
        /// 当月没有 day 这一天（小月没有三十）时取当月最后一天。
        /// 逐日向后扫描，每一天的农历都由系统日历给出；超出系统日历范围返回 null。
        /// </summary>
        public static DateTime? NextOccurrence(int month, int day, bool leap, DateTime after)
        {
            if (month < 1 || month > 12 || day < 1 || day > 30)
            {
                return null;
            }
            DateTime cursor = after.Date.AddDays(1);
            if (cursor < MinDate)
            {
                cursor = MinDate;
            }
            DateTime max = MaxDate;
            // 两次同名农历日相隔最多约 13 个月，扫 800 天足以覆盖闰月退回普通月的情况。
            for (int i = 0; i < 800 && cursor <= max; i++)
            {
                LunarDate lunar;
                if (TryFromSolar(cursor, out lunar) && lunar.Month == month)
                {
                    bool wantLeap = leap && Calendar.GetLeapMonth(lunar.Year) == month + 1;
                    if (lunar.IsLeap == wantLeap &&
                        lunar.Day == Math.Min(day, DaysInLunarMonth(cursor)))
                    {
                        return cursor;
                    }
                }
                cursor = cursor.AddDays(1);
            }
            return null;
        }
    }
}
