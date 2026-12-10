using LogicPOS.Application.Features.Reports.CompanyBilling;
using LogicPOS.Globalization;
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
                new ReportColumn(ReportText.Get(ResourceNames.GLOBAL_FISCAL_NUMBER), ReportValueKind.Text),
                new ReportColumn(CurrentAccountReportNames.Customer, ReportValueKind.Text),
                new ReportColumn(ReportText.Get(ResourceNames.REPORT_EXPORT_PERIOD_DEBIT), ReportValueKind.Currency),
                new ReportColumn(ReportText.Get(ResourceNames.REPORT_EXPORT_PERIOD_CREDIT), ReportValueKind.Currency),
                new ReportColumn(ReportText.Get(ResourceNames.REPORT_EXPORT_PERIOD_BALANCE), ReportValueKind.Currency),
                new ReportColumn(ReportText.Get(ResourceNames.REPORT_EXPORT_LIFETIME_BALANCE), ReportValueKind.Currency)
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
                    ReportCell.Text(ReportText.Get(ResourceNames.REPORT_EXPORT_ALL_CUSTOMER_TOTALS)),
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
    public static string Title => ReportText.Get(ResourceNames.REPORT_COMPANY_BILLING);
    public static string ReportName => ReportText.Get(ResourceNames.REPORT_EXPORT_COMPANY_BILLING_NAME);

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
                new ReportColumn(CurrentAccountReportNames.Date, ReportValueKind.Date),
                new ReportColumn(ReportText.Get(ResourceNames.GLOBAL_DOCUMENT_NUMBER), ReportValueKind.Text),
                new ReportColumn(ReportText.Get(ResourceNames.GLOBAL_CUSTOMER_FISCAL_NUMBER), ReportValueKind.Text),
                new ReportColumn(CurrentAccountReportNames.Customer, ReportValueKind.Text),
                new ReportColumn(ReportText.Get(ResourceNames.REPORT_COMPANY_BILLING_COLUMN_BILLING), ReportValueKind.Currency),
                new ReportColumn(ReportText.Get(ResourceNames.REPORT_COMPANY_BILLING_COLUMN_TAX), ReportValueKind.Currency)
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
                Footer(ReportText.Get(ResourceNames.REPORT_TOTAL_RECORD_COUNT), ReportCell.Number(invoices.Count)),
                Footer(ReportText.Get(ResourceNames.REPORT_COMPANY_BILLING_LABEL_TOTAL_NET), ReportCell.Currency(data.NetTotal)),
                Footer(ReportText.Get(ResourceNames.REPORT_COMPANY_BILLING_LABEL_TOTAL_TAX), ReportCell.Currency(data.TaxTotal)),
                Footer(ReportText.Get(ResourceNames.REPORT_COMPANY_BILLING_LABEL_TOTAL_BILLING), ReportCell.Currency(data.FinalTotal))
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
    public static string ReportName => ReportText.Get(ResourceNames.REPORT_SALES_PER_FINANCE_DOCUMENT);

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
    public static string Title => ReportText.Get(ResourceNames.REPORT_SALES_PER_USER);
    public static string ReportName => ReportText.Get(ResourceNames.REPORT_SALES_PER_USER);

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
    public static string Title => ReportText.Get(ResourceNames.REPORT_SALES_PER_TERMINAL);
    public static string ReportName => ReportText.Get(ResourceNames.REPORT_SALES_PER_TERMINAL);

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
    public static string Title => ReportText.Get(ResourceNames.REPORT_SALES_PER_CUSTOMER);
    public static string ReportName => ReportText.Get(ResourceNames.REPORT_SALES_PER_CUSTOMER);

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
    public static string Title => ReportText.Get(ResourceNames.REPORT_SALES_PER_PAYMENT_METHOD);
    public static string ReportName => ReportText.Get(ResourceNames.REPORT_SALES_PER_PAYMENT_METHOD);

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
    public static string Title => ReportText.Get(ResourceNames.REPORT_SALES_PER_PAYMENT_CONDITION);
    public static string ReportName => ReportText.Get(ResourceNames.REPORT_SALES_PER_PAYMENT_CONDITION);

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
                new ReportColumn(ReportText.Get(ResourceNames.GLOBAL_ARTICLE_CODE), ReportValueKind.Text),
                new ReportColumn(ReportText.Get(ResourceNames.REPORT_EXPORT_CONDITION), ReportValueKind.Text),
                new ReportColumn(ReportText.Get(ResourceNames.GLOBAL_TOTALNET), ReportValueKind.Currency),
                new ReportColumn(ReportText.Get(ResourceNames.GLOBAL_DOCUMENTFINANCE_TOTALTAX), ReportValueKind.Currency),
                new ReportColumn(ReportText.Get(ResourceNames.GLOBAL_TOTAL_FINAL), ReportValueKind.Currency)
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
                    ReportCell.Text(ReportText.Get(ResourceNames.REPORT_LABEL_TOTALS)),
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
    public static string Title => ReportText.Get(ResourceNames.REPORT_SALES_PER_CURRENCY);
    public static string ReportName => ReportText.Get(ResourceNames.REPORT_SALES_PER_CURRENCY);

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
    public static string Title => ReportText.Get(ResourceNames.REPORT_SALES_PER_COUNTRY);
    public static string ReportName => ReportText.Get(ResourceNames.REPORT_SALES_PER_COUNTRY);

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
    public static string ReportName => ReportText.Get(ResourceNames.REPORT_EXPORT_SALES_VAT_TYPE);

    public static ExportableReport Create(SalesByTaxByArticleTypeReportData data) =>
        VatSummaryExport.Create(
            ReportName,
            data.Company,
            data.StartDate,
            data.EndDate,
            ReportText.Get(ResourceNames.GLOBAL_ARTICLE_TYPE),
            data.Sales ?? [],
            sale => sale.TaxPercentage,
            sale => string.IsNullOrWhiteSpace(sale.ArticleType) ? ReportText.Get(ResourceNames.REPORT_EXPORT_NO_TYPE) : sale.ArticleType,
            sale => sale.NetTotal,
            sale => sale.TaxTotal,
            sale => sale.FinalTotal);
}

