using System;
using System.Collections.Generic;
using System.Globalization;

namespace FloatingBall.Core
{
    /// <summary>
    /// 节日名称与配置键的对应。节假日数据文件里的名称（如「清明节」）映射到固定键，
    /// 旧配置里的勾选状态因此继续生效；不认识的新名称直接以名称本身作键，菜单里自动多出一项。
    /// 同一段假期若写成「中秋节、国庆节」，拆开后两个节日各自计入。
    /// </summary>
    public static class HolidayKeys
    {
        public static readonly string[] Known = new string[]
        {
            "newyear", "spring", "qingming", "labour",
            "dragonboat", "midautumn", "national"
        };

        public static string KeyOf(string name)
        {
            string n = (name ?? "").Trim();
            switch (n)
            {
                case "元旦": return "newyear";
                case "春节": return "spring";
                case "清明":
                case "清明节": return "qingming";
                case "劳动节":
                case "五一": return "labour";
                case "端午":
                case "端午节": return "dragonboat";
                case "中秋":
                case "中秋节": return "midautumn";
                case "国庆":
                case "国庆节": return "national";
                default: return n;
            }
        }

        public static string[] SplitNames(string name)
        {
            return (name ?? "").Split(new char[] { '、', '/', '，', ',' },
                StringSplitOptions.RemoveEmptyEntries);
        }

        /// <summary>二十四节气的勾选键前缀，如「term:冬至」。</summary>
        public const string TermPrefix = "term:";

        /// <summary>传统节日的勾选键前缀，如「fest:重阳节」。</summary>
        public const string FestivalPrefix = "fest:";

        public static bool IsSolarTerm(string key)
        {
            return key != null && key.StartsWith(TermPrefix, StringComparison.Ordinal);
        }

        public static bool IsFestival(string key)
        {
            return key != null && key.StartsWith(FestivalPrefix, StringComparison.Ordinal);
        }

        /// <summary>法定节假日默认提示；节气、传统节日默认不提示，需要在设置里勾选。</summary>
        public static bool DefaultEnabled(string key)
        {
            return !IsSolarTerm(key) && !IsFestival(key);
        }

        /// <summary>同一天有几项时的先后：法定节假日 → 传统节日 → 节气。</summary>
        public static int RankOf(string key)
        {
            if (IsFestival(key))
            {
                return 1;
            }
            return IsSolarTerm(key) ? 2 : 0;
        }

        /// <summary>春节、端午、中秋和传统节日按农历，其余按阳历。</summary>
        public static bool IsLunar(string key)
        {
            return key == "spring" || key == "dragonboat" || key == "midautumn" || IsFestival(key);
        }

        public static int OrderOf(string key)
        {
            int index = Array.IndexOf(Known, key);
            return index < 0 ? int.MaxValue : index;
        }
    }

    /// <summary>
    /// 一段法定假期。Date 是假期首日，用于表达「还有几天放假」。
    /// 数据里「国庆节、中秋节」这类合并名称会拆成几条 Holiday（各自对应一个勾选项），
    /// 它们共用同一段假期：GroupName 是数据里的原名，GroupIndex 是本节日在原名里的位置（从 0 起）。
    /// </summary>
    public sealed class Holiday
    {
        public string Key { get; private set; }
        public string Name { get; private set; }
        public DateTime Date { get; private set; }
        public DateTime EndDate { get; private set; }
        public string GroupName { get; private set; }
        public int GroupIndex { get; private set; }

        public Holiday(string key, string name, DateTime date, DateTime endDate)
            : this(key, name, date, endDate, name, 0)
        {
        }

        public Holiday(string key, string name, DateTime date, DateTime endDate,
                       string groupName, int groupIndex)
        {
            Key = key;
            Name = name;
            Date = date.Date;
            EndDate = endDate.Date;
            GroupName = groupName ?? name;
            GroupIndex = groupIndex;
        }

