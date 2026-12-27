using System;
using System.Collections.Generic;
using System.Globalization;

/// <summary>What a Chinese calendar writes below a day: the festival, the solar term, or the day of the lunar month.</summary>
static class Lunar
{
    static readonly ChineseLunisolarCalendar calendar = new ChineseLunisolarCalendar();
    static readonly string[] months = { "正月", "二月", "三月", "四月", "五月", "六月", "七月", "八月", "九月", "十月", "冬月", "腊月" };
    static readonly string[] digits = { "", "一", "二", "三", "四", "五", "六", "七", "八", "九", "十" };

    /// <summary>The solar terms, one for each 15 degrees that the sun moves on, from the winter solstice.</summary>
    static readonly string[] terms =
    {
        "冬至", "小寒", "大寒", "立春", "雨水", "惊蛰", "春分", "清明", "谷雨", "立夏", "小满", "芒种",
        "夏至", "小暑", "大暑", "立秋", "处暑", "白露", "秋分", "寒露", "霜降", "立冬", "小雪", "大雪",
    };

    static readonly Dictionary<(int Month, int Day), string> festivals = new Dictionary<(int, int), string>
    {
        [(1, 1)] = "元旦", [(2, 14)] = "情人节", [(3, 8)] = "妇女节", [(5, 1)] = "劳动节", [(5, 4)] = "青年节", [(6, 1)] = "儿童节",
        [(7, 1)] = "建党节", [(8, 1)] = "建军节", [(9, 10)] = "教师节", [(10, 1)] = "国庆节", [(12, 25)] = "圣诞节",
    };

    static readonly Dictionary<(int Month, int Day), string> lunarFestivals = new Dictionary<(int, int), string>
    {
        [(1, 1)] = "春节", [(1, 15)] = "元宵节", [(5, 5)] = "端午节", [(7, 7)] = "七夕", [(8, 15)] = "中秋节", [(9, 9)] = "重阳节", [(12, 8)] = "腊八节",
    };

    /// <summary>
    /// The days on which a term begins so close to midnight that the calculation below, which is right to about
    /// a quarter of an hour, takes the day before or after. Found by comparing it with an almanac for 1901 to 2100.
    /// </summary>
    static readonly Dictionary<DateTime, int> nearMidnight = new Dictionary<DateTime, int>
    {
        [new DateTime(1912, 10, 9)] = 19, [new DateTime(1917, 12, 8)] = 23, [new DateTime(1923, 2, 19)] = 4, [new DateTime(1945, 11, 22)] = 22,
        [new DateTime(1947, 2, 4)] = 3, [new DateTime(1948, 3, 5)] = 5, [new DateTime(1950, 4, 20)] = 8, [new DateTime(1951, 12, 23)] = 0,
        [new DateTime(1979, 1, 20)] = 2, [new DateTime(2014, 3, 6)] = 5, [new DateTime(2016, 7, 7)] = 13, [new DateTime(2040, 10, 8)] = 19,
        [new DateTime(2047, 3, 6)] = 5, [new DateTime(2051, 3, 20)] = 6, [new DateTime(2082, 1, 20)] = 2, [new DateTime(2084, 6, 5)] = 11,
    };

    /// <summary>Windows only knows the lunar months of these years.</summary>
    static bool IsKnown(DateTime day) => day >= calendar.MinSupportedDateTime && day < calendar.MaxSupportedDateTime.Date;

    /// <summary>The month and day of the lunar calendar, and whether the month is a second one of its number.</summary>
    internal static (int Month, int Day, bool IsLeap) Read(DateTime day)
    {
        int year = calendar.GetYear(day), month = calendar.GetMonth(day), leap = calendar.GetLeapMonth(year);
        // The months are counted on, so from the leap month on the number is one too high.
        return (leap > 0 && month >= leap ? month - 1 : month, calendar.GetDayOfMonth(day), leap > 0 && month == leap);
    }

