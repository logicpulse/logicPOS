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

    [Theory]
    [InlineData("NC", 23, 6, "I3", "I4")]
    [InlineData("ND", 6, 23, "I7", "I8")]
    public async Task Local_vat_only_note_keeps_stock_and_declares_the_base(
        string type, decimal charged, decimal correct, string baseField, string vatField)
    {
        var root = Directory.CreateTempSubdirectory("logicpos-vat-only-");
        string? pdf = null;
        try
        {
            var services = await ConfigureReadyToIssueAsync(root);
            await using (var scope = services.CreateAsyncScope())
            {
                var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
                await database.DocumentSeries.ForEachAsync(item => item.ATDocCodeValidationSeries = "ABC1234X");
                await database.SaveChangesAsync();
            }

            var documents = services.GetRequiredService<IPosDocumentService>();
            var rates = await documents.ListVatRatesAsync(CancellationToken.None);
            var customerId = await TestNamedCustomer.CreateAsync(services);
            var article = (await services.GetRequiredService<IPosCatalogService>().LoadAsync(CancellationToken.None)).Articles.First();
            var invoice = await documents.IssueDocumentAsync(
                "FT", customerId, [new PosSaleLine(article.Id, 2, 500m, 0, rates.First(rate => rate.Percentage == charged).Id)],
                createMissingSeries: true, cancellationToken: CancellationToken.None);
            Assert.True(invoice.Succeeded, invoice.Error);
            var movements = await CountMovementsAsync(services);

            var source = await documents.LoadDocumentForCopyAsync(invoice.DocumentId, CancellationToken.None);
            var lines = VatOnlyNoteDraft.FromSource(source!.Lines);
            Assert.NotNull(VatOnlyNoteDraft.Refuse(type, lines, "Taxa errada", null));
            var rate = rates.First(item => item.Percentage == correct);
            Assert.Single(lines).Correct(rate.Id, rate.Percentage);
            Assert.Null(VatOnlyNoteDraft.Refuse(type, lines, "Taxa errada", null));
            Assert.NotNull(VatOnlyNoteDraft.Refuse(type == "NC" ? "ND" : "NC", lines, "Taxa errada", null));

            var note = await documents.IssueDocumentAsync(
                type, customerId, VatOnlyNoteDraft.ToSaleLines(lines),
                new PosDocumentHeader { ParentDocumentId = invoice.DocumentId, Notes = "Taxa errada" },
                createMissingSeries: true, cancellationToken: CancellationToken.None);

            Assert.True(note.Succeeded, note.Error);
            Assert.Equal(movements, await CountMovementsAsync(services));
            await using (var scope = services.CreateAsyncScope())
            {
                var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
                var stored = await database.Documents.AsNoTracking().Include(item => item.Details)
                    .FirstAsync(item => item.Id == note.DocumentId);
                Assert.Equal((0m, 170m, 170m), (stored.TotalNet, stored.TotalTax, stored.TotalFinal));
                var taxBase = Assert.Single(stored.Details!).TaxBase!.Value
                    .ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
                Assert.Contains($"{baseField}:{taxBase}*{vatField}:170.00", stored.ATQRCode, StringComparison.Ordinal);
            }

            pdf = await documents.CreateA4FileAsync(note.DocumentId, CancellationToken.None);
            AssertPortugalPrint(pdf);
        }
        finally
        {
            Cleanup(root);
            TryDelete(pdf);
        }
    }

    private static async Task<int> CountMovementsAsync(IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>().StockMovements.CountAsync();
    }

    [Fact]
    public async Task Local_issue_declares_each_vat_rate_in_its_own_qr_field()
    {
        var root = Directory.CreateTempSubdirectory("logicpos-qr-rates-");
        try
        {
            var services = await ConfigureReadyToIssueAsync(root);
            Dictionary<(string Region, string Code), Guid> rates;
            Guid exemptionId;
            await using (var scope = services.CreateAsyncScope())
            {
                var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
                await database.DocumentSeries.ForEachAsync(item => item.ATDocCodeValidationSeries = "ABC1234X");
                await database.SaveChangesAsync();
                rates = await database.VatRates.ToDictionaryAsync(rate => (rate.CountryRegion, rate.TaxCode), rate => rate.Id);
                exemptionId = await database.VatExemptionReasons.Select(reason => reason.Id).FirstAsync();
            }

            var articleId = (await services.GetRequiredService<IPosCatalogService>().LoadAsync(CancellationToken.None)).Articles.First().Id;
            PosSaleLine Line(string region, string code, decimal price, Guid? exemption = null)
                => new(articleId, 1, price, 0, rates[(region, code)], vatExemptionId: exemption);

            // A 10% header discount lowers every base and its VAT.
            var issued = await services.GetRequiredService<IPosDocumentService>().IssueDocumentAsync(
                "FT",
                await TestNamedCustomer.CreateAsync(services),
                [
                    Line("PT", "ISE", 50m, exemptionId),
                    Line("PT", "RED", 100m),
                    Line("PT", "RED", 200m),
                    Line("PT", "INT", 100m),
                    Line("PT", "NOR", 100m),
                    Line("PT-AC", "NOR", 100m),
                    Line("PT-MA", "RED", 100m)
                ],
                new PosDocumentHeader { DiscountPercent = 10m },
                cancellationToken: CancellationToken.None);
            Assert.True(issued.Succeeded, issued.Error);

            await using (var scope = services.CreateAsyncScope())
            {
                var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
                var qr = (await database.Documents.AsNoTracking().FirstAsync(item => item.Id == issued.DocumentId)).ATQRCode;
                Assert.Contains(
                    "*I1:PT*I2:45.00*I3:270.00*I4:16.20*I5:90.00*I6:11.70*I7:90.00*I8:20.70"
                    + "*J1:PT-AC*J7:90.00*J8:14.40*K1:PT-MA*K3:90.00*K4:3.60*N:66.60*O:741.60*",
                    qr,
                    StringComparison.Ordinal);

                // Without the stored code, the reprint has to rebuild the same one.
                await database.Documents.Where(item => item.Id == issued.DocumentId)
                    .ExecuteUpdateAsync(update => update.SetProperty(item => item.ATQRCode, (string?)null));
                var wizard = services.GetRequiredService<IPrinterSetupWizard>();
                var thermal = (await wizard.LoadAsync()).Types.First(type => type.Thermal);
                var saved = await wizard.SaveAsync(
                    new PrinterSetupRequest { TypeId = thermal.Id, PrinterName = "POS-58", PaperLabel = "58 mm" });
                Assert.True(saved.Ok, saved.Message);
                var job = await services.GetRequiredService<IThermalPrintSource>().GetInvoiceJobAsync(issued.DocumentId);
                Assert.Equal(qr, job!.Document.AtQrCode);
            }
        }
        finally
        {
            Cleanup(root);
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

    internal static async Task<IServiceProvider> ConfigureReadyToIssueAsync(DirectoryInfo root)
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

    internal static void Cleanup(DirectoryInfo root)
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
