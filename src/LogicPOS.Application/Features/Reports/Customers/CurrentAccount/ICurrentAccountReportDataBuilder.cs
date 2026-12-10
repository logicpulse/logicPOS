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
    Task<CurrentAccountReportData?> BuildAsync(
        DateTime start,
        DateTime end,
        Guid? customerId,
        CancellationToken ct = default);
}
