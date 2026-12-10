using LogicPOS.Application.Features.Reports.CompanyBilling;
using LogicPOS.Application.Features.Reports.Customers.CurrentAccount;
using LogicPOS.Application.Features.Reports.POS.SalesByTerminal;
using LogicPOS.Application.Features.Reports.SalesByCountry;
using LogicPOS.Application.Features.Reports.SalesByCurrency;
using LogicPOS.Application.Features.Reports.SalesByCustomer;
using LogicPOS.Application.Features.Reports.SalesByDocumentType;
using LogicPOS.Application.Features.Reports.SalesByEmployee;
using LogicPOS.Application.Features.Reports.SalesByPaymentCondition;
using LogicPOS.Application.Features.Reports.SalesByPaymentMethod;
using LogicPOS.Application.Features.Reports.SalesByTax.SalesByTaxByArticleClass;
using LogicPOS.Application.Features.Reports.SalesByTax.SalesByTaxByArticleType;
using LogicPOS.Shared.Features.Company;

namespace LogicPOS.Application.Features.Reports.Export;

/// <summary>Spreadsheet tables for Financeiros (Sumário). Figures are the ones the PDF prints.</summary>
public static class CustomersCurrentAccountSummaryExportTable
{
    public static ExportableReport Create(CustomersCurrentAccountSummaryReportData data)
    {
        var rows = data.Rows ?? [];
        return new ExportableReport
        {
            Title = CurrentAccountReportNames.Summary,
            CompanyLines = ReportCompanyHeader.Lines(data.Company),
            Filters = [SalesByDateExportTable.FilterLine(data.StartDate, data.EndDate)],
            Columns =
            [
                new ReportColumn("NIF", ReportValueKind.Text),
                new ReportColumn("Cliente", ReportValueKind.Text),
                new ReportColumn("Total débito (período)", ReportValueKind.Currency),
                new ReportColumn("Total crédito (período)", ReportValueKind.Currency),
                new ReportColumn("Saldo (período)", ReportValueKind.Currency),
                new ReportColumn("Saldo (todos os tempos)", ReportValueKind.Currency)
            ],
            Rows = rows.Select(row => (IReadOnlyList<ReportCell>)
            [
                ReportCell.Text(row.FiscalNumber),
                ReportCell.Text(row.Name),
                ReportCell.Currency(row.TotalDebit),
                ReportCell.Currency(row.TotalCredit),
                ReportCell.Currency(row.PeriodBalance),
                ReportCell.Currency(row.LifetimeBalance)
            ]).ToList(),
            Totals =
            [
                [
                    ReportCell.Text(string.Empty),
                    ReportCell.Text("Totais (todos os clientes)"),
                    ReportCell.Currency(rows.Sum(row => row.TotalDebit)),
                    ReportCell.Currency(rows.Sum(row => row.TotalCredit)),
                    ReportCell.Currency(rows.Sum(row => row.PeriodBalance)),
                    ReportCell.Currency(rows.Sum(row => row.LifetimeBalance))
                ]
            ]
        };
    }
}

public static class CompanyBillingExportTable
{
    public const string Title = "Relatório de Faturação da Empresa";
    public const string ReportName = "Faturação da empresa";

    public static ExportableReport Create(CompanyBillingReportData data)
    {
        var invoices = data.Invoices ?? [];
        return new ExportableReport
        {
            Title = Title,
            CompanyLines = ReportCompanyHeader.Lines(data.Company),
            Filters = [SalesByDateExportTable.FilterLine(data.StartDate, data.EndDate)],
            Columns =
            [
                new ReportColumn("Data", ReportValueKind.Date),
                new ReportColumn("Número do Doc.", ReportValueKind.Text),
                new ReportColumn("NIF Cliente", ReportValueKind.Text),
                new ReportColumn("Cliente", ReportValueKind.Text),
                new ReportColumn("Valor Faturado", ReportValueKind.Currency),
                new ReportColumn("Impostos", ReportValueKind.Currency)
            ],
            Rows = invoices.Select(invoice => (IReadOnlyList<ReportCell>)
            [
                ReportCell.Date(invoice.Date),
                ReportCell.Text(invoice.Number),
                ReportCell.Text(invoice.CustomerFiscalNumber),
                ReportCell.Text(invoice.Customer),
                ReportCell.Currency(invoice.FinalTotal),
                ReportCell.Currency(invoice.TaxTotal)
            ]).ToList(),
            Totals =
            [
                Footer("Número Total de Registos no Período", ReportCell.Number(invoices.Count)),
                Footer("Total Líquido no Período", ReportCell.Currency(data.NetTotal)),
                Footer("Valor Total de Impostos no Período", ReportCell.Currency(data.TaxTotal)),
                Footer("Valor Total Faturado no Período", ReportCell.Currency(data.FinalTotal))
            ]
        };
    }

