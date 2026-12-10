namespace LogicPOS.Application.Features.Reports.Customers.CurrentAccount;

/// <summary>Builds the summary current-account statement; shared by every channel that renders it.</summary>
public interface ICustomersCurrentAccountSummaryReportDataBuilder
{
    Task<CustomersCurrentAccountSummaryReportData> BuildAsync(
        CustomersCurrentAccountSummaryReportFilter filter,
        CancellationToken ct = default);
}