public static class SalesByVatAndArticleClassExportTable
{
    public static string Title => ReportText.Get(ResourceNames.REPORT_SALES_PER_VAT_BY_ARTICLE_CLASS);
    public static string ReportName => ReportText.Get(ResourceNames.REPORT_SALES_PER_VAT_BY_ARTICLE_CLASS);

    public static ExportableReport Create(SalesByTaxByArticleClassReportData data) =>
        VatSummaryExport.Create(
            Title,
            data.Company,
            data.StartDate,
            data.EndDate,
            ReportText.Get(ResourceNames.REPORT_EXPORT_ARTICLE_CLASS),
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
            var name = string.IsNullOrWhiteSpace(group.Name) ? ReportText.Get(ResourceNames.REPORT_EXPORT_GROUP) : group.Name.Trim();
            totals.Add(MoneyTotal($"{name} — {ReportText.Get(ResourceNames.GLOBAL_TOTALNET)}", group.Net));
            totals.Add(MoneyTotal($"{name} — {ReportText.Get(ResourceNames.GLOBAL_DOCUMENTFINANCE_DISCOUNT_CUSTOMER)}", group.Discount));
            totals.Add(MoneyTotal($"{name} — {ReportText.Get(ResourceNames.GLOBAL_DOCUMENTFINANCE_TOTALTAX)}", group.Tax));
            totals.Add(MoneyTotal($"{name} — {ReportText.Get(ResourceNames.GLOBAL_TOTAL)}", group.Final));
        }

        totals.Add(MoneyTotal(ReportText.Get(ResourceNames.GLOBAL_TOTALNET), net));
        totals.Add(MoneyTotal(ReportText.Get(ResourceNames.GLOBAL_DOCUMENTFINANCE_DISCOUNT_CUSTOMER), discount));
        totals.Add(MoneyTotal(ReportText.Get(ResourceNames.GLOBAL_DOCUMENTFINANCE_TOTALTAX), tax));
        totals.Add(MoneyTotal(ReportText.Get(ResourceNames.GLOBAL_TOTAL), final));

        return new ExportableReport
        {
            Title = title,
            CompanyLines = ReportCompanyHeader.Lines(company),
            Filters = [SalesByDateExportTable.FilterLine(start, end)],
            Columns =
            [
                new ReportColumn(ReportText.Get(ResourceNames.GLOBAL_DOCUMENT_NUMBER), ReportValueKind.Text),
                new ReportColumn(CurrentAccountReportNames.Date, ReportValueKind.Date),
                new ReportColumn(ReportText.Get(ResourceNames.GLOBAL_NAME), ReportValueKind.Text),
                new ReportColumn(ReportText.Get(ResourceNames.GLOBAL_FISCAL_NUMBER), ReportValueKind.Text),
                new ReportColumn(ReportText.Get(ResourceNames.GLOBAL_TOTAL), ReportValueKind.Currency)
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
                ReportCell.Text(ReportText.Get(ResourceNames.REPORT_LABEL_TOTALS)),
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
                new ReportColumn(ReportText.Get(ResourceNames.GLOBAL_VAT_RATE), ReportValueKind.Number),
                new ReportColumn(groupColumn, ReportValueKind.Text),
                new ReportColumn(ReportText.Get(ResourceNames.GLOBAL_TOTALNET), ReportValueKind.Currency),
                new ReportColumn(ReportText.Get(ResourceNames.GLOBAL_DOCUMENTFINANCE_TOTALTAX), ReportValueKind.Currency),
                new ReportColumn(ReportText.Get(ResourceNames.GLOBAL_TOTAL_FINAL), ReportValueKind.Currency)
            ],
            Rows = rows,
            Totals = totals
        };
    }
}