    private static IReadOnlyList<ReportCell> Footer(string label, ReportCell value) =>
    [
        ReportCell.Text(string.Empty),
        ReportCell.Text(string.Empty),
        ReportCell.Text(string.Empty),
        ReportCell.Text(label),
        ReportCell.Text(string.Empty),
        value
    ];
}

public static class SalesByDocumentTypeExportTable
{
    public const string ReportName = "Vendas por tipo de documento fiscal";

    public static ExportableReport Create(SalesByDocumentTypeReportData data) =>
        SummaryDocumentExport.Create(
            ReportName,
            data.Company,
            data.StartDate,
            data.EndDate,
            (data.Sales ?? []).Select(sale => new SummaryDocumentLine(
                sale.DocumentNumber, sale.Date, sale.Customer, sale.CustomerFiscalNumber, sale.FinalTotal)),
            (data.Sales ?? []).GroupBy(sale => sale.DocumentType).Select(group => new SummaryGroupTotal(
                group.First().DocumentName,
                group.Sum(sale => sale.NetTotal),
                group.Sum(sale => sale.DiscountTotal),
                group.Sum(sale => sale.TaxTotal),
                group.Sum(sale => sale.FinalTotal))),
            data.NetTotal,
            data.DiscountTotal,
            data.TaxTotal,
            data.FinalTotal);
}

public static class SalesByEmployeeExportTable
{
    public const string Title = "Vendas por Funcionário";
    public const string ReportName = "Vendas por funcionário";

    public static ExportableReport Create(SalesByEmployeeReportData data) =>
        SummaryDocumentExport.Create(
            Title,
            data.Company,
            data.StartDate,
            data.EndDate,
            (data.Sales ?? []).Select(sale => new SummaryDocumentLine(
                sale.DocumentNumber, sale.Date, sale.CustomerName, sale.CustomerFiscalNumber, sale.FinalTotal)),
            (data.Sales ?? []).GroupBy(sale => sale.Employee).Select(group => new SummaryGroupTotal(
                group.Key,
                group.Sum(sale => sale.NetTotal),
                group.Sum(sale => sale.Discount),
                group.Sum(sale => sale.TaxTotal),
                group.Sum(sale => sale.FinalTotal))),
            data.NetTotal,
            data.DiscountTotal,
            data.TaxTotal,
            data.FinalTotal);
}

public static class SalesByTerminalExportTable
{
    public const string Title = "Vendas por Terminal";
    public const string ReportName = "Vendas por terminal";

    public static ExportableReport Create(SalesByTerminalReportData data) =>
        SummaryDocumentExport.Create(
            Title,
            data.Company,
            data.StartDate,
            data.EndDate,
            (data.Sales ?? []).Select(sale => new SummaryDocumentLine(
                sale.DocumentNumber, sale.Date, sale.Customer, sale.CustomerFiscalNumber, sale.FinalTotal)),
            (data.Sales ?? []).GroupBy(sale => sale.TerminalId).Select(group => new SummaryGroupTotal(
                group.First().Terminal,
                group.Sum(sale => sale.NetTotal),
                group.Sum(sale => sale.DiscountTotal),
                group.Sum(sale => sale.TaxTotal),
                group.Sum(sale => sale.FinalTotal))),
            data.NetTotal,
            data.DiscountTotal,
            data.TaxTotal,
            data.FinalTotal);
}

