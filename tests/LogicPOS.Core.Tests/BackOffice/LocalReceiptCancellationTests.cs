using LogicPOS.Core.BackOffice;
using LogicPOS.Core.Fiscal;
using LogicPOS.Core.FrontOffice;
using LogicPOS.Core.Tests.Fiscal;
using LogicPOS.Persistence.Database;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LogicPOS.Core.Tests.BackOffice;

[Collection(AppCompositionCollection.Name)]
public sealed class LocalReceiptCancellationTests
{
    [Fact]
    public async Task Cancelled_receipt_stays_listed_with_its_reason_and_the_invoice_can_be_settled_again()
    {
        var root = Directory.CreateTempSubdirectory("logicpos-receipt-cancel-");
        try
        {
            var services = await ConfigureWithFiscalPluginAsync(root);
            var listing = services.GetRequiredService<IBackOfficeListingService>();
            var invoiceId = await IssueInvoiceAsync(services);
            var first = await SettleAsync(services, invoiceId);

            var withoutReason = await listing.RunActionAsync("undo-receipt", first, "  ");
            Assert.False(withoutReason.Succeeded);
            Assert.Equal("N", (await ReceiptAsync(services, first)).Status);

            var cancelled = await listing.RunActionAsync("undo-receipt", first, " Pago por engano ");
            Assert.True(cancelled.Succeeded, cancelled.Error);
            var receipt = await ReceiptAsync(services, first);
            Assert.Equal("A", receipt.Status);
            Assert.Equal("Pago por engano", receipt.StatusReason);
            Assert.False(receipt.IsDeleted);
            Assert.False(await IsPaidAsync(services, invoiceId));

            var row = Assert.Single((await listing.QueryAsync("Recibos")).Rows);
            Assert.Equal("Anulado", row["Status"]);

            var again = await listing.RunActionAsync("undo-receipt", first, "Outra vez");
            Assert.False(again.Succeeded);
            Assert.Equal("Pago por engano", (await ReceiptAsync(services, first)).StatusReason);

            var second = await SettleAsync(services, invoiceId);
            Assert.True(await IsPaidAsync(services, invoiceId));

            Assert.True((await listing.RunActionAsync("undo-receipt", second, "Erro")).Succeeded);
            var emitted = await listing.RunActionAsync("emit-receipt", invoiceId, null);
            Assert.True(emitted.Succeeded, emitted.Error);
            Assert.True(await IsPaidAsync(services, invoiceId));
        }
        finally
        {
            Cleanup(root);
        }
    }

    private static async Task<Guid> IssueInvoiceAsync(IServiceProvider services)
    {
        Guid deferredPaymentId;
        await using (var scope = services.CreateAsyncScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
            foreach (var item in await database.DocumentSeries.Include(item => item.DocumentType).ToListAsync())
            {
                if (item.DocumentType!.Acronym is "FT" or "RC")
                {
                    item.ATDocCodeValidationSeries = "TESTE007";
                }
            }

            await database.SaveChangesAsync();
            deferredPaymentId = await database.PaymentConditions.AsNoTracking()
                .Where(item => item.IsDeleted == false && item.Acronym != "PRONTOPAGAMENTO")
                .Select(item => item.Id)
                .FirstAsync();
        }

        var customerId = await TestNamedCustomer.CreateAsync(services);
        var article = (await services.GetRequiredService<IPosCatalogService>().LoadAsync(CancellationToken.None)).Articles.First();
        var issued = await services.GetRequiredService<IPosDocumentService>().IssueDocumentAsync(
            "FT",
            customerId,
            [new PosSaleLine(article.Id, 1, article.CatalogPrice, 0, article.VatRateId)],
            new PosDocumentHeader { PaymentConditionId = deferredPaymentId },
            cancellationToken: CancellationToken.None);
        Assert.Null(issued.Error);
        return issued.DocumentId;
    }

