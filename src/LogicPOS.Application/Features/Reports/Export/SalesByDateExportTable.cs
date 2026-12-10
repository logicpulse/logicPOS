using LogicPOS.Application.Features.Reports.SalesByDate;
using LogicPOS.Shared.Features.Company;

namespace LogicPOS.Application.Features.Reports.Export;

/// <summary>Flat table of «Vendas por dia», the same figures the PDF shows, without logo or page breaks.</summary>
public static class SalesByDateExportTable
{
    public const string ReportName = "Vendas por dia";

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
                new ReportColumn("Número do Doc.", ReportValueKind.Text),
                new ReportColumn("Data", ReportValueKind.Date),
                new ReportColumn("Nome", ReportValueKind.Text),
                new ReportColumn("NIF", ReportValueKind.Text),
                new ReportColumn("Total Ilíquido", ReportValueKind.Currency)
            ],
            Rows = sales.Select(ToRow).ToList(),
            Totals =
            [
                TotalRow("Total Líquido", data.NetTotal),
                TotalRow("Desconto Cliente", data.DiscountTotal),
                TotalRow("Total Imposto", data.TaxTotal),
                TotalRow("Total Ilíquido", data.FinalTotal)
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
            lines.Add($"NIF: {company.FiscalNumber.Trim()}");
        }

        return lines;
    }

    private static string? First(params string?[] values) =>
        values.FirstOrDefault(value => string.IsNullOrWhiteSpace(value) == false)?.Trim();
}