public static class SalesByCustomerExportTable
{
    public const string Title = "Relatório de Vendas por Cliente";
    public const string ReportName = "Vendas por cliente";

    public static ExportableReport Create(SalesByCustomerReportData data) =>
        SummaryDocumentExport.Create(
            Title,
            data.Company,
            data.StartDate,
            data.EndDate,
            (data.Sales ?? []).Select(sale => new SummaryDocumentLine(
                sale.DocumentNumber, sale.Date, sale.Customer, sale.CustomerFiscalNumber, sale.FinalTotal)),
            (data.Sales ?? []).GroupBy(sale => sale.Customer).Select(group => new SummaryGroupTotal(
                group.Key,
                group.Sum(sale => sale.NetTotal),
                group.Sum(sale => sale.Discount),
                group.Sum(sale => sale.TaxTotal),
                group.Sum(sale => sale.FinalTotal))),
            data.NetTotal,
            data.DiscountTotal,
            data.TaxTotal,
            data.FinalTotal);
}

public static class SalesByPaymentMethodExportTable
{
    public const string Title = "Vendas por Métodos de Pagamento";
    public const string ReportName = "Vendas por método de pagamento";

    public static ExportableReport Create(SalesByPaymentMethodReportData data) =>
        SummaryDocumentExport.Create(
            Title,
            data.Company,
            data.StartDate,
            data.EndDate,
            (data.Sales ?? []).Select(sale => new SummaryDocumentLine(
                sale.DocumentNumber, sale.Date, sale.Customer, sale.CustomerFiscalNumber, sale.FinalTotal)),
            (data.Sales ?? []).GroupBy(sale => sale.PaymentMethod).Select(group => new SummaryGroupTotal(
                group.Key,
                group.Sum(sale => sale.NetTotal),
                group.Sum(sale => sale.DiscountTotal),
                group.Sum(sale => sale.TaxTotal),
                group.Sum(sale => sale.FinalTotal))),
            data.NetTotal,
            data.DiscountTotal,
            data.TaxTotal,
            data.FinalTotal);
}

public static class SalesByPaymentConditionExportTable
{
    public const string Title = "Vendas por Condição de Pagamento";
    public const string ReportName = "Vendas por condição de pagamento";

    public static ExportableReport Create(SalesByPaymentConditionReportData data)
    {
        var groups = (data.Sales ?? [])
            .GroupBy(sale => (sale.PaymentConditionCode, sale.PaymentCondition))
            .Select(group => new
            {
                group.Key.PaymentConditionCode,
                group.Key.PaymentCondition,
                Net = group.Sum(sale => sale.Items?.Sum(item => item.NetTotal) ?? 0m),
                Tax = group.Sum(sale => sale.TaxTotal),
                Final = group.Sum(sale => sale.FinalTotal)
            })
            .ToList();

        return new ExportableReport
        {
            Title = Title,
            CompanyLines = ReportCompanyHeader.Lines(data.Company),
            Filters = [SalesByDateExportTable.FilterLine(data.StartDate, data.EndDate)],
            Columns =
            [
                new ReportColumn("Código", ReportValueKind.Text),
                new ReportColumn("Condição", ReportValueKind.Text),
                new ReportColumn("Total líquido", ReportValueKind.Currency),
                new ReportColumn("Total imposto", ReportValueKind.Currency),
                new ReportColumn("Total final", ReportValueKind.Currency)
            ],
            Rows = groups.Select(group => (IReadOnlyList<ReportCell>)
            [
                ReportCell.Text(group.PaymentConditionCode),
                ReportCell.Text(group.PaymentCondition),
                ReportCell.Currency(group.Net),
                ReportCell.Currency(group.Tax),
                ReportCell.Currency(group.Final)
            ]).ToList(),
            Totals =
            [
                [
                    ReportCell.Text(string.Empty),
                    ReportCell.Text("Totais"),
                    ReportCell.Currency(groups.Sum(group => group.Net)),
                    ReportCell.Currency(groups.Sum(group => group.Tax)),
                    ReportCell.Currency(groups.Sum(group => group.Final))
                ]
            ]
        };
    }
}