    static string MonthName((int Month, int Day, bool IsLeap) lunar) => (lunar.IsLeap ? "闰" : "") + months[lunar.Month - 1];

    static string DayName(int day)
    {
        if (day == 20) return "二十";
        if (day == 30) return "三十";
        return (day <= 10 ? "初" : day < 20 ? "十" : "廿") + digits[day <= 10 ? day : day % 10];
    }

    /// <summary>The whole lunar date, such as 冬月二十, or null.</summary>
    public static string DateOf(DateTime day)
    {
        if (!IsKnown(day)) return null;
        var lunar = Read(day);
        return MonthName(lunar) + DayName(lunar.Day);
    }

    /// <summary>What to write below a day, in at most three characters or, for a leap month, that month's name. Null if nothing is known.</summary>
    public static string Below(DateTime day)
    {
        if (!IsKnown(day)) return null;
        var lunar = Read(day);
        // The last day of the year is the 29th or the 30th.
        if (calendar.GetYear(day.AddDays(1)) != calendar.GetYear(day)) return "除夕";
        if (!lunar.IsLeap && lunarFestivals.TryGetValue((lunar.Month, lunar.Day), out string festival)) return festival;
        if (festivals.TryGetValue((day.Month, day.Day), out festival)) return festival;
        int term = TermOn(day);
        if (term >= 0) return terms[term];
        return lunar.Day == 1 ? MonthName(lunar) : DayName(lunar.Day);
    }

    /// <summary>The number of the solar term that begins on a day in China, or -1.</summary>
    internal static int TermOn(DateTime day)
    {
        if (nearMidnight.TryGetValue(day, out int known)) return known;
        int before = (int)(SunAt(day) / 15), after = (int)(SunAt(day.AddDays(1)) / 15);
        if (before == after) return -1;
        int term = (after + 6) % 24;
        bool isOther(int days) => nearMidnight.TryGetValue(day.AddDays(days), out int there) && there == term;
        return isOther(-1) || isOther(1) ? -1 : term;
    }

    /// <summary>How far the sun is on its way through the year at midnight in China, from 0 to 360 degrees. After Meeus, Astronomical Algorithms, chapter 25.</summary>
    static double SunAt(DateTime day)
    {
        const double ChinaIsAhead = 8 / 24.0;
        double t = ((day - new DateTime(2000, 1, 1)).TotalDays - 0.5 - ChinaIsAhead + ClockError(day.Year) / 86400) / 36525;
        double Sin(double degrees) => Math.Sin(degrees * Math.PI / 180);
        double Cos(double degrees) => Math.Cos(degrees * Math.PI / 180);
        double mean = 280.46646 + 36000.76983 * t + 0.0003032 * t * t;
        double anomaly = 357.52911 + 35999.05029 * t - 0.0001537 * t * t;
        double centre = (1.914602 - 0.004817 * t - 0.000014 * t * t) * Sin(anomaly) + (0.019993 - 0.000101 * t) * Sin(2 * anomaly) + 0.000289 * Sin(3 * anomaly);
        double planets = 0.00134 * Cos(153.23 + 22518.7541 * t) + 0.00154 * Cos(216.57 + 45037.5082 * t) + 0.002 * Cos(312.69 + 32964.3577 * t)
            + 0.00179 * Sin(350.74 + 445267.1142 * t) + 0.00178 * Sin(251.39 + 20.2 * t);
        double apparent = mean + centre + planets - 0.00569 - 0.00478 * Sin(125.04 - 1934.136 * t);
        return (apparent % 360 + 360) % 360;
    }

    /// <summary>About how many seconds the turning earth is behind an even clock.</summary>
    static double ClockError(int year)
    {
        if (year < 1961) return 29.07 + 0.407 * (year - 1950);
        if (year < 2005) return 45 + (year - 1961) * 0.7;
        double t = year - 2000;
        return 62.92 + 0.32217 * t + 0.005589 * t * t;
    }
}
