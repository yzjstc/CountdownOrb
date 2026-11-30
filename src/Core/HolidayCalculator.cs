using System;
using System.Collections.Generic;
using System.Globalization;

namespace FloatingBall.Core
{
    public sealed class HolidayCalculator
    {
        private readonly IHolidaySource _source;

        public HolidayCalculator(IHolidaySource source)
        {
            if (source == null)
            {
                throw new ArgumentNullException("source");
            }
            _source = source;
        }

        /// <summary>
        /// 取「自定义目标与已勾选节日中日期最近的那个」作为主目标：
        /// 自定义日期必须严格晚于今天（当天就算过了）；与节日同一天时节日优先。
        /// 自然日 = 目标日 - 今天；工作日 = [今天, 目标日) 内实际需上班的天数（含今天）。
        /// 每次计算同时汇总「已勾选节日 + 全部自定义目标」清单，按日期排序供悬停提示展示。
        /// settings.ShowCustomDates 为 false 时完全忽略自定义目标：球上主目标与清单都只取勾选的节日。
        /// </summary>
        public CountdownResult Calculate(DateTime today, AppSettings settings,
                                         IList<CustomTarget> targets)
        {
            DateTime day = today.Date;
            HolidayCalendar cal = _source.GetCalendar() ?? new HolidayCalendar();
            IList<CustomTarget> customs = settings.ShowCustomDates && targets != null
                ? targets : new List<CustomTarget>();

            List<List<Holiday>> breaks = UpcomingBreaks(day, settings, cal);
            HolidayCountdown[] enabled = BuildEnabledHolidays(day, settings, cal, customs, breaks);

            // 最近的一段假期；几个已勾选节日共用这段假期时名称合并（见 BreakName）。
            Holiday target = breaks.Count > 0 ? breaks[0][0] : null;
            string targetName = breaks.Count > 0 ? BreakName(breaks[0]) : "";

            // 多条自定义目标里取「下一次触发日」最近的一条，再与最近的节日比大小。
            CustomTarget bestCustom = null;
            DateTime? bestCustomDate = null;
            foreach (CustomTarget item in customs)
            {
                DateTime? d = item == null ? null : item.GetNextDate(day);
                if (!d.HasValue || d.Value <= day)
                {
                    continue;
                }
                if (!bestCustomDate.HasValue || d.Value < bestCustomDate.Value)
                {
                    bestCustom = item;
                    bestCustomDate = d;
                }
            }

            // 与节日同一天时节日优先（严格小于）。
            if (bestCustomDate.HasValue &&
                (target == null || bestCustomDate.Value < target.Date))
            {
                CountdownResult customResult = new CountdownResult();
                customResult.HasTarget = true;
                customResult.IsCustom = true;
                customResult.HolidayName = "目标日";
                customResult.TargetLabel = Format(bestCustomDate.Value);
                customResult.NaturalDays = (bestCustomDate.Value - day).Days;
                customResult.Workdays = CountWorkdays(day, bestCustomDate.Value, cal);
                customResult.TargetAlias = bestCustom.DisplayName;
                customResult.TargetDateText = customResult.TargetLabel;
                customResult.TargetCategory = CategoryOf(bestCustom);
                customResult.EnabledHolidays = enabled;
                return customResult;
            }

            if (target == null)
            {
                CountdownResult empty = CountdownResult.Empty();
                empty.EnabledHolidays = enabled;
                return empty;
            }

            CountdownResult result = new CountdownResult();
            result.HasTarget = true;
            result.HolidayName = targetName;
            result.NaturalDays = (target.Date - day).Days;
            result.Workdays = CountWorkdays(day, target.Date, cal);
            result.IsCustom = false;
            result.TargetLabel = targetName;
            result.TargetAlias = "";
            result.TargetDateText = Format(target.Date);
            result.EnabledHolidays = enabled;
            return result;
        }