public static class SalesByCurrencyExportTable
{
    public const string Title = "Relatório de Vendas por Moeda";
    public const string ReportName = "Vendas por moeda";

    public static ExportableReport Create(SalesByCurrencyReportData data) =>
        SummaryDocumentExport.Create(
            Title,
            data.Company,
            data.StartDate,
            data.EndDate,
            (data.Sales ?? []).Select(sale => new SummaryDocumentLine(
                sale.DocumentNumber, sale.Date, sale.Customer, sale.CustomerFiscalNumber, sale.FinalTotal)),
            (data.Sales ?? []).GroupBy(sale => sale.Currency).Select(group => new SummaryGroupTotal(
                group.Key,
                group.Sum(sale => sale.NetTotal),
                group.Sum(sale => sale.Discount),
                group.Sum(sale => sale.TaxTotal),
                group.Sum(sale => sale.FinalTotal))),
            data.NetTotal,
            data.DiscountTotal,
            data.TaxTotal,
            data.FinalTotal);
}

public static class SalesByCountryExportTable
{
    public const string Title = "Relatório de Vendas por País";
    public const string ReportName = "Vendas por país";

    public static ExportableReport Create(SalesByCountryReportData data) =>
        SummaryDocumentExport.Create(
            Title,
            data.Company,
            data.StartDate,
            data.EndDate,
            (data.Sales ?? []).Select(sale => new SummaryDocumentLine(
                sale.DocumentNumber, sale.Date, sale.Customer, sale.CustomerFiscalNumber, sale.FinalTotal)),
            (data.Sales ?? []).GroupBy(sale => sale.Country).Select(group => new SummaryGroupTotal(
                group.Key,
                group.Sum(sale => sale.NetTotal),
                group.Sum(sale => sale.Discount),
                group.Sum(sale => sale.TaxTotal),
                group.Sum(sale => sale.FinalTotal))),
            data.NetTotal,
            data.DiscountTotal,
            data.TaxTotal,
            data.FinalTotal);
}

public static class SalesByVatAndArticleTypeExportTable
{
    public const string ReportName = "Vendas por taxa IVA e tipo de artigo";

    public static ExportableReport Create(SalesByTaxByArticleTypeReportData data) =>
        VatSummaryExport.Create(
            ReportName,
            data.Company,
            data.StartDate,
            data.EndDate,
            "Tipo de artigo",
            data.Sales ?? [],
            sale => sale.TaxPercentage,
            sale => string.IsNullOrWhiteSpace(sale.ArticleType) ? "(sem tipo)" : sale.ArticleType,
            sale => sale.NetTotal,
            sale => sale.TaxTotal,
            sale => sale.FinalTotal);
}

public static class SalesByVatAndArticleClassExportTable
{
    public const string Title = "Vendas por Taxa IVA / Classe de Artigo";
    public const string ReportName = "Vendas por taxa IVA e classe de artigo";

    public static ExportableReport Create(SalesByTaxByArticleClassReportData data) =>
        VatSummaryExport.Create(
            Title,
            data.Company,
            data.StartDate,
            data.EndDate,
            "Classe de Artigo",
            data.Sales ?? [],
            sale => sale.TaxPercentage,
            sale => sale.ArticleClass,
            sale => sale.NetTotal,
            sale => sale.TaxTotal,
            sale => sale.FinalTotal);
}

internal readonly record struct SummaryDocumentLine(
    string? Number,
    DateTime Date,
    string? Name,
    string? FiscalNumber,
    decimal Final);

internal readonly record struct SummaryGroupTotal(
    string? Name,
    decimal Net,
    decimal Discount,
    decimal Tax,
    decimal Final);

