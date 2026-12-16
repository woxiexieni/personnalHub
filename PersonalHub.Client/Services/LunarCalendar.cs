using System;
using System.Globalization;

namespace PersonalHub.Client.Services
{
    /// <summary>
    /// 轻量农历/节气/节日工具：纯计算，无第三方依赖，给日历格子显示小字用。
    /// 数据表是通行的 1900~2100 农历压缩表（每年一个 16 位整数，位编码大小月/闰月）。
    /// 节气用 1900 基准 + 回归年长度的近似公式（1900~2100 误差在 1 天内）。
    /// </summary>
    public static class LunarCalendar
    {
        private static readonly DateTime BaseDate = new DateTime(1900, 1, 31);
        private const int MinYear = 1900;
        private const int MaxYear = 2100;

        // 每年农历信息：低 4 位=闰几月(0=无闰)，bit16=闰月天数(1=30/0=29)，
        // bit15..bit4=12 个普通月的天数(1=30/0=29)。
        private static readonly int[] LunarInfo =
        {
            0x04bd8,0x04ae0,0x0a570,0x054d5,0x0d260,0x0d950,0x16554,0x056a0,0x09ad0,0x055d2,//1900-1909
            0x04ae0,0x0a5b6,0x0a4d0,0x0d250,0x1d255,0x0b540,0x0d6a0,0x0ada2,0x095b0,0x14977,//1910-1919
            0x04970,0x0a4b0,0x0b4b5,0x06a50,0x06d40,0x1ab54,0x02b60,0x09570,0x052f2,0x04970,//1920-1929
            0x06566,0x0d4a0,0x0ea50,0x06e95,0x05ad0,0x02b60,0x186e3,0x092e0,0x1c8d7,0x0c950,//1930-1939
            0x0d4a0,0x1d8a6,0x0b550,0x056a0,0x1a5b4,0x025d0,0x092d0,0x0d2b2,0x0a950,0x0b557,//1940-1949
            0x06ca0,0x0b550,0x15355,0x04da0,0x0a5d0,0x14573,0x052d0,0x0a9a8,0x0e950,0x06aa0,//1950-1959
            0x0aea6,0x0ab50,0x04b60,0x0aae4,0x0a570,0x05260,0x0f263,0x0d950,0x05b57,0x056a0,//1960-1969
            0x096d0,0x04dd5,0x04ad0,0x0a4d0,0x0d4d4,0x0d250,0x0d558,0x0b540,0x0b5a0,0x195a6,//1970-1979
            0x095b0,0x049b0,0x0a974,0x0a4b0,0x0b27a,0x06a50,0x06d40,0x0af46,0x0ab60,0x09570,//1980-1989
            0x04af5,0x04970,0x064b0,0x074a3,0x0ea50,0x06b58,0x05ac0,0x0ab60,0x096d5,0x092e0,//1990-1999
            0x0c960,0x0d954,0x0d4a0,0x0da50,0x07552,0x056a0,0x0abb7,0x025d0,0x092d0,0x0cab5,//2000-2009
            0x0a950,0x0b4a0,0x0baa4,0x0ad50,0x055d9,0x04ba0,0x0a5b0,0x15176,0x052b0,0x0a930,//2010-2019
            0x07954,0x06aa0,0x0ad50,0x05b52,0x04b60,0x0a6e6,0x0a4e0,0x0d260,0x0ea65,0x0d530,//2020-2029
            0x05aa0,0x076a3,0x096d0,0x04bd7,0x04ad0,0x0a4d0,0x1d0b6,0x0d250,0x0d520,0x0dd45,//2030-2039
            0x0b5a0,0x056d0,0x055b2,0x049b0,0x0a577,0x0a4b0,0x0aa50,0x1b255,0x06d20,0x0ada0,//2040-2049
            0x14b63,0x09370,0x049f8,0x04970,0x064b0,0x168a6,0x0ea50,0x06b20,0x1a6c4,0x0aae0,//2050-2059
            0x0a2e0,0x0d2e3,0x0c960,0x0d557,0x0d4a0,0x0da50,0x05d55,0x056a0,0x0a6d0,0x055d4,//2060-2069
            0x052d0,0x0a9b8,0x0a950,0x0b4a0,0x0b6a6,0x0ad50,0x055a0,0x0aba4,0x0a5b0,0x052b0,//2070-2079
            0x0b273,0x06930,0x07337,0x06aa0,0x0ad50,0x14b55,0x04b60,0x0a570,0x054e4,0x0d160,//2080-2089
            0x0e968,0x0d520,0x0daa0,0x16aa6,0x056d0,0x04ae0,0x0a9d4,0x0a2d0,0x0d150,0x0f252,//2090-2099
            0x0d520 //2100
        };

        // 24 节气相对 1900-01-06 02:05 的分钟偏移，顺序：小寒、大寒、立春……
        private static readonly double[] TermInfo =
        {
            0, 21208, 42467, 63836, 85337, 107014, 128867, 150921,
            173149, 195551, 218072, 240693, 263343, 285989, 308563, 331033,
            353350, 375494, 397447, 419210, 440795, 462224, 483532, 504758
        };

        private static readonly string[] TermNames =
        {
            "小寒","大寒","立春","雨水","惊蛰","春分","清明","谷雨","立夏","小满","芒种","夏至",
            "小暑","大暑","立秋","处暑","白露","秋分","寒露","霜降","立冬","小雪","大雪","冬至"
        };

        private static readonly string[] MonthNames =
            { "正月", "二月", "三月", "四月", "五月", "六月", "七月", "八月", "九月", "十月", "冬月", "腊月" };

