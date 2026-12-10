using LogicPOS.Core.BackOffice;

namespace LogicPOS.App.Views;

/// <summary>
/// Window that can host document listings and PDF preview (BackOffice or POS).
/// </summary>
public interface IOfficeSurface
{
    Task ShowPdfAsync(
        string path,
        string? title,
        Guid? documentId = null,
        string? preferredPrinter = null,
        BarcodeLabelPrintResult? barcode = null,
        ReportPreviewExports? exports = null);

    Task ShowNewDocumentAsync(
        Guid? draftId = null,
        Guid? copyFromDocumentId = null,
        Guid? originFromDocumentId = null,
        string? originTargetType = null);
}