internal static class SummaryDocumentExport
{
    public static ExportableReport Create(
        string title,
        CompanyInformation? company,
        DateOnly start,
        DateOnly end,
        IEnumerable<SummaryDocumentLine> lines,
        IEnumerable<SummaryGroupTotal> groups,
        decimal net,
        decimal discount,
        decimal tax,
        decimal final)
    {
        var totals = new List<IReadOnlyList<ReportCell>>();
        foreach (var group in groups)
        {
            var name = string.IsNullOrWhiteSpace(group.Name) ? "Grupo" : group.Name.Trim();
            totals.Add(MoneyTotal($"{name} — Total Líquido", group.Net));
            totals.Add(MoneyTotal($"{name} — Desconto Cliente", group.Discount));
            totals.Add(MoneyTotal($"{name} — Total Imposto", group.Tax));
            totals.Add(MoneyTotal($"{name} — Total Ilíquido", group.Final));
        }

        totals.Add(MoneyTotal("Total Líquido", net));
        totals.Add(MoneyTotal("Desconto Cliente", discount));
        totals.Add(MoneyTotal("Total Imposto", tax));
        totals.Add(MoneyTotal("Total Ilíquido", final));

        return new ExportableReport
        {
            Title = title,
            CompanyLines = ReportCompanyHeader.Lines(company),
            Filters = [SalesByDateExportTable.FilterLine(start, end)],
            Columns =
            [
                new ReportColumn("Número do Doc.", ReportValueKind.Text),
                new ReportColumn("Data", ReportValueKind.Date),
                new ReportColumn("Nome", ReportValueKind.Text),
                new ReportColumn("NIF", ReportValueKind.Text),
                new ReportColumn("Total Ilíquido", ReportValueKind.Currency)
            ],
            Rows = lines.Select(line => (IReadOnlyList<ReportCell>)
            [
                ReportCell.Text(line.Number),
                ReportCell.Date(line.Date),
                ReportCell.Text(line.Name),
                ReportCell.Text(line.FiscalNumber),
                ReportCell.Currency(line.Final)
            ]).ToList(),
            Totals = totals
        };
    }

    private static IReadOnlyList<ReportCell> MoneyTotal(string label, decimal value) =>
    [
        ReportCell.Text(string.Empty),
        ReportCell.Text(string.Empty),
        ReportCell.Text(string.Empty),
        ReportCell.Text(label),
        ReportCell.Currency(value)
    ];
}

internal static class VatSummaryExport
{
    public static ExportableReport Create<TSale>(
        string title,
        CompanyInformation? company,
        DateOnly start,
        DateOnly end,
        string groupColumn,
        IReadOnlyList<TSale> sales,
        Func<TSale, decimal> rate,
        Func<TSale, string?> group,
        Func<TSale, decimal> net,
        Func<TSale, decimal> tax,
        Func<TSale, decimal> final)
    {
        var rows = new List<IReadOnlyList<ReportCell>>();
        var totals = new List<IReadOnlyList<ReportCell>>();
        foreach (var taxGroup in sales.GroupBy(rate))
        {
            foreach (var articleGroup in taxGroup.GroupBy(sale => group(sale) ?? string.Empty))
            {
                rows.Add(
                [
                    ReportCell.Number(taxGroup.Key),
                    ReportCell.Text(articleGroup.Key),
                    ReportCell.Currency(articleGroup.Sum(net)),
                    ReportCell.Currency(articleGroup.Sum(tax)),
                    ReportCell.Currency(articleGroup.Sum(final))
                ]);
            }

            totals.Add(
            [
                ReportCell.Number(taxGroup.Key),
                ReportCell.Text("Totais"),
                ReportCell.Currency(taxGroup.Sum(net)),
                ReportCell.Currency(taxGroup.Sum(tax)),
                ReportCell.Currency(taxGroup.Sum(final))
            ]);
        }

        return new ExportableReport
        {
            Title = title,
            CompanyLines = ReportCompanyHeader.Lines(company),
            Filters = [SalesByDateExportTable.FilterLine(start, end)],
            Columns =
            [
                new ReportColumn("Taxa", ReportValueKind.Number),
                new ReportColumn(groupColumn, ReportValueKind.Text),
                new ReportColumn("Total Líquido", ReportValueKind.Currency),
                new ReportColumn("Total Imposto", ReportValueKind.Currency),
                new ReportColumn("Total Final", ReportValueKind.Currency)
            ],
            Rows = rows,
            Totals = totals
        };
    }
}
