namespace LogicPOS.Application.Features.Reports.Customers.CurrentAccount;

/// <summary>Filter of the customer current-account summary.</summary>
/// <param name="Start">First day of the period (time part ignored).</param>
/// <param name="End">Last day of the period, inclusive (time part ignored).</param>
/// <param name="CustomerId">When set, only this customer.</param>
/// <param name="IncludeInvoiceReceipts">When true, simplified invoices (FS) and invoice-receipts (FR) count on both sides by the document total.</param>
public record CustomersCurrentAccountSummaryReportFilter(
    DateTime Start,
    DateTime End,
    Guid? CustomerId = null,
    bool IncludeInvoiceReceipts = false);
