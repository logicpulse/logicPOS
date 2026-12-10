using LogicPOS.Application.Features.Finance.Documents;
using LogicPOS.Core.BackOffice;
using LogicPOS.Core.Fiscal;
using LogicPOS.Core.FrontOffice;
using LogicPOS.Core.Tests.FiscalPlugin;
using LogicPOS.Persistence.Database;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using UglyToad.PdfPig;

namespace LogicPOS.Core.Tests.Fiscal;

[Collection(LogicPOS.Core.Tests.AppCompositionCollection.Name)]
public sealed class LocalIssueAtQrCodePersistenceTests
{
    [Fact]
    public async Task Local_issue_persists_at_qr_payload_for_fs_ft_and_nc()
    {
        var root = Directory.CreateTempSubdirectory("logicpos-atqr-persist-");
        string? ftPdf = null;
        string? ncPdf = null;
        try
        {
            var services = await ConfigureReadyToIssueAsync(root);
            Assert.True(services.GetRequiredService<IFiscalModule>().IsAvailable);

            await using (var scope = services.CreateAsyncScope())
            {
                var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
                var series = await database.DocumentSeries
                    .Include(item => item.DocumentType)
                    .Where(item => item.IsDeleted == false
                        && item.DocumentType!.Acronym != null
                        && (item.DocumentType.Acronym == "FS"
                            || item.DocumentType.Acronym == "FT"
                            || item.DocumentType.Acronym == "NC"))
                    .ToListAsync();
                foreach (var item in series)
                {
                    item.ATDocCodeValidationSeries = "ABC1234X";
                }

                await database.SaveChangesAsync();
            }

            var fs = await IssueAsync(services, "FS", null);
            Assert.Null(fs.Error);
            await AssertAtPayloadAsync(services, fs.DocumentId);

            var ft = await IssueAsync(services, "FT", null);
            Assert.Null(ft.Error);
            await AssertAtPayloadAsync(services, ft.DocumentId);

            var nc = await IssueAsync(services, "NC", ft.DocumentId);
            Assert.Null(nc.Error);
            await AssertAtPayloadAsync(services, nc.DocumentId);

            var documents = services.GetRequiredService<IPosDocumentService>();
            ftPdf = await documents.CreateA4FileAsync(ft.DocumentId, CancellationToken.None);
            ncPdf = await documents.CreateA4FileAsync(nc.DocumentId, CancellationToken.None);
            AssertPortugalPrint(ftPdf);
            AssertPortugalPrint(ncPdf);
        }
        finally
        {
            Cleanup(root);
            TryDelete(ftPdf);
            TryDelete(ncPdf);
        }
    }

    private static async Task AssertAtPayloadAsync(IServiceProvider services, Guid documentId)
    {
        await using var scope = services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        var document = await database.Documents.AsNoTracking().FirstAsync(item => item.Id == documentId);
        Assert.True((document.Hash?.Length ?? 0) >= 31, document.Hash ?? "<null>");
        Assert.False(string.IsNullOrWhiteSpace(document.ATQRCode));
        Assert.StartsWith("A:", document.ATQRCode, StringComparison.Ordinal);
        Assert.NotEqual(document.Number, document.ATQRCode.Trim());
        Assert.Contains($"G:{document.Number}", document.ATQRCode, StringComparison.Ordinal);
    }

    private static void AssertPortugalPrint(string? path)
    {
        Assert.False(string.IsNullOrWhiteSpace(path));
        using var pdf = PdfDocument.Open(path!);
        var text = string.Join('\n', pdf.GetPages().Select(page => page.Text));
        var hash4 = DocumentCertificationText.ExtractHash4Chars(SampleDocumentHasher.Hash);
        Assert.Contains("ATCUD:", text, StringComparison.Ordinal);
        Assert.Contains("/AT", text, StringComparison.Ordinal);
        Assert.Contains(hash4, text, StringComparison.Ordinal);
    }

    private static void TryDelete(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || File.Exists(path) == false)
        {
            return;
        }

        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
        }
    }

    private static async Task<PosDocumentResult> IssueAsync(
        IServiceProvider services,
        string documentType,
        Guid? parentDocumentId)
    {
        var customerId = documentType is "FS" or "FR"
            ? (await services.GetRequiredService<IPosCustomerService>().GetFinalConsumerAsync(CancellationToken.None))!.Id
            : await TestNamedCustomer.CreateAsync(services);
        var catalog = await services.GetRequiredService<IPosCatalogService>().LoadAsync(CancellationToken.None);
        var article = catalog.Articles.First();
        PosDocumentHeader? header = documentType is "FS" or "FR"
            ? new PosDocumentHeader { PaymentToken = "MONEY" }
            : parentDocumentId is Guid parent
                ? new PosDocumentHeader { ParentDocumentId = parent }
                : null;
        return await services.GetRequiredService<IPosDocumentService>().IssueDocumentAsync(
            documentType,
            customerId,
            [new PosSaleLine(article.Id, 1, article.CatalogPrice, 0, article.VatRateId)],
            header,
            cancellationToken: CancellationToken.None);
    }

    private static async Task<IServiceProvider> ConfigureReadyToIssueAsync(DirectoryInfo root)
    {
        var plugins = Directory.CreateDirectory(Path.Combine(root.FullName, "plugins"));
        var built = Path.Combine(AppContext.BaseDirectory, "SampleFiscalPlugin.dll");
        File.Copy(built, Path.Combine(plugins.FullName, "SampleFiscalPlugin.dll"));

        var databasePath = Path.Combine(root.FullName, "logicpos.db");
        File.WriteAllText(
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

        var services = AppComposition.Services!;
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

        const int maxRetries = 5;
        for (var attempt = 1; attempt <= maxRetries; attempt++)
        {
            try
            {
                if (root.Exists)
                {
                    root.Delete(recursive: true);
                }

                return;
            }
            catch (IOException) when (attempt < maxRetries)
            {
                Thread.Sleep(200 * attempt);
            }
            catch (UnauthorizedAccessException) when (attempt < maxRetries)
            {
                Thread.Sleep(200 * attempt);
            }
        }
    }
}
