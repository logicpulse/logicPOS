namespace LogicPOS.Application.Features.Reports.Receipts;

/// <summary>Builds the data of the receipts list report; shared by every channel that renders it.</summary>
public interface IReceiptsListReportDataBuilder
{
    Task<ReceiptsListReportData> BuildAsync(ReceiptsListReportFilter filter, CancellationToken ct = default);
}
