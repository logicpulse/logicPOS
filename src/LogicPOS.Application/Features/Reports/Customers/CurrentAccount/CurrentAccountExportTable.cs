using LogicPOS.Application.Features.Reports.Export;

namespace LogicPOS.Application.Features.Reports.Customers.CurrentAccount;

/// <summary>
/// Flat sheet of the detailed current-account statement: the same figures the PDF prints,
/// including each customer's opening balance, running balance and final balance.
/// Per-customer totals and the closing balance stay in <see cref="ExportableReport.Totals"/> so CSV omits them.
/// Company period totals stay there too.
/// </summary>
public static class CurrentAccountExportTable
{
    public static string ReportName => CurrentAccountReportNames.Detailed;

    public static ExportableReport Create(CurrentAccountReportData data)
    {
        var showCustomer = data.ListsAllCustomers;
        var columns = new List<ReportColumn>
        {
            new(CurrentAccountReportNames.Date, ReportValueKind.Date)
        };
        if (showCustomer)
        {
            columns.Add(new ReportColumn(CurrentAccountReportNames.Customer, ReportValueKind.Text));
        }

        columns.Add(new ReportColumn(CurrentAccountReportNames.Document, ReportValueKind.Text));
        columns.Add(new ReportColumn(CurrentAccountReportNames.Number, ReportValueKind.Text));
        columns.Add(new ReportColumn(CurrentAccountReportNames.RelatedDocuments, ReportValueKind.Text));
        columns.Add(new ReportColumn(CurrentAccountReportNames.Debit, ReportValueKind.Currency));
        columns.Add(new ReportColumn(CurrentAccountReportNames.Credit, ReportValueKind.Currency));
        columns.Add(new ReportColumn(CurrentAccountReportNames.Balance, ReportValueKind.Currency));

        var rows = new List<IReadOnlyList<ReportCell>>();
        var totals = new List<IReadOnlyList<ReportCell>>();
        foreach (var section in data.Sections ?? [])
        {
            rows.Add(Line(
                showCustomer,
                date: null,
                section.CustomerName,
                CurrentAccountReportNames.OpeningBalance,
                number: string.Empty,
                related: string.Empty,
                debit: null,
                credit: null,
                section.OpeningBalance));

            foreach (var transaction in section.Transactions ?? [])
            {
                var document = transaction.IsCancelled
                    ? $"{transaction.Designation} ({CurrentAccountReportNames.Cancelled})"
                    : transaction.Designation;
                rows.Add(Line(
                    showCustomer,
                    transaction.Date,
                    transaction.CustomerName,
                    document,
                    transaction.DocumentNumber,
                    transaction.RelatedDocuments,
                    transaction.Debit,
                    transaction.Credit,
                    transaction.Balance));
            }

            totals.Add(Line(
                showCustomer,
                date: null,
                section.CustomerName,
                CurrentAccountReportNames.Total,
                number: string.Empty,
                related: string.Empty,
                section.TotalDebit,
                section.TotalCredit,
                balance: null));
            totals.Add(Line(
                showCustomer,
                date: null,
                section.CustomerName,
                CurrentAccountReportNames.FinalBalance,
                number: string.Empty,
                related: string.Empty,
                debit: null,
                credit: null,
                section.FinalBalance));
        }

        var customerName = data.ListsAllCustomers ? null : data.Customer?.Name;
        var filter = customerName is null
            ? $"Filtro: [ Data inicial '{data.StartDate:yyyy-MM-dd}' , Data Final: '{data.EndDate:yyyy-MM-dd}' ]"
            : $"Filtro: [ Data inicial '{data.StartDate:yyyy-MM-dd}' , Data Final: '{data.EndDate:yyyy-MM-dd}' , '{customerName}']";

        return new ExportableReport
        {
            Title = CurrentAccountReportNames.Detailed,
            CompanyLines = ReportCompanyHeader.Lines(data.Company),
            Filters = [filter],
            Columns = columns,
            Rows = rows,
            Totals = totals.Concat(
            [
                Total(showCustomer, "Número Total de Registos no Período", ReportCell.Number(data.Transactions?.Count ?? CountMovements(data))),
                Total(showCustomer, "Valor Total de Crédito no Período", ReportCell.Currency(data.PeriodTotalCredit)),
                Total(showCustomer, "Valor Total de Débito no Período", ReportCell.Currency(data.PeriodTotalDebit)),
                Total(showCustomer, "Saldo Total no Período", ReportCell.Currency(data.PeriodTotalBalance))
            ]).ToList()
        };
    }

    private static int CountMovements(CurrentAccountReportData data) =>
        (data.Sections ?? []).Sum(section => section.Transactions?.Count ?? 0);

    private static IReadOnlyList<ReportCell> Line(
        bool showCustomer,
        DateTime? date,
        string? customer,
        string document,
        string? number,
        string? related,
        decimal? debit,
        decimal? credit,
        decimal? balance)
    {
        var cells = new List<ReportCell>
        {
            date is null ? ReportCell.Text(string.Empty) : ReportCell.Date(date.Value)
        };
        if (showCustomer)
        {
            cells.Add(ReportCell.Text(customer));
        }

        cells.Add(ReportCell.Text(document));
        cells.Add(ReportCell.Text(number));
        cells.Add(ReportCell.Text(related));
        cells.Add(MoneyOrBlank(debit));
        cells.Add(MoneyOrBlank(credit));
        cells.Add(MoneyOrBlank(balance));
        return cells;
    }

    private static IReadOnlyList<ReportCell> Total(bool showCustomer, string label, ReportCell value)
    {
        var cells = new List<ReportCell> { ReportCell.Text(string.Empty) };
        if (showCustomer)
        {
            cells.Add(ReportCell.Text(string.Empty));
        }

        cells.Add(ReportCell.Text(label));
        cells.Add(ReportCell.Text(string.Empty));
        cells.Add(ReportCell.Text(string.Empty));
        cells.Add(ReportCell.Text(string.Empty));
        cells.Add(ReportCell.Text(string.Empty));
        cells.Add(value);
        return cells;
    }

    private static ReportCell MoneyOrBlank(decimal? value) =>
        value is null ? ReportCell.Text(string.Empty) : ReportCell.Currency(value.Value);
}
