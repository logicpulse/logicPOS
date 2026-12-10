namespace LogicPOS.Application.Features.Reports.Customers.CurrentAccount;

/// <summary>
/// Builds the detailed current-account statement. Shared by the API and the local report service.
/// </summary>
public interface ICurrentAccountReportDataBuilder
{
    /// <summary>
    /// <paramref name="customerId"/> null or <see cref="Guid.Empty"/> lists every customer.
    /// A chosen customer that does not exist returns null.
    /// </summary>
    /// <param name="includeInvoiceReceipts">When true, simplified invoices (FS) and invoice-receipts (FR) are listed on both sides and do not change the balance.</param>
    /// <param name="includeCancelled">When true, cancelled documents are listed and marked, and never change the balance or the totals.</param>
    Task<CurrentAccountReportData?> BuildAsync(
        DateTime start,
        DateTime end,
        Guid? customerId,
        CancellationToken ct = default,
        bool includeInvoiceReceipts = false,
        bool includeCancelled = false);
}
