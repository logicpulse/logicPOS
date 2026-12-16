using LogicPOS.Application.Features.Finance.Documents;
using LogicPOS.Persistence.Database;
using Microsoft.EntityFrameworkCore;

namespace LogicPOS.Core.Fiscal;

/// <summary>VAT by rate of an issued document, needed only when its AT QR has to be rebuilt to print it.</summary>
internal static class LocalAtQrTaxes
{
    public static async Task<AtQrTaxBreakdown?> ReadAsync(
        LogicPOSDbContext database,
        Guid documentId,
        string? storedQrCode,
        CancellationToken cancellationToken)
    {
        if (PortugalAtFiscalMarks.IsAtPayload(storedQrCode))
        {
            return null;
        }

        var details = await database.Documents.AsNoTracking()
            .Where(document => document.Id == documentId)
            .SelectMany(document => document.Details!)
            .ToListAsync(cancellationToken);
        return AtQrTaxBreakdown.FromDetails(details);
    }
}
