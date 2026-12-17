using System.Globalization;
using LogicPOS.Application.Features.Reports.Customers.CurrentAccount;

namespace LogicPOS.Core.BackOffice;

/// <summary>One printed line of the detailed current-account statement.</summary>
public sealed record CurrentAccountStatementLine(
    Guid? DocumentId,
    DateTime? Date,
    string Customer,
    string Document,
    string Number,
    string RelatedDocuments,
    decimal? Debit,
    decimal? Credit,
    decimal? Balance,
    bool IsCancelled,
    bool IsSummary);

/// <summary>
/// Flattens the statement into the lines the PDF prints: per customer the opening balance, the movements,
/// the total and the final balance, then the company total when several customers are listed.
/// Shared by the current-account window and the local report listing so both show the same figures.
/// </summary>
public static class CurrentAccountStatementRows
{
    public static List<CurrentAccountStatementLine> Build(CurrentAccountReportData data)
    {
        var lines = new List<CurrentAccountStatementLine>();
        foreach (var section in data.Sections)
        {
            lines.Add(Summary(section.CustomerName, CurrentAccountReportNames.OpeningBalance, null, null, section.OpeningBalance));
            foreach (var item in section.Transactions)
            {
                var document = item.IsCancelled
                    ? $"{item.Designation} ({CurrentAccountReportNames.Cancelled})"
                    : item.Designation;
                lines.Add(new CurrentAccountStatementLine(
                    item.DocumentId,
                    item.Date,
                    item.CustomerName,
                    document,
                    item.DocumentNumber,
                    item.RelatedDocuments,
                    item.Debit,
                    item.Credit,
                    item.Balance,
                    item.IsCancelled,
                    IsSummary: false));
            }

            lines.Add(Summary(section.CustomerName, CurrentAccountReportNames.Total, section.TotalDebit, section.TotalCredit, null));
            lines.Add(Summary(section.CustomerName, CurrentAccountReportNames.FinalBalance, null, null, section.FinalBalance));
        }

        if (data.ListsAllCustomers && data.Sections.Count > 1)
        {
            lines.Add(Summary(string.Empty, CurrentAccountReportNames.Total, data.PeriodTotalDebit, data.PeriodTotalCredit, null));
            lines.Add(Summary(string.Empty, CurrentAccountReportNames.FinalBalance, null, null, data.PeriodTotalBalance));
        }

        return lines;
    }

    /// <summary>Columns of the current-account window, in statement order.</summary>
    public static IReadOnlyList<(string Header, string Key)> Columns() =>
    [
        (CurrentAccountReportNames.Date, "Date"),
        (CurrentAccountReportNames.Customer, "Customer"),
        (CurrentAccountReportNames.Document, "Document"),
        (CurrentAccountReportNames.Number, "Number"),
        (CurrentAccountReportNames.RelatedDocuments, "RelatedDocuments"),
        (CurrentAccountReportNames.Debit, "Debit"),
        (CurrentAccountReportNames.Credit, "Credit"),
        (CurrentAccountReportNames.Balance, "Balance")
    ];

    /// <summary>Window rows for the statement, keyed like <see cref="Columns"/>.</summary>
    public static List<ListingRow> ListingRows(CurrentAccountReportData data) =>
        Build(data).Select(line => new ListingRow
        {
            Id = line.DocumentId ?? Guid.Empty,
            CanDelete = false,
            Values = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["Date"] = line.Date is DateTime date ? UiDateTimeFormat.FormatShortDate(date) : string.Empty,
                ["Customer"] = line.Customer,
                ["Document"] = line.Document,
                ["Number"] = line.Number,
                ["RelatedDocuments"] = line.RelatedDocuments,
                ["Debit"] = Money(line.Debit),
                ["Credit"] = Money(line.Credit),
                ["Balance"] = Money(line.Balance)
            }
        }).ToList();

    private static string Money(decimal? value) =>
        value is decimal amount ? amount.ToString("0.00", CultureInfo.CurrentCulture) : string.Empty;

    private static CurrentAccountStatementLine Summary(string customer, string label, decimal? debit, decimal? credit, decimal? balance) =>
        new(null, null, customer, label, string.Empty, string.Empty, debit, credit, balance, IsCancelled: false, IsSummary: true);
}
