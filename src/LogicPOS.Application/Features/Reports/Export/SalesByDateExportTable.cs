using LogicPOS.Application.Features.Reports.Customers.CurrentAccount;
using LogicPOS.Application.Features.Reports.SalesByDate;
using LogicPOS.Globalization;
using LogicPOS.Shared.Features.Company;

namespace LogicPOS.Application.Features.Reports.Export;

/// <summary>Flat table of «Vendas por dia», the same figures the PDF shows, without logo or page breaks.</summary>
public static class SalesByDateExportTable
{
    public static string ReportName => ReportText.Get(ResourceNames.REPORT_SALES_PER_DATE);

    public static ExportableReport Create(SalesByDateReportData data)
    {
        var sales = data.Sales ?? [];
        return new ExportableReport
        {
            Title = ReportName,
            CompanyLines = ReportCompanyHeader.Lines(data.Company),
            Filters = [FilterLine(data.StartDate, data.EndDate)],
            Columns =
            [
                new ReportColumn(ReportText.Get(ResourceNames.GLOBAL_DOCUMENT_NUMBER), ReportValueKind.Text),
                new ReportColumn(CurrentAccountReportNames.Date, ReportValueKind.Date),
                new ReportColumn(ReportText.Get(ResourceNames.GLOBAL_NAME), ReportValueKind.Text),
                new ReportColumn(ReportText.Get(ResourceNames.GLOBAL_FISCAL_NUMBER), ReportValueKind.Text),
                new ReportColumn(ReportText.Get(ResourceNames.GLOBAL_TOTAL), ReportValueKind.Currency)
            ],
            Rows = sales.Select(ToRow).ToList(),
            Totals =
            [
                TotalRow(ReportText.Get(ResourceNames.GLOBAL_TOTALNET), data.NetTotal),
                TotalRow(ReportText.Get(ResourceNames.GLOBAL_DOCUMENTFINANCE_DISCOUNT_CUSTOMER), data.DiscountTotal),
                TotalRow(ReportText.Get(ResourceNames.GLOBAL_DOCUMENTFINANCE_TOTALTAX), data.TaxTotal),
                TotalRow(ReportText.Get(ResourceNames.GLOBAL_TOTAL), data.FinalTotal)
            ]
        };
    }

    public static string FilterLine(DateOnly start, DateOnly end) =>
        $"Filtro: [ Data inicial '{start:yyyy-MM-dd}' , Data Final: '{end:yyyy-MM-dd}' ]";

    private static IReadOnlyList<ReportCell> ToRow(Sale sale)
    {
        var when = sale.MovementStartTime == default ? sale.Date : sale.MovementStartTime;
        return
        [
            ReportCell.Text(sale.DocumentNumber),
            ReportCell.Date(when),
            ReportCell.Text(sale.Customer),
            ReportCell.Text(sale.CustomerFiscalNumber),
            ReportCell.Currency(sale.FinalTotal)
        ];
    }

    private static IReadOnlyList<ReportCell> TotalRow(string label, decimal value) =>
    [
        ReportCell.Text(string.Empty),
        ReportCell.Text(string.Empty),
        ReportCell.Text(string.Empty),
        ReportCell.Text(label),
        ReportCell.Currency(value)
    ];
}

public static class ReportCompanyHeader
{
    public static IReadOnlyList<string> Lines(CompanyInformation? company)
    {
        if (company is null)
        {
            return [];
        }

        var lines = new List<string>();
        var name = First(company.Name, company.BusinessName, company.CommercialName);
        if (name is not null)
        {
            lines.Add(name);
        }

        var place = string.Join(
            " ",
            new[] { company.Address, company.PostalCode, company.City }
                .Where(part => string.IsNullOrWhiteSpace(part) == false)
                .Select(part => part!.Trim()));
        if (place.Length > 0)
        {
            lines.Add(place);
        }

        if (string.IsNullOrWhiteSpace(company.FiscalNumber) == false)
        {
            lines.Add($"{ReportText.Get(ResourceNames.GLOBAL_FISCAL_NUMBER)}: {company.FiscalNumber.Trim()}");
        }

        return lines;
    }

    private static string? First(params string?[] values) =>
        values.FirstOrDefault(value => string.IsNullOrWhiteSpace(value) == false)?.Trim();
}
