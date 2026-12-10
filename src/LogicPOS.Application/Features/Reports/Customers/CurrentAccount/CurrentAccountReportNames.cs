using System.Globalization;
using System.Resources;

namespace LogicPOS.Application.Features.Reports.Customers.CurrentAccount;

/// <summary>
/// Menu and PDF titles for the two current-account reports.
/// The culture is <see cref="CultureInfo.CurrentUICulture"/>.
/// </summary>
public static class CurrentAccountReportNames
{
    public const string SummaryKey = "report_customer_balance_summary";
    public const string DetailedKey = "report_customer_balance_details";

    private static readonly ResourceManager Resources = new(
        "LogicPOS.Application.Features.Reports.Customers.CurrentAccount.CurrentAccountReportNames",
        typeof(CurrentAccountReportNames).Assembly);

    public static string Summary => Get(SummaryKey);

    public static string Detailed => Get(DetailedKey);

    public static string PdfFileName(bool detailed)
    {
        var name = detailed ? Detailed : Summary;
        foreach (var character in Path.GetInvalidFileNameChars())
        {
            name = name.Replace(character, '_');
        }

        return name.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) ? name : name + ".pdf";
    }

    public static string Get(string key)
    {
        var text = Resources.GetString(key, CultureInfo.CurrentUICulture);
        return string.IsNullOrWhiteSpace(text) ? key : text;
    }
}