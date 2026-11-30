using System;
using System.Collections.Generic;

namespace FloatingBall.Core
{
    /// <summary>
    /// 二十四节气。系统自带的 ChineseLunisolarCalendar 不提供节气，只能按天文定义计算：
    /// 太阳视黄经每到 15° 的整数倍就是一个节气（春分 0°、清明 15° … 立春 315°）。
    /// 太阳位置用 VSOP87 截断级数（与 NREL SPA 算法同一套系数），加章动、光行差和 FK5 修正，
    /// 再用 ΔT 把力学时换成世界时，最后按北京时间（UTC+8）取日期，与国内历书口径一致。
    /// 精度约 1 分钟，只有交节时刻离北京时间零点不到 1 分钟时，日期才可能差一天。
    /// 结果按 (年, 节气) 缓存。
    /// </summary>
    public static class SolarTerms
    {
        /// <summary>传统顺序，从立春到大寒；同一公历年里每个节气只出现一次。</summary>
        public static readonly string[] Names = new string[]
        {
            "立春", "雨水", "惊蛰", "春分", "清明", "谷雨",
            "立夏", "小满", "芒种", "夏至", "小暑", "大暑",
            "立秋", "处暑", "白露", "秋分", "寒露", "霜降",
            "立冬", "小雪", "大雪", "冬至", "小寒", "大寒"
        };

        private static readonly Dictionary<int, DateTime> Cache = new Dictionary<int, DateTime>();
        private static readonly object CacheLock = new object();

        public static int IndexOf(string name)
        {
            return Array.IndexOf(Names, name);
        }

        /// <summary>该节气对应的太阳视黄经（度）。</summary>
        public static double LongitudeOf(int index)
        {
            return (315 + 15 * index) % 360;
        }

        /// <summary>公历 year 年里该节气的交节时刻（北京时间）。</summary>
        public static DateTime MomentOf(int year, int index)
        {
            int cacheKey = year * 100 + index;
            lock (CacheLock)
            {
                DateTime cached;
                if (Cache.TryGetValue(cacheKey, out cached))
                {
                    return cached;
                }
            }

            double target = LongitudeOf(index);
            // 1 月 1 日太阳黄经约 280°，据此估一个初值，再按太阳平均角速度迭代逼近。
            double jde = JulianDay(new DateTime(year, 1, 1)) +
                         ((target - 280.0 + 360.0) % 360.0) / 360.0 * 365.2422;
            for (int i = 0; i < 30; i++)
            {
                double diff = target - ApparentLongitude(jde);
                diff -= 360.0 * Math.Floor((diff + 180.0) / 360.0);
                jde += diff * 365.2422 / 360.0;
                if (Math.Abs(diff) < 1e-7)
                {
                    break;
                }
            }
            double decimalYear = year + ((target - 280.0 + 360.0) % 360.0) / 360.0;
            double jdUt = jde - DeltaT(decimalYear) / 86400.0;
            DateTime beijing = FromJulianDay(jdUt).AddHours(8);

            lock (CacheLock)
            {
                Cache[cacheKey] = beijing;
            }
            return beijing;
        }

        public static DateTime DateOf(int year, int index)
        {
            return MomentOf(year, index).Date;
        }

        /// <summary>day 当天或之后最近一次的该节气日期。</summary>
        public static DateTime? NextDate(int index, DateTime day)
        {
            if (index < 0 || index >= Names.Length)
            {
                return null;
            }
            DateTime d = day.Date;
            for (int year = d.Year; year <= d.Year + 1; year++)
            {
                if (year < 1900 || year > 2199)
                {
                    return null;
                }
                DateTime date = DateOf(year, index);
                if (date >= d)
                {
                    return date;
                }
            }
            return null;
        }

        // ---------------- 天文计算 ----------------

        private static double JulianDay(DateTime utc)
        {
            return utc.ToOADate() + 2415018.5;
        }

        private static DateTime FromJulianDay(double jd)
        {
            return DateTime.FromOADate(jd - 2415018.5);
        }

