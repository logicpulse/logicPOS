namespace LogicPOS.Application.Features.Reports.Receipts;

public interface IReceiptsListReportPdfGenerator
{
    byte[] GeneratePdf(ReceiptsListReportData data);
}