        /// <summary>
        /// 每个已勾选节日在今天之后（含今天）最近的一次假期，再把共用同一段假期的合并成一组
        /// （例如数据里写成「国庆节、中秋节」的那一段），组内按在数据原名里的先后排序，组按日期排序。
        /// 球上主目标取第一组，悬停表每组一行，两处共用这一份结果，名称因此一致。
        /// </summary>
        private static List<List<Holiday>> UpcomingBreaks(DateTime day, AppSettings settings,
                                                          HolidayCalendar cal)
        {
            List<List<Holiday>> groups = new List<List<Holiday>>();
            foreach (KeyValuePair<string, string> kind in cal.HolidayKinds())
            {
                if (!settings.IsHolidayEnabled(kind.Key))
                {
                    continue;
                }
                Holiday next = null;
                foreach (Holiday h in cal.Holidays)
                {
                    if (h.Key == kind.Key && h.Date >= day && (next == null || h.Date < next.Date))
                    {
                        next = h;
                    }
                }
                if (next == null)
                {
                    continue;
                }
                List<Holiday> group = null;
                foreach (List<Holiday> g in groups)
                {
                    if (g[0].SameBreak(next))
                    {
                        group = g;
                        break;
                    }
                }
                if (group == null)
                {
                    group = new List<Holiday>();
                    groups.Add(group);
                }
                group.Add(next);
            }
            foreach (List<Holiday> g in groups)
            {
                g.Sort(delegate(Holiday a, Holiday b) { return a.GroupIndex.CompareTo(b.GroupIndex); });
            }

            // 节气、传统节日：日期是算出来的，只算勾选了的，各自单独一项。
            List<KeyValuePair<string, string>> extras = Observances.FestivalKinds();
            extras.AddRange(Observances.SolarTermKinds());
            foreach (KeyValuePair<string, string> kind in extras)
            {
                if (!settings.IsHolidayEnabled(kind.Key))
                {
                    continue;
                }
                Holiday next = Observances.Next(kind.Key, day);
                if (next != null)
                {
                    List<Holiday> single = new List<Holiday>();
                    single.Add(next);
                    groups.Add(single);
                }
            }

            // 同一天的：法定节假日 → 传统节日 → 节气。
            groups.Sort(delegate(List<Holiday> a, List<Holiday> b)
            {
                int byDate = a[0].Date.CompareTo(b[0].Date);
                if (byDate != 0)
                {
                    return byDate;
                }
                int byRank = HolidayKeys.RankOf(a[0].Key).CompareTo(HolidayKeys.RankOf(b[0].Key));
                return byRank != 0 ? byRank : string.CompareOrdinal(a[0].GroupName, b[0].GroupName);
            });
            return groups;
        }

        private static CountdownCategory CategoryOfHoliday(string key)
        {
            if (HolidayKeys.IsSolarTerm(key))
            {
                return CountdownCategory.SolarTerm;
            }
            return HolidayKeys.IsLunar(key)
                ? CountdownCategory.TraditionalLunar
                : CountdownCategory.TraditionalSolar;
        }

        /// <summary>一段假期的显示名：组内已勾选的节日按数据原顺序用「、」连接，如「国庆节、中秋节」。</summary>
        private static string BreakName(List<Holiday> group)
        {
            string[] names = new string[group.Count];
            for (int i = 0; i < group.Count; i++)
            {
                names[i] = group[i].Name;
            }
            return string.Join("、", names);
        }