        /// <summary>太阳视黄经（度），jde 为力学时儒略日。</summary>
        private static double ApparentLongitude(double jde)
        {
            double tau = (jde - 2451545.0) / 365250.0;
            double l = Series(L0, tau) + Series(L1, tau) * tau + Series(L2, tau) * tau * tau +
                       Series(L3, tau) * Math.Pow(tau, 3) + Series(L4, tau) * Math.Pow(tau, 4) +
                       Series(L5, tau) * Math.Pow(tau, 5);
            l /= 1e8;
            double r = (Series(R0, tau) + Series(R1, tau) * tau) / 1e8;

            double theta = l * 180.0 / Math.PI + 180.0;   // 地心黄经
            double t = tau * 10.0;                         // 儒略世纪
            double omega = Rad(125.04452 - 1934.136261 * t);
            double sunMean = Rad(280.4665 + 36000.7698 * t);
            double moonMean = Rad(218.3165 + 481267.8813 * t);
            double nutation = -17.20 * Math.Sin(omega) - 1.32 * Math.Sin(2 * sunMean) -
                              0.23 * Math.Sin(2 * moonMean) + 0.21 * Math.Sin(2 * omega);
            double aberration = -20.4898 / r;
            double lambda = theta + (-0.09033 + nutation + aberration) / 3600.0;
            lambda %= 360.0;
            return lambda < 0 ? lambda + 360.0 : lambda;
        }

        private static double Rad(double degrees)
        {
            return degrees * Math.PI / 180.0;
        }

        private static double Series(double[,] terms, double tau)
        {
            double sum = 0;
            int n = terms.GetLength(0);
            for (int i = 0; i < n; i++)
            {
                sum += terms[i, 0] * Math.Cos(terms[i, 1] + terms[i, 2] * tau);
            }
            return sum;
        }

        /// <summary>ΔT = 力学时 − 世界时（秒），Espenak &amp; Meeus 多项式，适用 1900–2150。</summary>
        private static double DeltaT(double y)
        {
            double t;
            if (y < 1920)
            {
                t = y - 1900;
                return -2.79 + 1.494119 * t - 0.0598939 * t * t + 0.0061966 * t * t * t -
                       0.000197 * t * t * t * t;
            }
            if (y < 1941)
            {
                t = y - 1920;
                return 21.20 + 0.84493 * t - 0.076100 * t * t + 0.0020936 * t * t * t;
            }
            if (y < 1961)
            {
                t = y - 1950;
                return 29.07 + 0.407 * t - t * t / 233.0 + t * t * t / 2547.0;
            }
            if (y < 1986)
            {
                t = y - 1975;
                return 45.45 + 1.067 * t - t * t / 260.0 - t * t * t / 718.0;
            }
            if (y < 2005)
            {
                t = y - 2000;
                return 63.86 + 0.3345 * t - 0.060374 * t * t + 0.0017275 * t * t * t +
                       0.000651814 * Math.Pow(t, 4) + 0.00002373599 * Math.Pow(t, 5);
            }
            if (y < 2050)
            {
                t = y - 2000;
                return 62.92 + 0.32217 * t + 0.005589 * t * t;
            }
            double u = (y - 1820) / 100.0;
            return -20 + 32 * u * u - 0.5628 * (2150 - y);
        }

        // VSOP87 地球日心黄经 L0–L5 与日地距离 R0–R1（截断，系数同 Meeus《天文算法》附录 / NREL SPA）。
        private static readonly double[,] L0 =
        {
            { 175347046, 0, 0 }, { 3341656, 4.6692568, 6283.07585 }, { 34894, 4.6261, 12566.1517 },
            { 3497, 2.7441, 5753.3849 }, { 3418, 2.8289, 3.5231 }, { 3136, 3.6277, 77713.7715 },
            { 2676, 4.4181, 7860.4194 }, { 2343, 6.1352, 3930.2097 }, { 1324, 0.7425, 11506.7698 },
            { 1273, 2.0371, 529.691 }, { 1199, 1.1096, 1577.3435 }, { 990, 5.233, 5884.927 },
            { 902, 2.045, 26.298 }, { 857, 3.508, 398.149 }, { 780, 1.179, 5223.694 },
            { 753, 2.533, 5507.553 }, { 505, 4.583, 18849.228 }, { 492, 4.205, 775.523 },
            { 357, 2.92, 0.067 }, { 317, 5.849, 11790.629 }, { 284, 1.899, 796.298 },
            { 271, 0.315, 10977.079 }, { 243, 0.345, 5486.778 }, { 206, 4.806, 2544.314 },
            { 205, 1.869, 5573.143 }, { 202, 2.458, 6069.777 }, { 156, 0.833, 213.299 },
            { 132, 3.411, 2942.463 }, { 126, 1.083, 20.775 }, { 115, 0.645, 0.98 },
            { 103, 0.636, 4694.003 }, { 102, 0.976, 15720.839 }, { 102, 4.267, 7.114 },
            { 99, 6.21, 2146.17 }, { 98, 0.68, 155.42 }, { 86, 5.98, 161000.69 },
            { 85, 1.3, 6275.96 }, { 85, 3.67, 71430.7 }, { 80, 1.81, 17260.15 },
            { 79, 3.04, 12036.46 }, { 75, 1.76, 5088.63 }, { 74, 3.5, 3154.69 },
            { 74, 4.68, 801.82 }, { 70, 0.83, 9437.76 }, { 62, 3.98, 8827.39 },
            { 61, 1.82, 7084.9 }, { 57, 2.78, 6286.6 }, { 56, 4.39, 14143.5 },
            { 56, 3.47, 6279.55 }, { 52, 0.19, 12139.55 }, { 52, 1.33, 1748.02 },
            { 51, 0.28, 5856.48 }, { 49, 0.49, 1194.45 }, { 41, 5.37, 8429.24 },
            { 41, 2.4, 19651.05 }, { 39, 6.17, 10447.39 }, { 37, 6.04, 10213.29 },
            { 37, 2.57, 1059.38 }, { 36, 1.71, 2352.87 }, { 36, 1.78, 6812.77 },
            { 33, 0.59, 17789.85 }, { 30, 0.44, 83996.85 }, { 30, 2.74, 1349.87 },
            { 25, 3.16, 4690.48 }
        };

