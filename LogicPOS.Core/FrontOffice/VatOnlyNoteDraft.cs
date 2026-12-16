using LogicPOS.Domain.Entities.Finance.Calculations;

namespace LogicPOS.Core.FrontOffice;

/// <summary>Turns the rates picked in the document window into a note that changes only the VAT.</summary>
public static class VatOnlyNoteDraft
{
    public static List<VatCorrectionLine> FromSource(IEnumerable<PosCopiedLine> lines)
        => lines
            .Where(line => line.TaxableBase is > 0 && line.ArticleId != Guid.Empty)
            .Select(line => new VatCorrectionLine(
                line.ArticleId, line.Code, line.Designation, line.TaxableBase!.Value, line.VatAmount,
                line.VatPercentage, line.VatRateId))
            .ToList();

    public static List<PosSaleLine> ToSaleLines(IEnumerable<VatCorrectionLine> lines)
        => lines
            .Where(line => line.Correction != 0)
            .Select(line => new PosSaleLine(
                line.ArticleId, VatOnlyNote.StoredQuantity, 0m, 0m, line.DeclaredRateId,
                vatOnlyAmount: Math.Abs(line.Correction)))
            .ToList();

    public static string Notes(string? typed, string? exemptionText)
        => string.Join(
            Environment.NewLine,
            new[] { typed?.Trim(), exemptionText?.Trim() }.Where(part => string.IsNullOrWhiteSpace(part) == false));

    public static string? Refuse(
        string documentType,
        IReadOnlyCollection<VatCorrectionLine> lines,
        string? typedNotes,
        string? exemptionText)
    {
        if (lines.All(line => line.Correction == 0))
        {
            return "Escolha a taxa correta em pelo menos uma linha.";
        }

        if (lines.FirstOrDefault(line => line.OpposesDocumentType(documentType)) is { } opposed)
        {
            return documentType == "NC"
                ? $"Falta IVA em «{opposed.Designation}». Corrija essa linha com uma nota de débito."
                : $"Há IVA a mais em «{opposed.Designation}». Corrija essa linha com uma nota de crédito.";
        }

        if (lines.Any(line => line.NeedsExemptionReason) && string.IsNullOrWhiteSpace(exemptionText))
        {
            return "Escolha o motivo de isenção ou autoliquidação.";
        }

        return string.IsNullOrWhiteSpace(Notes(typedNotes, exemptionText))
            ? "Indique nas notas o motivo da correção."
            : null;
    }
}
