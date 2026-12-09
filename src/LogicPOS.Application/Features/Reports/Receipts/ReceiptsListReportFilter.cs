namespace LogicPOS.Application.Features.Reports.Receipts;

/// <summary>Filter of the receipts list report.</summary>
/// <param name="Start">First day of the period (time part ignored).</param>
/// <param name="End">Last day of the period, inclusive (time part ignored).</param>
/// <param name="CustomerId">When set, keeps receipts that settle at least one document of this customer.</param>
/// <param name="IncludeInvoiceReceipts">When true, simplified invoices (FS) and invoice-receipts (FR) are listed too.</param>
/// <param name="IncludeCancelled">When true, cancelled documents are listed but never added to the total.</param>
public record ReceiptsListReportFilter(
    DateTime Start,
    DateTime End,
    Guid? CustomerId = null,
    bool IncludeInvoiceReceipts = false,
    bool IncludeCancelled = false);
