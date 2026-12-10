using LogicPOS.Core.FrontOffice;
using LogicPOS.Persistence.Database;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LogicPOS.Core.Tests.FrontOffice;

[Collection(AppCompositionCollection.Name)]
public sealed class CreditNotePreviewReservationTests
{
    [Fact]
    public async Task Credit_note_preview_does_not_persist_or_reserve_and_issue_does()
    {
        var root = Directory.CreateTempSubdirectory("logicpos-nc-preview-");
        try
        {
            var services = await PublicEditionStartupTests.ConfigurePublicEditionReadyToIssueAsync(root);
            var customer = await services.GetRequiredService<IPosCustomerService>().GetFinalConsumerAsync(CancellationToken.None);
            Assert.NotNull(customer);
            var catalog = await services.GetRequiredService<IPosCatalogService>().LoadAsync(CancellationToken.None);
            var article = catalog.Articles.First();
            var documents = services.GetRequiredService<IPosDocumentService>();
            var line = new PosSaleLine(article.Id, 2m, article.CatalogPrice, 0, article.VatRateId);

            var source = await documents.IssueDocumentAsync(
                "FS",
                customer.Id,
                [line],
                new PosDocumentHeader { PaymentToken = "MONEY" },
                cancellationToken: CancellationToken.None);
            Assert.True(source.Succeeded, source.Error);
            var sourceQuantity = await SourceQuantityAsync(services, source.DocumentId);
            Assert.Equal(2m, sourceQuantity);
            var documentsBeforePreview = await CountDocumentsAsync(services);

            var preview = await documents.IssueDocumentAsync(
                "NC",
                customer.Id,
                [line],
                new PosDocumentHeader
                {
                    ParentDocumentId = source.DocumentId,
                    Notes = "Pré-visualização",
                    IsDraft = true,
                    PreviewOnly = true
                },
                cancellationToken: CancellationToken.None);
            Assert.True(preview.Succeeded, preview.Error);
            Assert.Equal(Guid.Empty, preview.DocumentId);
            Assert.Equal(documentsBeforePreview, await CountDocumentsAsync(services));
            Assert.Equal(0, await CountCreditNotesAsync(services));
            Assert.Equal(0m, await ReservedSourceQuantityAsync(services, source.DocumentId));
            Assert.Equal(sourceQuantity, await SourceQuantityAsync(services, source.DocumentId));

            var issued = await documents.IssueDocumentAsync(
                "NC",
                customer.Id,
                [line],
                new PosDocumentHeader
                {
                    ParentDocumentId = source.DocumentId,
                    Notes = "Devolução"
                },
                cancellationToken: CancellationToken.None);
            Assert.True(issued.Succeeded, issued.Error);
            Assert.NotEqual(Guid.Empty, issued.DocumentId);
            Assert.Equal(documentsBeforePreview + 1, await CountDocumentsAsync(services));
            Assert.Equal(2m, await ReservedSourceQuantityAsync(services, source.DocumentId));
            Assert.Equal(sourceQuantity, await SourceQuantityAsync(services, source.DocumentId));

            await using var scope = services.CreateAsyncScope();
            var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
            var creditNote = await database.Documents.AsNoTracking().SingleAsync(item => item.Id == issued.DocumentId);
            Assert.Equal("NC", creditNote.Type);
            Assert.False(creditNote.IsDraft);
            Assert.Equal(source.DocumentId, creditNote.ParentId);
            Assert.Equal("N", creditNote.Status);
        }
        finally
        {
            PublicEditionStartupTests.CleanupPublicEdition(root, null);
        }
    }

    private static async Task<int> CountDocumentsAsync(IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        return await database.Documents.CountAsync(item => item.IsDeleted == false);
    }

    private static async Task<int> CountCreditNotesAsync(IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        return await database.Documents.CountAsync(item => item.IsDeleted == false && item.Type == "NC");
    }

    private static async Task<decimal> SourceQuantityAsync(IServiceProvider services, Guid documentId)
    {
        await using var scope = services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        return await database.DocumentDetails.AsNoTracking()
            .Where(item => item.DocumentId == documentId && item.IsDeleted == false)
            .SumAsync(item => item.Quantity);
    }

    /// <summary>
    /// Quantity reserved on the source is the sum of lines on issued credit notes.
    /// Drafts do not count; the source line quantity itself stays as issued.
    /// </summary>
    private static async Task<decimal> ReservedSourceQuantityAsync(IServiceProvider services, Guid sourceDocumentId)
    {
        await using var scope = services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        var creditNoteIds = await database.Documents.AsNoTracking()
            .Where(item => item.IsDeleted == false
                && item.IsDraft == false
                && item.Status == "N"
                && item.Type == "NC"
                && item.ParentId == sourceDocumentId)
            .Select(item => item.Id)
            .ToListAsync();
        if (creditNoteIds.Count == 0)
        {
            return 0m;
        }

        return await database.DocumentDetails.AsNoTracking()
            .Where(item => item.IsDeleted == false && creditNoteIds.Contains(item.DocumentId))
            .SumAsync(item => item.Quantity < 0 ? -item.Quantity : item.Quantity);
    }
}
