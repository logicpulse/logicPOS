using System.Globalization;

namespace LogicPOS.Core;

/// <summary>
/// Formats clock/date labels with the app <see cref="UiCulture"/> (cached), not the OS thread culture.
/// </summary>
public static class UiDateTimeFormat
{
    public static CultureInfo ResolveCulture(string? cultureName = null)
    {
        var name = string.IsNullOrWhiteSpace(cultureName) ? UiCulture.Read(null) : cultureName!;
        try
        {
            var culture = CultureInfo.GetCultureInfo(name);
            if (string.Equals(culture.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return culture;
            }
        }
        catch (CultureNotFoundException)
        {
        }

        return CultureInfo.GetCultureInfo("pt-PT");
    }

    /// <summary>Long date from the culture pattern (e.g. en-US: Monday, November 23, 2026).</summary>
    public static string FormatLongDate(DateTime value, string? cultureName = null)
        => value.ToString("D", ResolveCulture(cultureName));

    /// <summary>24-hour clock time — no AM/PM / «da tarde» for Portuguese or English BO clocks.</summary>
    public static string FormatClockTime(DateTime value, string? cultureName = null)
    {
        _ = cultureName; // culture reserved for future ShortTimePattern; clocks stay 24h.
        return value.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
    }

    /// <summary>Short date of the active culture (en-US <c>M/d/yyyy</c>, pt-PT <c>dd/MM/yyyy</c>).</summary>
    public static string FormatShortDate(DateTime value, string? cultureName = null)
        => value.ToString("d", ResolveCulture(cultureName));

    /// <summary>Short date of the active culture plus a 24-hour clock.</summary>
    public static string FormatShortDateTime(DateTime value, string? cultureName = null, bool seconds = false)
    {
        var culture = ResolveCulture(cultureName);
        var pattern = culture.DateTimeFormat.ShortDatePattern + (seconds ? " HH:mm:ss" : " HH:mm");
        return value.ToString(pattern, culture);
    }

    public static string ShortDatePattern(string? cultureName = null)
        => ResolveCulture(cultureName).DateTimeFormat.ShortDatePattern;

    public static string PeriodPlaceholder(string? cultureName = null)
        => ShortDatePattern(cultureName) + " HH:mm";

    /// <summary>
    /// Parses a period box. The active culture's short pattern wins; day/month orders already typed still parse.
    /// </summary>
    public static bool TryParsePeriod(string? text, out DateTime value, string? cultureName = null)
    {
        value = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var culture = ResolveCulture(cultureName);
        if (DateTime.TryParseExact(
                text.Trim(),
                PeriodPatterns(culture),
                culture,
                DateTimeStyles.AllowWhiteSpaces | DateTimeStyles.AssumeLocal,
                out value))
        {
            return true;
        }

        return DateTime.TryParse(text.Trim(), culture, DateTimeStyles.AllowWhiteSpaces, out value)
            || DateTime.TryParse(text.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out value);
    }

    public static string[] PeriodPatterns(CultureInfo culture)
    {
        var date = culture.DateTimeFormat.ShortDatePattern;
        return
        [
            date + " HH:mm",
            date + " H:mm",
            date,
            "dd/MM/yyyy HH:mm",
            "dd/MM/yyyy H:mm",
            "dd/MM/yyyy",
            "M/d/yyyy HH:mm",
            "M/d/yyyy H:mm",
            "M/d/yyyy",
            "d/M/yyyy HH:mm",
            "d/M/yyyy H:mm",
            "d/M/yyyy"
        ];
    }
}