        private static readonly string[] DayNames =
        {
            "初一","初二","初三","初四","初五","初六","初七","初八","初九","初十",
            "十一","十二","十三","十四","十五","十六","十七","十八","十九","二十",
            "廿一","廿二","廿三","廿四","廿五","廿六","廿七","廿八","廿九","三十"
        };

        public sealed class LunarDate
        {
            public int Year { get; init; }
            public int Month { get; init; }
            public int Day { get; init; }
            public bool IsLeap { get; init; }
        }

        private static int LeapMonth(int y) => LunarInfo[y - MinYear] & 0x0f;

        private static int LeapDays(int y)
        {
            if (LeapMonth(y) == 0) return 0;
            return (LunarInfo[y - MinYear] & 0x10000) != 0 ? 30 : 29;
        }

        private static int MonthDays(int y, int m)
            => (LunarInfo[y - MinYear] & (0x10000 >> m)) != 0 ? 30 : 29;

        private static int YearDays(int y)
        {
            int sum = 348;
            for (int bit = 0x8000; bit > 0x8; bit >>= 1)
                if ((LunarInfo[y - MinYear] & bit) != 0) sum++;
            return sum + LeapDays(y);
        }

        public static LunarDate SolarToLunar(DateTime solar)
        {
            int year = Math.Clamp(solar.Year, MinYear, MaxYear);
            int offset = (int)(solar.Date - BaseDate).TotalDays;
            int temp = 0;

            for (year = MinYear; year < MaxYear && offset > 0; year++)
            {
                temp = YearDays(year);
                offset -= temp;
            }
            if (offset < 0) { offset += temp; year--; }

            int leap = LeapMonth(year);
            bool isLeap = false;
            int month;
            for (month = 1; month < 13 && offset > 0; month++)
            {
                if (leap > 0 && month == leap + 1 && !isLeap)
                {
                    month--;
                    isLeap = true;
                    temp = LeapDays(year);
                }
                else
                {
                    temp = MonthDays(year, month);
                }
                if (isLeap && month == leap + 1) isLeap = false;
                offset -= temp;
            }
            if (offset == 0 && leap > 0 && month == leap + 1)
            {
                if (isLeap) isLeap = false;
                else { isLeap = true; month--; }
            }
            if (offset < 0) { offset += temp; month--; }

            return new LunarDate
            {
                Year = year,
                Month = Math.Clamp(month, 1, 12),
                Day = Math.Clamp(offset + 1, 1, 30),
                IsLeap = isLeap,
            };
        }

        /// <summary>节气（当天是节气则返回名字，否则 null）。</summary>
        public static string? SolarTerm(DateTime day)
        {
            int year = day.Year;
            if (year < MinYear || year > MaxYear) return null;
            for (int n = 0; n < 24; n++)
            {
                double ms = 31556925974.7 * (year - MinYear) + TermInfo[n] * 60000;
                var termDay = new DateTime(1900, 1, 6, 2, 5, 0).AddMilliseconds(ms).Date;
                if (termDay == day.Date) return TermNames[n];
            }
            return null;
        }

        /// <summary>公历节日。</summary>
        public static string? SolarFestival(DateTime day)
        {
            string key = day.Month + "-" + day.Day;
            return key switch
            {
                "1-1" => "元旦",
                "2-14" => "情人节",
                "3-8" => "妇女节",
                "3-12" => "植树节",
                "4-1" => "愚人节",
                "5-1" => "劳动节",
                "5-4" => "青年节",
                "6-1" => "儿童节",
                "7-1" => "建党节",
                "8-1" => "建军节",
                "9-10" => "教师节",
                "10-1" => "国庆节",
                "10-31" => "万圣节",
                "12-13" => "国家公祭日",
                "12-20" => "澳门回归",
                "12-24" => "平安夜",
                "12-25" => "圣诞节",
                _ => null,
            };
        }

        /// <summary>农历节日（不含除夕，除夕按腊月最后一天单独判断）。</summary>
        public static string? LunarFestival(LunarDate lunar)
        {
            if (lunar.IsLeap) return null;
            string key = lunar.Month + "-" + lunar.Day;
            return key switch
            {
                "1-1" => "春节",
                "1-15" => "元宵节",
                "5-5" => "端午节",
                "7-7" => "七夕",
                "7-15" => "中元节",
                "8-15" => "中秋节",
                "9-9" => "重阳节",
                "12-8" => "腊八节",
                _ => null,
            };
        }

        /// <summary>农历月的中文（如"冬月""腊月"），闰月加"闰"。</summary>
        public static string MonthText(LunarDate lunar)
            => (lunar.IsLeap ? "闰" : string.Empty) +
               MonthNames[Math.Clamp(lunar.Month - 1, 0, 11)];

        /// <summary>
        /// 格子小字：节日/节气优先；农历初一显示月份名（如"冬月"），其余显示"初八/廿三"。
        /// </summary>
        public static string SmallLabel(DateTime day)
        {
            var lunar = SolarToLunar(day);
            string? festival = SolarFestival(day) ?? LunarFestival(lunar);
            if (festival is not null) return festival;
            string? term = SolarTerm(day);
            if (term is not null) return term;
            return lunar.Day == 1 ? MonthText(lunar) : DayNames[Math.Clamp(lunar.Day - 1, 0, 29)];
        }

        /// <summary>完整农历描述，如"农历十一月初八"。</summary>
        public static string FullLabel(DateTime day)
        {
            var lunar = SolarToLunar(day);
            return "农历" + MonthText(lunar) + DayNames[Math.Clamp(lunar.Day - 1, 0, 29)];
        }

        /// <summary>ISO 周数（周一为一周起点，与截图"第51周"口径一致）。</summary>
        public static int WeekOfYear(DateTime day) => ISOWeek.GetWeekOfYear(day);
    }
}
