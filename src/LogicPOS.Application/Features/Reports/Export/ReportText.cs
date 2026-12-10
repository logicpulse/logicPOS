using System.Globalization;
using System.Resources;
using LogicPOS.Globalization;

namespace LogicPOS.Application.Features.Reports.Export;

/// <summary>Report titles and column headers from the shared RESX.</summary>
internal static class ReportText
{
    private static readonly ResourceManager Resources = new(
        "LogicPOS.Application.Localization.Resx",
        typeof(ReportText).Assembly);

    public static string Get(string key)
    {
        var text = Resources.GetString(key, CultureInfo.CurrentUICulture);
        return string.IsNullOrWhiteSpace(text) ? key : text;
    }
}
