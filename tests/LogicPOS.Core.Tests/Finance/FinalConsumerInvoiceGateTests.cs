using LogicPOS.Core;
using LogicPOS.Core.FrontOffice;
using LogicPOS.Domain.Entities;
using LogicPOS.Persistence.Database;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LogicPOS.Core.Tests.Finance;

[Collection(AppCompositionCollection.Name)]
public sealed class FinalConsumerInvoiceGateTests
{
    [Theory]
    [InlineData("Consumidor Final", "123456789")]
    [InlineData("consumidor final", null)]
    [InlineData("Padaria Norte", "999999990")]
    [InlineData("Padaria Norte", "PT 999999990")]
    public void Final_consumer_cannot_start_an_invoice(string name, string? fiscalNumber)
    {
        var reason = PosDocumentRules.RefuseFinalConsumerInvoice("FT", name, fiscalNumber);

        Assert.Equal(PosDocumentRules.FinalConsumerInvoiceRefusal, reason);
        Assert.Contains("consumidor final", reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Named_customer_can_start_an_invoice()
    {
        Assert.Null(PosDocumentRules.RefuseFinalConsumerInvoice("FT", "Padaria Norte", "123456789"));
    }

    [Theory]
    [InlineData("FS")]
    [InlineData("FR")]
    [InlineData("fs")]
    public void Simplified_and_invoice_receipt_still_allow_final_consumer(string documentType)
    {
        Assert.Null(PosDocumentRules.RefuseFinalConsumerInvoice(
            documentType,
            PosDocumentRules.FinalConsumerName,
            PosDocumentRules.FinalConsumerFiscalNumber));
    }

    [Fact]
    public async Task Refused_invoice_is_not_stored_and_named_customer_invoice_is()
    {
        var root = Directory.CreateTempSubdirectory("logicpos-ft-final-consumer-");
        try
        {
            var services = await PublicEditionStartupTests.ConfigurePublicEditionReadyToIssueAsync(root);
            var customers = services.GetRequiredService<IPosCustomerService>();
            var finalConsumer = await customers.GetFinalConsumerAsync(CancellationToken.None);
            Assert.NotNull(finalConsumer);

            var nifOnlyId = await CopyCustomerAsync(services, finalConsumer.Id, "Cliente NIF genérico", "999999990", "FTNIF", 9101u);
            var namedId = await CopyCustomerAsync(services, finalConsumer.Id, "Padaria Norte", "123456789", "FTNAME", 9102u);
            var documents = services.GetRequiredService<IPosDocumentService>();
            var catalog = await services.GetRequiredService<IPosCatalogService>().LoadAsync(CancellationToken.None);
            var article = catalog.Articles.First();
            var line = new PosSaleLine(article.Id, 1, article.CatalogPrice, 0, article.VatRateId);

            var before = await CountInvoicesAsync(services);

            var byName = await documents.IssueDocumentAsync("FT", finalConsumer.Id, [line], cancellationToken: CancellationToken.None);
            Assert.False(byName.Succeeded);
            Assert.Equal(Guid.Empty, byName.DocumentId);
            Assert.Equal(PosDocumentRules.FinalConsumerInvoiceRefusal, byName.Error);
            Assert.Equal(before, await CountInvoicesAsync(services));

            var byNif = await documents.IssueDocumentAsync("FT", nifOnlyId, [line], cancellationToken: CancellationToken.None);
            Assert.False(byNif.Succeeded);
            Assert.Equal(Guid.Empty, byNif.DocumentId);
            Assert.Equal(before, await CountInvoicesAsync(services));

            var simplified = await documents.IssueDocumentAsync(
                "FS",
                finalConsumer.Id,
                [line],
                new PosDocumentHeader { PaymentToken = "MONEY" },
                cancellationToken: CancellationToken.None);
            Assert.True(simplified.Succeeded, simplified.Error);

            var named = await documents.IssueDocumentAsync("FT", namedId, [line], cancellationToken: CancellationToken.None);
            Assert.True(named.Succeeded, named.Error);
            Assert.NotEqual(Guid.Empty, named.DocumentId);
            Assert.Equal(before + 1, await CountInvoicesAsync(services));
        }
        finally
        {
            PublicEditionStartupTests.CleanupPublicEdition(root, null);
        }
    }

    private static async Task<Guid> CopyCustomerAsync(
        IServiceProvider services,
        Guid sourceId,
        string name,
        string fiscalNumber,
        string code,
        uint order)
    {
        await using var scope = services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        var source = await database.Customers.AsNoTracking().SingleAsync(item => item.Id == sourceId);
        var now = DateTime.Now;
        var customer = new Customer
        {
            Id = Guid.NewGuid(),
            Order = order,
            Code = code,
            Name = name,
            FiscalNumber = fiscalNumber,
            CountryId = source.CountryId,
            CustomerTypeId = source.CustomerTypeId,
            PriceTypeId = source.PriceTypeId,
            Discount = 0,
            CreatedAt = now,
            UpdatedAt = now
        };
        database.Customers.Add(customer);
        await database.SaveChangesAsync();
        return customer.Id;
    }

    private static async Task<int> CountInvoicesAsync(IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        return await database.Documents.CountAsync(item => item.IsDeleted == false && item.Type == "FT");
    }
}
