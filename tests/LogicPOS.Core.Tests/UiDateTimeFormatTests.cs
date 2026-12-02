using System.Globalization;
using LogicPOS.Core;

namespace LogicPOS.Core.Tests;

[Collection(UiCultureCollection.Name)]
public sealed class UiDateTimeFormatTests
{
    [Theory]
    [InlineData("en-US")]
    [InlineData("pt-PT")]
    [InlineData("pt-AO")]
    public void Long_date_uses_culture_pattern_not_fixed_portuguese_de(string cultureName)
    {
        var stamp = new DateTime(2026, 11, 23, 15, 30, 0);
        var text = UiDateTimeFormat.FormatLongDate(stamp, cultureName);
        var culture = CultureInfo.GetCultureInfo(cultureName);
        Assert.Equal(stamp.ToString("D", culture), text);
        if (culture.TwoLetterISOLanguageName == "en")
        {
            Assert.DoesNotContain(" de ", text, StringComparison.Ordinal);
            Assert.Contains("November", text, StringComparison.OrdinalIgnoreCase);
        }
        else
        {
            Assert.Contains("de", text, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("pt-PT")]
    [InlineData("pt-AO")]
    public void Clock_time_is_24_hour_without_am_pm_or_da_tarde(string cultureName)
    {
        var stamp = new DateTime(2026, 11, 23, 15, 30, 45);
        var text = UiDateTimeFormat.FormatClockTime(stamp, cultureName);
        Assert.Equal("15:30:45", text);
        Assert.DoesNotContain("pm", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("am", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("tarde", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("tt", text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Short_date_follows_en_us_and_pt_pt()
    {
        var day = new DateTime(2026, 12, 2);
        Assert.Equal("12/2/2026", UiDateTimeFormat.FormatShortDate(day, "en-US"));
        Assert.Equal("M/d/yyyy", UiDateTimeFormat.ShortDatePattern("en-US"));
        Assert.Equal("02/12/2026", UiDateTimeFormat.FormatShortDate(day, "pt-PT"));
        Assert.Equal("dd/MM/yyyy", UiDateTimeFormat.ShortDatePattern("pt-PT"));
    }

    [Fact]
    public void Period_text_roundtrips_in_the_active_culture()
    {
        var stamp = new DateTime(2026, 12, 2, 15, 4, 0);
        var en = UiDateTimeFormat.FormatShortDateTime(stamp, "en-US");
        var pt = UiDateTimeFormat.FormatShortDateTime(stamp, "pt-PT");
        Assert.Equal("12/2/2026 15:04", en);
        Assert.Equal("02/12/2026 15:04", pt);
        Assert.True(UiDateTimeFormat.TryParsePeriod(en, out var enParsed, "en-US"));
        Assert.True(UiDateTimeFormat.TryParsePeriod(pt, out var ptParsed, "pt-PT"));
        Assert.Equal(stamp, enParsed);
        Assert.Equal(stamp, ptParsed);
        Assert.Equal(12, enParsed.Month);
        Assert.Equal(12, ptParsed.Month);
    }
}