        /// <summary>
        /// 汇总提示窗清单：已勾选节日 + 自定义目标（只要日期在今天之后），按日期升序穿插。
        /// 同一节日跨年份有多条时，只取「今天之后最近」的那一个日期，避免重复名称；
        /// 几个节日共用同一段假期时只占一行（见 UpcomingBreaks）。
        /// 每行都算一遍剩余自然日与工作日，口径与当前目标一致。
        /// </summary>
        private static HolidayCountdown[] BuildEnabledHolidays(DateTime day, AppSettings settings,
                                                                HolidayCalendar cal,
                                                                IList<CustomTarget> customs,
                                                                List<List<Holiday>> breaks)
        {
            List<HolidayCountdown> rows = new List<HolidayCountdown>();
            Dictionary<string, bool> covered = new Dictionary<string, bool>();
            foreach (List<Holiday> group in breaks)
            {
                Holiday first = group[0];
                HolidayCountdown row = new HolidayCountdown();
                row.Category = CategoryOfHoliday(first.Key);
                // 名称与 Calculate 写入 HolidayName 的口径一致，UI 才能按名称匹配高亮。
                row.Name = BreakName(group);
                row.DateText = Format(first.Date);
                row.NaturalDays = (first.Date - day).Days;
                row.Workdays = CountWorkdays(day, first.Date, cal);
                rows.Add(row);
                foreach (Holiday h in group)
                {
                    covered[h.Key] = true;
                }
            }

            // 已勾选、但今天之后没有数据的节日（例如明年的安排还没发布）。
            foreach (KeyValuePair<string, string> kind in cal.HolidayKinds())
            {
                if (!settings.IsHolidayEnabled(kind.Key) || covered.ContainsKey(kind.Key))
                {
                    continue;
                }
                HolidayCountdown row = new HolidayCountdown();
                row.Category = HolidayKeys.IsLunar(kind.Key)
                    ? CountdownCategory.TraditionalLunar
                    : CountdownCategory.TraditionalSolar;
                row.Name = kind.Value;
                row.DateText = "--";
                rows.Add(row);
            }

            foreach (CustomTarget item in customs)
            {
                DateTime? d = item == null ? null : item.GetNextDate(day);
                if (!d.HasValue || d.Value <= day)
                {
                    continue;
                }
                HolidayCountdown customRow = new HolidayCountdown();
                customRow.Name = item.DisplayName;
                customRow.DateText = Format(d.Value);
                customRow.NaturalDays = (d.Value - day).Days;
                customRow.Workdays = CountWorkdays(day, d.Value, cal);
                customRow.Category = CategoryOf(item);
                rows.Add(customRow);
            }

            // yyyy-MM-dd 的字符串序即日期序；无未来日期的 "--" 行沉到末尾。
            rows.Sort(delegate(HolidayCountdown a, HolidayCountdown b)
            {
                bool aNone = a.DateText == "--";
                bool bNone = b.DateText == "--";
                if (aNone != bNone)
                {
                    return aNone ? 1 : -1;
                }
                int byDate = string.CompareOrdinal(a.DateText, b.DateText);
                if (byDate != 0)
                {
                    return byDate;
                }
                return string.CompareOrdinal(a.Name, b.Name);
            });

            return rows.ToArray();
        }

        private static string Format(DateTime date)
        {
            return date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        /// <summary>
        /// 自定义目标的提示行类别：按「农历/阳历」×「每年重复/一次性」组合。
        /// </summary>
        private static CountdownCategory CategoryOf(CustomTarget item)
        {
            bool lunar = item.Calendar == TargetCalendar.Lunar;
            bool yearly = item.Repeat == TargetRepeat.Yearly;
            if (lunar)
            {
                return yearly
                    ? CountdownCategory.CustomLunarYearly
                    : CountdownCategory.CustomLunarOnce;
            }
            return yearly
                ? CountdownCategory.CustomSolarYearly
                : CountdownCategory.CustomSolarOnce;
        }

        public static int CountWorkdays(DateTime day, DateTime target, HolidayCalendar cal)
        {
            int count = 0;
            DateTime cursor = day.Date;
            while (cursor < target)
            {
                if (cal.IsWorkday(cursor))
                {
                    count++;
                }
                cursor = cursor.AddDays(1);
            }
            return count;
        }

        /// <summary>
        /// CountWorkdays 的反向换算：今天之后第一个「本身要上班、且 [今天, 它) 里恰好有 workdays 个工作日」的日期。
        /// 这样球上显示的工作日正好等于输入值，目标日也落在工作日上（今天周一、5 个工作日 → 下周一）。
        /// 不存在这样的日期（例如今天要上班却输入 0）时返回 null。
        /// </summary>
        public static DateTime? DateAfterWorkdays(DateTime today, int workdays, HolidayCalendar cal)
        {
            if (workdays < 0 || cal == null)
            {
                return null;
            }
            DateTime day = today.Date;
            DateTime limit = day.AddYears(100);
            int count = cal.IsWorkday(day) ? 1 : 0;
            for (DateTime cursor = day.AddDays(1); cursor <= limit; cursor = cursor.AddDays(1))
            {
                bool work = cal.IsWorkday(cursor);
                if (count == workdays && work)
                {
                    return cursor;
                }
                if (count > workdays)
                {
                    return null;
                }
                if (work)
                {
                    count++;
                }
            }
            return null;
        }
    }
}