        private static readonly double[,] L1 =
        {
            { 628331966747, 0, 0 }, { 206059, 2.678235, 6283.07585 }, { 4303, 2.6351, 12566.1517 },
            { 425, 1.59, 3.523 }, { 119, 5.796, 26.298 }, { 109, 2.966, 1577.344 },
            { 93, 2.59, 18849.23 }, { 72, 1.14, 529.69 }, { 68, 1.87, 398.15 },
            { 67, 4.41, 5507.55 }, { 59, 2.89, 5223.69 }, { 56, 2.17, 155.42 },
            { 45, 0.4, 796.3 }, { 36, 0.47, 775.52 }, { 29, 2.65, 7.11 },
            { 21, 5.34, 0.98 }, { 19, 1.85, 5486.78 }, { 19, 4.97, 213.3 },
            { 17, 2.99, 6275.96 }, { 16, 0.03, 2544.31 }, { 16, 1.43, 2146.17 },
            { 15, 1.21, 10977.08 }, { 12, 2.83, 1748.02 }, { 12, 3.26, 5088.63 },
            { 12, 5.27, 1194.45 }, { 12, 2.08, 4694 }, { 11, 0.77, 553.57 },
            { 10, 1.3, 6286.6 }, { 10, 4.24, 1349.87 }, { 9, 2.7, 242.73 },
            { 9, 5.64, 951.72 }, { 8, 5.3, 2352.87 }, { 6, 2.65, 9437.76 },
            { 6, 4.67, 4690.48 }
        };

        private static readonly double[,] L2 =
        {
            { 52919, 0, 0 }, { 8720, 1.0721, 6283.0758 }, { 309, 0.867, 12566.152 },
            { 27, 0.05, 3.52 }, { 16, 5.19, 26.3 }, { 16, 3.68, 155.42 },
            { 10, 0.76, 18849.23 }, { 9, 2.06, 77713.77 }, { 7, 0.83, 775.52 },
            { 5, 4.66, 1577.34 }, { 4, 1.03, 7.11 }, { 4, 3.44, 5573.14 },
            { 3, 5.14, 796.3 }, { 3, 6.05, 5507.55 }, { 3, 1.19, 242.73 },
            { 3, 6.12, 529.69 }, { 3, 0.31, 398.15 }, { 3, 2.28, 553.57 },
            { 2, 4.38, 5223.69 }, { 2, 3.75, 0.98 }
        };

        private static readonly double[,] L3 =
        {
            { 289, 5.844, 6283.076 }, { 35, 0, 0 }, { 17, 5.49, 12566.15 },
            { 3, 5.2, 155.42 }, { 1, 4.72, 3.52 }, { 1, 5.3, 18849.23 },
            { 1, 5.97, 242.73 }
        };

        private static readonly double[,] L4 =
        {
            { 114, 3.142, 0 }, { 8, 4.13, 6283.08 }, { 1, 3.84, 12566.15 }
        };

        private static readonly double[,] L5 =
        {
            { 1, 3.14, 0 }
        };

        private static readonly double[,] R0 =
        {
            { 100013989, 0, 0 }, { 1670700, 3.0984635, 6283.07585 }, { 13956, 3.05525, 12566.1517 },
            { 3084, 5.1985, 77713.7715 }, { 1628, 1.1739, 5753.3849 }, { 1576, 2.8469, 7860.4194 }
        };

        private static readonly double[,] R1 =
        {
            { 103019, 1.10749, 6283.07585 }, { 1721, 1.0644, 12566.1517 }, { 702, 3.142, 0 }
        };
    }
}
