using LogicPOS.Core.FrontOffice;
using LogicPOS.Core.Tests.Fiscal;
using LogicPOS.Domain.Entities;
using LogicPOS.Domain.Entities.Finance.Calculations;
using LogicPOS.Persistence.Database;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LogicPOS.Core.Tests.Finance;

/// <summary>The screen, the payment and the issued document all show the same total, to the cent.</summary>
[Collection(LogicPOS.Core.Tests.AppCompositionCollection.Name)]
public sealed class BillTotalMatchesDocumentTests
{
    [Theory]
    [InlineData("2.01", "0.5", "2.01")] // each line shows 1.01
    [InlineData("1.01", "0.4", "0.81")] // each line shows 0.40
    public async Task Sale_by_weight_is_charged_what_the_document_says(string price, string quantity, string expected)
    {
        var root = Directory.CreateTempSubdirectory("logicpos-cent-");
        try
        {
            var services = await ReadyToIssueAsync(root);
            var article = await ArticleAsync(services, Number(price));
            var ticket = new PosTicket();
            ticket.Load([Line(article, Number(quantity)), Line(article, Number(quantity))]);

            var document = await IssueAsync(services, ticket.Lines, ticket.Total);

            Assert.True(document.Paid, "Left as not paid");
            Assert.Equal(0m, document.TotalChange.Round());
            Assert.Equal(ticket.Total, document.TotalFinal.Round());
            Assert.Equal(Number(expected), ticket.Total);
            Assert.Equal(Number(expected), new PosBill([ticket.Lines[0]], TicketOf(ticket.Lines[1])).Total);
        }
        finally
        {
            LocalIssueAtQrCodePersistenceTests.Cleanup(root);
        }
    }

    [Fact]
    public async Task Sale_of_one_cent_keeps_its_total()
    {
        var root = Directory.CreateTempSubdirectory("logicpos-cent-");
        try
        {
            var services = await ReadyToIssueAsync(root);
            var article = await ArticleAsync(services, 0.01m);

            var document = await IssueAsync(services, [Line(article, 1m)], 0.01m);

            Assert.Equal(0.01m, document.TotalFinal.Round());
        }
        finally
        {
            LocalIssueAtQrCodePersistenceTests.Cleanup(root);
        }
    }

    [Fact]
    public async Task Amount_sent_as_paid_never_changes_the_VAT_of_a_line()
    {
        var root = Directory.CreateTempSubdirectory("logicpos-cent-");
        try
        {
            var services = await ReadyToIssueAsync(root);
            var article = await ArticleAsync(services, 1.23m);
            var documents = services.GetRequiredService<IPosDocumentService>();
            var money = (await documents.ListPaymentMethodsAsync()).First(method => method.Code == "MONEY");
            var issued = await documents.IssueDocumentAsync(
                "FR",
                await TestNamedCustomer.CreateAsync(services),
                [SaleLine(Line(article, 1m))],
                new PosDocumentHeader { PaymentMethods = [new PosDocumentPaymentMethod(money.Id, 1.24m)] },
                createMissingSeries: true,
                cancellationToken: CancellationToken.None);
            Assert.True(issued.Succeeded, issued.Error);

            var document = await ReadAsync(services, issued.DocumentId);

            Assert.Equal((1.00m, 0.23m, 1.23m), (document.TotalNet.Round(), document.TotalTax.Round(), document.TotalFinal.Round()));
        }
        finally
        {
            LocalIssueAtQrCodePersistenceTests.Cleanup(root);
        }
    }

    private static async Task<IServiceProvider> ReadyToIssueAsync(DirectoryInfo root)
    {
        var services = await LocalIssueAtQrCodePersistenceTests.ConfigureReadyToIssueAsync(root);
        await using var scope = services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        await database.DocumentSeries.ForEachAsync(item => item.ATDocCodeValidationSeries = "ABC1234X");
        await database.SaveChangesAsync();
        return services;
    }

    private static async Task<Document> IssueAsync(IServiceProvider services, IReadOnlyList<PosTicketLine> lines, decimal delivered)
    {
        var customer = await services.GetRequiredService<IPosCustomerService>().GetFinalConsumerAsync(CancellationToken.None);
        var issued = await services.GetRequiredService<IPosDocumentService>().IssueSimplifiedInvoiceAsync(
            customer!.Id, "MONEY", 0m, delivered, null, lines.Select(SaleLine).ToList(), "FS", createMissingSeries: true);
        Assert.True(issued.Succeeded, issued.Error);
        return await ReadAsync(services, issued.DocumentId);
    }

    private static async Task<Document> ReadAsync(IServiceProvider services, Guid id)
    {
        await using var scope = services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>().Documents.AsNoTracking().FirstAsync(item => item.Id == id);
    }

    private static async Task<PosArticle> ArticleAsync(IServiceProvider services, decimal price)
    {
        var article = (await services.GetRequiredService<IPosCatalogService>().LoadAsync(CancellationToken.None)).Articles.First();
        var rate = (await services.GetRequiredService<IPosDocumentService>().ListVatRatesAsync(CancellationToken.None))
            .First(item => item.Percentage == 23m);
        return new PosArticle(
            article.Id, Guid.NewGuid(), "Artigo", "Artigo", "A", null, false, price,
            priceIncludesVat: true, vatPercentage: 23m, defaultQuantity: 1, discount: 0m, vatRateId: rate.Id);
    }

    private static PosTicketLine Line(PosArticle article, decimal quantity) => new(article) { Quantity = quantity };

    private static PosTicket TicketOf(PosTicketLine line)
    {
        var ticket = new PosTicket();
        ticket.Load([line]);
        return ticket;
    }

    /// <summary>As the payment window sends it.</summary>
    private static PosSaleLine SaleLine(PosTicketLine line)
        => new(line.ArticleId, line.Quantity, line.NetUnitPrice, line.Discount, line.VatRateId,
            unitPrice: line.DisplayUnitPrice, priceWithVat: line.PriceIncludesVat);

    private static decimal Number(string text) => decimal.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
}
