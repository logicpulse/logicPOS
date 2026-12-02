namespace LogicPOS.Core.BackOffice;

/// <summary>
/// Default filter ranges: the whole current month for reports, the whole current year for lists that open on the year.
/// </summary>
public static class DefaultPeriods
{
    public static (DateTime Start, DateTime End) Month(DateTime day)
    {
        var start = new DateTime(day.Year, day.Month, 1);
        var last = DateTime.DaysInMonth(day.Year, day.Month);
        return (start, new DateTime(day.Year, day.Month, last, 23, 59, 59));
    }

    public static (DateTime Start, DateTime End) Year(DateTime day)
        => (new DateTime(day.Year, 1, 1), EndOfDay(new DateTime(day.Year, 12, 31)));

    /// <summary>One month back through the end of <paramref name="day"/>, so a movement saved that day stays inside.</summary>
    public static (DateTime Start, DateTime End) MonthThroughToday(DateTime day)
        => (day.Date.AddMonths(-1), EndOfDay(day));

    public static DateTime EndOfDay(DateTime day)
        => day.Date.AddDays(1).AddSeconds(-1);

    /// <summary>First instant after the inclusive end calendar day. Midnight and 23:59:59 both cover that whole day.</summary>
    public static DateTime ExclusiveEnd(DateTime end)
        => end.Date.AddDays(1);

    /// <summary>True when <paramref name="moment"/> falls on a calendar day of the inclusive period.</summary>
    public static bool Includes(DateTime start, DateTime end, DateTime moment)
        => moment >= start.Date && moment < ExclusiveEnd(end);
}
