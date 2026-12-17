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

    public const string OpeningBalanceKey = "report_current_account_opening_balance";
    public const string FinalBalanceKey = "report_current_account_final_balance";
    public const string CancelledKey = "report_current_account_cancelled";
    public const string DateKey = "report_current_account_date";
    public const string CustomerKey = "report_current_account_customer";
    public const string DocumentKey = "report_current_account_document";
    public const string NumberKey = "report_current_account_number";
    public const string DebitKey = "report_current_account_debit";
    public const string CreditKey = "report_current_account_credit";
    public const string BalanceKey = "report_current_account_balance";
    public const string TotalKey = "report_current_account_total";
    public const string RelatedDocumentsKey = "report_current_account_related_documents";

    public static string Summary => Get(SummaryKey);

    public static string Detailed => Get(DetailedKey);

    public static string OpeningBalance => Get(OpeningBalanceKey);

    public static string FinalBalance => Get(FinalBalanceKey);

    public static string Cancelled => Get(CancelledKey);

    public static string Date => Get(DateKey);

    public static string Customer => Get(CustomerKey);

    public static string Document => Get(DocumentKey);

    public static string Number => Get(NumberKey);

    public static string Debit => Get(DebitKey);

    public static string Credit => Get(CreditKey);

    public static string Balance => Get(BalanceKey);

    public static string Total => Get(TotalKey);

    public static string RelatedDocuments => Get(RelatedDocumentsKey);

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