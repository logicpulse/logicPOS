using LogicPOS.Domain.Entities;
using LogicPOS.Domain.Entities.Dtos;
using LogicPOS.Domain.Entities.Finance.Calculations;
using LogicPOS.Domain.Entities.Documents;
using LogicPOS.Persistence.Database;
using Microsoft.EntityFrameworkCore;

namespace LogicPOS.Core.FrontOffice;

/// <summary>
/// Rules for credit and debit notes that correct only the VAT of an invoice. Shared by every place that issues
/// documents, so the same request is refused for the same reason everywhere.
/// </summary>
public static class VatOnlyNoteGuard
{
    public static bool IsRequested(IEnumerable<CreateDocumentDetailDto> details)
        => details.Any(detail => detail.VatOnlyAmount.HasValue);

    /// <summary>Returns a user-facing refusal, or <see langword="null"/> when the note may be issued.</summary>
    public static async Task<string?> RefuseAsync(
        LogicPOSDbContext database,
        string documentType,
        Guid? parentId,
        Guid? customerId,
        bool isPortugal,
        IReadOnlyCollection<CreateDocumentDetailDto> details,
        CancellationToken cancellationToken = default)
    {
        if (IsRequested(details) == false)
        {
            return null;
        }

        var shapeRefusal = RefuseShape(documentType, parentId, isPortugal, details);
        if (shapeRefusal is not null)
        {
            return shapeRefusal;
        }

        var rateIds = details.Select(detail => detail.VatRateId!.Value).Distinct().ToList();
        var taxableRates = await database.VatRates.AsNoTracking()
            .Where(rate => rateIds.Contains(rate.Id))
            .Select(rate => new { rate.Id, rate.Value })
            .ToListAsync(cancellationToken);
        if (rateIds.Any(id => taxableRates.Any(rate => rate.Id == id && rate.Value > 0) == false))
        {
            return "A correção só de IVA exige uma taxa superior a zero em todas as linhas.";
        }

        var parent = await database.Documents.AsNoTracking()
            .Where(document => document.Id == parentId)
            .Select(document => new { document.Type, document.Status, document.CustomerId, document.IsDraft })
            .FirstOrDefaultAsync(cancellationToken);
        if (parent is null || parent.IsDraft)
        {
            return "O documento de origem não foi encontrado.";
        }

        if (parent.Status == "A")
        {
            return "O documento de origem encontra-se anulado.";
        }

        if (new DocumentTypeAnalyzer(parent.Type).IsValidCreditNoteParentDocumentType() == false)
        {
            return "O documento de origem não é válido para corrigir o IVA.";
        }

        if (customerId is { } customer && customer != Guid.Empty && customer != parent.CustomerId)
        {
            return "O cliente tem de ser igual ao cliente do documento de origem.";
        }

        return await RefuseAgainstParentLinesAsync(
            database, documentType, parentId!.Value, details, cancellationToken);
    }

    private static string? RefuseShape(
        string documentType,
        Guid? parentId,
        bool isPortugal,
        IReadOnlyCollection<CreateDocumentDetailDto> details)
    {
        if (isPortugal == false)
        {
            return "A correção só de IVA só está disponível em Portugal.";
        }

        if (VatOnlyNote.AppliesTo(documentType) == false)
        {
            return "Só uma nota de crédito ou de débito pode corrigir apenas o IVA.";
        }

        if (parentId is null || parentId == Guid.Empty)
        {
            return "Indique o documento de origem da correção de IVA.";
        }

        if (details.Any(detail => detail.VatOnlyAmount.HasValue == false))
        {
            return "Uma nota só de IVA não pode ter linhas com valor de artigos.";
        }

        if (details.Any(detail => detail.VatOnlyAmount!.Value.Round() <= 0))
        {
            return "O IVA a corrigir tem de ser superior a zero em todas as linhas.";
        }

        return details.Any(detail => detail.VatRateId is null || detail.VatRateId == Guid.Empty)
            ? "Indique a taxa de IVA de todas as linhas."
            : null;
    }

    private static async Task<string?> RefuseAgainstParentLinesAsync(
        LogicPOSDbContext database,
        string documentType,
        Guid parentId,
        IReadOnlyCollection<CreateDocumentDetailDto> details,
        CancellationToken cancellationToken)
    {
        var parentLines = await database.DocumentDetails.AsNoTracking()
            .Where(detail => detail.DocumentId == parentId && detail.IsDeleted == false)
            .Select(detail => new { detail.ArticleId, detail.Designation, detail.TotalTax })
            .ToListAsync(cancellationToken);
        if (details.Any(detail => parentLines.Any(line => line.ArticleId == detail.ArticleId) == false))
        {
            return "Há artigos na nota que não existem no documento de origem.";
        }

        if (documentType != "NC")
        {
            return null;
        }

        // Summed in memory: SQLite cannot add decimals in SQL.
        var notes = await (
                from detail in database.DocumentDetails.AsNoTracking()
                join note in database.Documents.AsNoTracking() on detail.DocumentId equals note.Id
                where note.ParentId == parentId
                      && (note.Type == "NC" || note.Type == "ND")
                      && note.Status != "A"
                      && note.IsDraft == false
                      && note.IsDeleted == false
                      && detail.IsDeleted == false
                select new { detail.ArticleId, detail.TotalTax, note.Type })
            .ToListAsync(cancellationToken);

        foreach (var article in details.GroupBy(detail => detail.ArticleId))
        {
            var charged = parentLines.Where(line => line.ArticleId == article.Key).Sum(line => line.TotalTax)
                          + notes.Where(line => line.ArticleId == article.Key)
                              .Sum(line => line.Type == "NC" ? -line.TotalTax : line.TotalTax);
            var credited = article.Sum(detail => detail.VatOnlyAmount!.Value.Round());
            if (credited > charged.Round())
            {
                var designation = parentLines.First(line => line.ArticleId == article.Key).Designation;
                return $"O IVA a creditar ({credited:F2}) excede o IVA por corrigir ({charged.Round():F2}) " +
                       $"do artigo '{designation}'.";
            }
        }

        return null;
    }
}