    private static async Task<Guid> SettleAsync(IServiceProvider services, Guid invoiceId)
    {
        await using var scope = services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        var known = await database.Receipts.AsNoTracking().Select(item => item.Id).ToListAsync();
        var total = (await database.Documents.AsNoTracking().FirstAsync(item => item.Id == invoiceId)).TotalFinal;
        var emission = services.GetRequiredService<IReceiptEmission>();
        var catalog = await emission.CatalogAsync();
        var paid = await emission.PayAsync(new ReceiptPayRequest
        {
            DocumentIds = [invoiceId],
            PaymentMethodId = catalog.PaymentMethods.First().Id,
            CurrencyId = catalog.Currencies.First().Id,
            Amount = total,
            CurrencyAmount = total,
            ExchangeRate = 1m
        });
        Assert.True(paid.Ok, paid.Message);
        return await database.Receipts.AsNoTracking().Where(item => known.Contains(item.Id) == false).Select(item => item.Id).SingleAsync();
    }

    private static async Task<LogicPOS.Domain.Entities.Receipt> ReceiptAsync(IServiceProvider services, Guid id)
    {
        await using var scope = services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>().Receipts.AsNoTracking().SingleAsync(item => item.Id == id);
    }

    private static async Task<bool> IsPaidAsync(IServiceProvider services, Guid documentId)
    {
        await using var scope = services.CreateAsyncScope();
        return (await scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>().Documents.AsNoTracking().SingleAsync(item => item.Id == documentId)).Paid;
    }

    private static async Task<IServiceProvider> ConfigureWithFiscalPluginAsync(DirectoryInfo root)
    {
        var plugins = Directory.CreateDirectory(Path.Combine(root.FullName, "plugins"));
        var built = Path.Combine(AppContext.BaseDirectory, "SampleFiscalPlugin.dll");
        File.Copy(built, Path.Combine(plugins.FullName, "SampleFiscalPlugin.dll"));

        var databasePath = Path.Combine(root.FullName, "logicpos.db");
        await File.WriteAllTextAsync(
            Path.Combine(root.FullName, "appsettings.json"),
            $$"""
            {
              "Culture": "pt-PT",
              "DatabaseSettings": {
                "DatabaseType": "Sqlite",
                "ConnectionString": "Data Source={{databasePath.Replace("\\", "\\\\")}}",
                "UseCloud": false
              }
            }
            """);

        AppComposition.Configure(root.FullName);
        Assert.Null(AppComposition.StartupError);
        var services = AppComposition.Services;
        Assert.NotNull(services);
        Assert.True(services.GetRequiredService<IFiscalModule>().IsAvailable);

        var company = services.GetRequiredService<ICompanySetupService>();
        var companyDraft = await company.LoadAsync(CancellationToken.None);
        var companySaved = await company.SaveAsync(new CompanySetupRequest
        {
            CountryId = companyDraft.CountryId ?? Guid.Empty,
            CurrencyId = companyDraft.CurrencyId ?? Guid.Empty,
            Values = LocalCompanySetupService.DemoCompanyValues
        }, CancellationToken.None);
        Assert.True(companySaved.Succeeded, companySaved.Error);

        var wizard = services.GetRequiredService<IFiscalYearWizard>();
        var draft = await wizard.LoadAsync(CancellationToken.None);
        var setup = await wizard.CreateAsync(new FiscalYearSetupRequest
        {
            Designation = draft.Designation,
            Year = draft.Year,
            Acronym = draft.Acronym,
            CloseCurrent = false,
            CreateSeries = true,
            SeriesForEachTerminal = false,
            CommunicateWithAt = false,
            TerminalIds = draft.Terminals.Select(item => item.Id).ToList(),
            DocumentTypeIds = draft.DocumentTypes.Select(item => item.Id).ToList()
        }, CancellationToken.None);
        Assert.True(setup.Ok, setup.Message);
        return services;
    }

    private static void Cleanup(DirectoryInfo root)
    {
        AppLogging.CloseAndFlush();
        SqliteConnection.ClearAllPools();

        if (AppComposition.Services is IDisposable disposable)
        {
            disposable.Dispose();
        }

        try
        {
            root.Delete(recursive: true);
        }
        catch (IOException)
        {
        }
    }
}