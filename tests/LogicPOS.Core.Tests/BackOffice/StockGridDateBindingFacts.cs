using System.Globalization;
using Avalonia.Data;
using LogicPOS.App.Views;
using LogicPOS.Core;

namespace LogicPOS.Core.Tests.BackOffice;

public sealed class StockGridDateBindingFacts
{
    [Fact]
    public void Date_columns_do_not_write_the_formatted_text_back()
    {
        foreach (var path in new[] { "Date", "PurchaseDate", "UpdatedAt" })
        {
            var binding = StockGridColumnBinding.Create(path);
            Assert.Equal(BindingMode.OneWay, binding.Mode);
            Assert.False(string.IsNullOrEmpty(binding.StringFormat));
        }

        try
        {
            AssertCultureFormat("pt-PT");
            AssertCultureFormat("en-US");
        }
        finally
        {
            UiCulture.SetCachedForTests(null);
        }
    }

    private static void AssertCultureFormat(string cultureName)
    {
        UiCulture.SetCachedForTests(cultureName);
        var pattern = CultureInfo.GetCultureInfo(cultureName).DateTimeFormat.ShortDatePattern;
        Assert.Equal("{0:" + pattern + "}", StockGridColumnBinding.Format("Date"));
        Assert.Equal("{0:" + pattern + " HH:mm}", StockGridColumnBinding.Format("UpdatedAt"));
    }

    [Fact]
    public void en_US_parse_of_dd_MM_yyyy_swaps_day_and_month_forever()
    {
        var june5 = new DateTime(2026, 6, 5);
        var culture = CultureInfo.GetCultureInfo("en-US");
        var seen = new HashSet<DateTime>();
        var current = june5;
        var steps = 0;
        while (steps < 6 && seen.Add(current))
        {
            var text = current.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
            current = DateTime.Parse(text, culture);
            steps++;
        }

        Assert.Equal(2, seen.Count);
        Assert.Contains(new DateTime(2026, 5, 6), seen);
        Assert.Contains(june5, seen);
        Assert.True(steps >= 2);
    }
}
