namespace LogicPOS.Application.Features.Reports.Export;

/// <summary>Catalog keys of Financeiros (Detalhado) that export Excel and CSV.</summary>
public static class DetailedFinancialReportExports
{
    public static bool Includes(string? key) => key is
        "customer-balance-details"
        or "articles-sold"
        or "sales-document-type-detail"
        or "sales-day-detail"
        or "sales-employee-detail"
        or "sales-terminal-detail"
        or "sales-customer-detail"
        or "sales-payment-method-detail"
        or "sales-payment-condition-detail"
        or "sales-currency-detail"
        or "sales-country-detail"
        or "sales-family-detail"
        or "sales-subfamily-detail"
        or "sales-place-detail"
        or "sales-table-detail"
        or "sales-vat-group-detail"
        or "receipts-list";
}