        /// <summary>是否同一段假期（由同一条合并名称拆出来的）。</summary>
        public bool SameBreak(Holiday other)
        {
            return other != null && other.Date == Date && other.EndDate == EndDate &&
                   string.Equals(other.GroupName, GroupName, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// 合并后的节假日日历。DayOverrides 记录官方安排里出现的日期：
    /// true = 放假，false = 调休补班；没出现的日期按常规周一至周五上班、周六日休息。
    /// </summary>
    public sealed class HolidayCalendar
    {
        public List<Holiday> Holidays { get; private set; }
        public Dictionary<DateTime, bool> DayOverrides { get; private set; }

        /// <summary>成功读入的数据年份，升序。</summary>
        public List<int> Years { get; private set; }

        public HolidayCalendar()
        {
            Holidays = new List<Holiday>();
            DayOverrides = new Dictionary<DateTime, bool>();
            Years = new List<int>();
        }

        /// <summary>
        /// 数据中出现过的节日（键 + 显示名），已知节日按固定顺序在前，新出现的按名称排在后面。
        /// 显示名取该节日最近一年数据里的写法。
        /// </summary>
        public List<KeyValuePair<string, string>> HolidayKinds()
        {
            Dictionary<string, Holiday> latest = new Dictionary<string, Holiday>();
            foreach (Holiday h in Holidays)
            {
                Holiday existing;
                if (!latest.TryGetValue(h.Key, out existing) || h.Date > existing.Date)
                {
                    latest[h.Key] = h;
                }
            }
            List<KeyValuePair<string, string>> kinds = new List<KeyValuePair<string, string>>();
            foreach (KeyValuePair<string, Holiday> item in latest)
            {
                kinds.Add(new KeyValuePair<string, string>(item.Key, item.Value.Name));
            }
            kinds.Sort(delegate(KeyValuePair<string, string> a, KeyValuePair<string, string> b)
            {
                int byOrder = HolidayKeys.OrderOf(a.Key).CompareTo(HolidayKeys.OrderOf(b.Key));
                return byOrder != 0 ? byOrder : string.CompareOrdinal(a.Key, b.Key);
            });
            return kinds;
        }

        /// <summary>
        /// 优先级：官方安排（放假 / 补班）&gt; 常规周一至周五。
        /// </summary>
        public bool IsWorkday(DateTime date)
        {
            DateTime d = date.Date;
            bool off;
            if (DayOverrides.TryGetValue(d, out off))
            {
                return !off;
            }
            DayOfWeek w = d.DayOfWeek;
            return w != DayOfWeek.Saturday && w != DayOfWeek.Sunday;
        }
    }

    /// <summary>目标的重复方式：一次性 / 每年重复。</summary>
    public enum TargetRepeat
    {
        Once = 0,
        Yearly = 1
    }

    /// <summary>目标使用的历法：阳历 / 农历。</summary>
    public enum TargetCalendar
    {
        Solar = 0,
        Lunar = 1
    }

    /// <summary>
    /// 一条自定义目标：在日历上选中的公历日期 + 别名 + 重复方式 + 历法。
    /// 农历目标同样存公历日期，它对应的农历月日（含是否闰月）由系统日历换算得出。
    /// 每年重复时：阳历取月-日（2 月 29 日在平年按 2 月 28 日提醒）；
    /// 农历取农历月-日，逐年由系统日历定位到公历。
    /// </summary>
    public sealed class CustomTarget
    {
        public string DateText { get; set; }
        public string Alias { get; set; }
        public TargetRepeat Repeat { get; set; }
        public TargetCalendar Calendar { get; set; }

        public CustomTarget()
        {
            DateText = "";
            Alias = "";
            Repeat = TargetRepeat.Once;
            Calendar = TargetCalendar.Solar;
        }

        public CustomTarget Clone()
        {
            CustomTarget copy = new CustomTarget();
            copy.DateText = DateText;
            copy.Alias = Alias;
            copy.Repeat = Repeat;
            copy.Calendar = Calendar;
            return copy;
        }

        public DateTime? GetDate()
        {
            return ParseDate(DateText);
        }

        public static DateTime? ParseDate(string text)
        {
            if (string.IsNullOrEmpty(text))
            {
                return null;
            }
            DateTime value;
            if (DateTime.TryParseExact(text.Trim(), "yyyy-MM-dd",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out value))
            {
                return value.Date;
            }
            return null;
        }

        /// <summary>
        /// 求 today 之后的下一次触发日。当天算过，必须严格晚于 today。
        /// Once：日期已过则不再提示（null）；Yearly：按历法顺延到下一次。
        /// </summary>
        public DateTime? GetNextDate(DateTime today)
        {
            DateTime? anchorValue = GetDate();
            if (!anchorValue.HasValue)
            {
                return null;
            }
            DateTime day = today.Date;
            DateTime anchor = anchorValue.Value;

            if (Repeat == TargetRepeat.Once)
            {
                return anchor > day ? anchor : (DateTime?)null;
            }
            if (Calendar == TargetCalendar.Lunar)
            {
                LunarDate lunar;
                if (!Lunar.TryFromSolar(anchor, out lunar))
                {
                    return null;
                }
                return Lunar.NextOccurrence(lunar.Month, lunar.Day, lunar.IsLeap, day);
            }
            return NextSolarDate(anchor.Month, anchor.Day, day);
        }

        /// <summary>阳历月-日在 after 之后的下一次；2 月 29 日在平年落到 2 月 28 日。</summary>
        public static DateTime? NextSolarDate(int month, int dayOfMonth, DateTime after)
        {
            for (int year = after.Year; year <= after.Year + 1 && year < 9999; year++)
            {
                int d = Math.Min(dayOfMonth, DateTime.DaysInMonth(year, month));
                DateTime candidate = new DateTime(year, month, d);
                if (candidate > after.Date)
                {
                    return candidate;
                }
            }
            return null;
        }

        /// <summary>
        /// 录入时用：选中的日期已过（含今天）就按所选历法顺延到下一次，保证保存的是未来日期。
        /// </summary>
        public static DateTime? FirstFutureDate(DateTime picked, TargetCalendar calendar,
                                                DateTime today)
        {
            if (picked.Date > today.Date)
            {
                return picked.Date;
            }
            CustomTarget probe = new CustomTarget();
            probe.DateText = picked.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            probe.Calendar = calendar;
            probe.Repeat = TargetRepeat.Yearly;
            return probe.GetNextDate(today);
        }

        /// <summary>别名留空时显示日期（农历目标显示农历月日）。</summary>
        public string DisplayName
        {
            get
            {
                if (!string.IsNullOrEmpty(Alias))
                {
                    return Alias;
                }
                return DateLabel;
            }
        }

        /// <summary>
        /// 日期文案：农历目标显示「农历腊月初八」；阳历每年重复只显示月日，一次性显示完整日期。
        /// </summary>
        public string DateLabel
        {
            get
            {
                DateTime? value = GetDate();
                if (!value.HasValue)
                {
                    return DateText ?? "";
                }
                if (Calendar == TargetCalendar.Lunar)
                {
                    string lunar = Lunar.FormatSolar(value.Value);
                    if (lunar.Length > 0)
                    {
                        return "农历" + lunar;
                    }
                }
                string format = Repeat == TargetRepeat.Yearly ? "MM-dd" : "yyyy-MM-dd";
                return value.Value.ToString(format, CultureInfo.InvariantCulture);
            }
        }
    }

    /// <summary>提示窗一行的类别，用于背景色/前景色区分。</summary>
    public enum CountdownCategory
    {
        TraditionalSolar = 0,
        TraditionalLunar = 1,
        CustomSolarYearly = 2,
        CustomSolarOnce = 3,
        CustomLunarYearly = 4,
        CustomLunarOnce = 5,
        SolarTerm = 6
    }

    /// <summary>外观模式：跟随系统的浅色 / 深色设置，或固定为其中一种。</summary>
    public enum ThemeMode
    {
        System = 0,
        Light = 1,
        Dark = 2
    }

    /// <summary>球面：强调色填充，或跟随外观的中性色（浅色白、深色深灰），数字用强调色。</summary>
    public enum BallStyle
    {
        Accent = 0,
        Neutral = 1
    }

    public sealed class AppSettings
    {
        public const int MinDiameter = 45;
        public const int MaxDiameter = 120;
        public const int DefaultDiameter = 60;
        public const string DefaultAccent = "blue";

        public ThemeMode ThemeMode { get; set; }

        /// <summary>强调色键，见 UI 层的 Theme.Accents；不认识的键按蓝色。</summary>
        public string Accent { get; set; }

        public BallStyle BallStyle { get; set; }

        /// <summary>贴边隐藏：拖到屏幕边缘松手后，鼠标移开时缩进边缘只露一条，鼠标碰到再滑出来。</summary>
        public bool EdgeHide { get; set; }

        /// <summary>明细小组件：常驻桌面的倒计时明细卡片。</summary>
        public bool WidgetEnabled { get; set; }
        /// <summary>鼠标不在小组件上时的不透明度。</summary>
        public double WidgetOpacity { get; set; }
        /// <summary>鼠标停在小组件上时的不透明度。</summary>
        public double WidgetActiveOpacity { get; set; }
        /// <summary>小组件固定置顶（小组件右上角的图钉）。</summary>
        public bool WidgetTopMost { get; set; }
        public int WidgetX { get; set; }
        public int WidgetY { get; set; }
        public bool HasWidgetPosition { get; set; }

        /// <summary>{year} 会被替换成四位年份。</summary>
        public const string DefaultHolidayUrlTemplate =
            "https://cdn.jsdelivr.net/gh/NateScarlet/holiday-cn@master/{year}.json";

        public double IdleOpacity { get; set; }
        public double ActiveOpacity { get; set; }
        public bool TopMost { get; set; }

        /// <summary>
        /// 是否把自定义目标纳入球体主目标与悬停清单；关闭时只显示勾选的节日。
        /// </summary>
        public bool ShowCustomDates { get; set; }

        /// <summary>
        /// 节日键 → 是否提示。没有记录的键按 HolidayKeys.DefaultEnabled：法定节假日默认提示，
        /// 节气（term:）和传统节日（fest:）默认不提示。
        /// </summary>
        public Dictionary<string, bool> HolidayEnabled { get; set; }
        public int WindowX { get; set; }
        public int WindowY { get; set; }
        public bool HasSavedPosition { get; set; }
        public int BallDiameter { get; set; }

        /// <summary>节假日数据下载地址模板，改地址无需重新编译。</summary>
        public string HolidayUrlTemplate { get; set; }

        public static AppSettings CreateDefault()
        {
            AppSettings s = new AppSettings();
            s.IdleOpacity = 0.30;
            s.ActiveOpacity = 0.70;
            s.TopMost = true;
            s.ShowCustomDates = true;
            s.WindowX = 0;
            s.WindowY = 0;
            s.HasSavedPosition = false;
            s.BallDiameter = DefaultDiameter;
            s.HolidayUrlTemplate = DefaultHolidayUrlTemplate;
            s.ThemeMode = ThemeMode.System;
            s.Accent = DefaultAccent;
            s.BallStyle = BallStyle.Accent;
            s.EdgeHide = true;
            s.WidgetEnabled = true;
            s.WidgetOpacity = 0.90;
            s.WidgetActiveOpacity = 1.0;
            s.WidgetTopMost = false;
            s.HolidayEnabled = new Dictionary<string, bool>();
            foreach (string key in HolidayKeys.Known)
            {
                s.HolidayEnabled[key] = true;
            }
            return s;
        }

        public bool IsHolidayEnabled(string key)
        {
            bool value;
            if (HolidayEnabled != null && HolidayEnabled.TryGetValue(key, out value))
            {
                return value;
            }
            return HolidayKeys.DefaultEnabled(key);
        }

        public void SetHolidayEnabled(string key, bool enabled)
        {
            if (HolidayEnabled == null)
            {
                HolidayEnabled = new Dictionary<string, bool>();
            }
            HolidayEnabled[key] = enabled;
        }
    }

    /// <summary>
    /// 已勾选节日的一行倒计时数据，供悬停提示表格展示。
    /// DateText 为 yyyy-MM-dd；该节日没有未来日期时为 "--"，此时两个天数为 null。
    /// </summary>
    public sealed class HolidayCountdown
    {
        public string Name { get; set; }
        public string DateText { get; set; }
        public int? NaturalDays { get; set; }
        public int? Workdays { get; set; }

        /// <summary>该行类别：传统节日 / 自定义节日 / 自定义日期 × 农历 / 阳历。</summary>
        public CountdownCategory Category { get; set; }

        public HolidayCountdown()
        {
            Category = CountdownCategory.TraditionalSolar;
        }
    }

    public sealed class CountdownResult
    {
        public bool HasTarget { get; set; }
        public string HolidayName { get; set; }
        public int NaturalDays { get; set; }
        public int Workdays { get; set; }

        /// <summary>是否来自自定义日期，影响悬停提示文案。</summary>
        public bool IsCustom { get; set; }

        /// <summary>自定义模式下的完整日期文本，如 2026-11-22。</summary>
        public string TargetLabel { get; set; }

        /// <summary>自定义目标日的别名，如「在职5周年」；空串表示不显示。</summary>
        public string TargetAlias { get; set; }

        /// <summary>当前目标的日期文本，供悬停提示表格的「日期」列使用。</summary>
        public string TargetDateText { get; set; }

        /// <summary>当前目标的类别，供提示窗兜底行配色使用。</summary>
        public CountdownCategory TargetCategory { get; set; }

        /// <summary>已勾选节日清单（含每个节日的剩余自然日 / 工作日）。</summary>
        public HolidayCountdown[] EnabledHolidays { get; set; }

        public static CountdownResult Empty()
        {
            CountdownResult r = new CountdownResult();
            r.HasTarget = false;
            r.HolidayName = "--";
            r.NaturalDays = 0;
            r.Workdays = 0;
            r.IsCustom = false;
            r.TargetLabel = "--";
            r.TargetAlias = "";
            r.TargetDateText = "--";
            r.EnabledHolidays = new HolidayCountdown[0];
            return r;
        }
    }

    public sealed class ValueEventArgs<T> : EventArgs
    {
        public T Value { get; private set; }

        public ValueEventArgs(T value)
        {
            Value = value;
        }
    }

    public sealed class HolidayToggleEventArgs : EventArgs
    {
        public string Key { get; private set; }
        public bool Enabled { get; private set; }

        public HolidayToggleEventArgs(string key, bool enabled)
        {
            Key = key;
            Enabled = enabled;
        }
    }
}
