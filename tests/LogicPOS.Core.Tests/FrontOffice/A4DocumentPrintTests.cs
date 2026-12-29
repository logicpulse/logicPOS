using LogicPOS.Core;
using LogicPOS.Core.BackOffice;
using LogicPOS.Core.FrontOffice;
using LogicPOS.Core.Tests.Seeds;
using LogicPOS.Persistence.Database;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Data.Sqlite;

namespace LogicPOS.Core.Tests.FrontOffice;

public sealed class A4DocumentPrintTests
{
    [Fact]
    public async Task Registered_A4_print_makes_second_pdf_generation_show_segunda_via()
    {
        var root = Directory.CreateTempSubdirectory("logicpos-a4-print-");
        string? pdfFirst = null;
        string? pdfSecond = null;
        try
        {
            var services = await ConfigureReadyToIssueFtAsync(root);
            var customerId = await TestNamedCustomer.CreateAsync(services);
            var catalog = await services.GetRequiredService<IPosCatalogService>().LoadAsync(CancellationToken.None);
            var article = catalog.Articles.First();
            var documents = services.GetRequiredService<IPosDocumentService>();
            var issued = await documents.IssueDocumentAsync(
                "FT",
                customerId,
                [new PosSaleLine(article.Id, 1, article.CatalogPrice, 0, article.VatRateId)],
                new PosDocumentHeader { PaymentToken = "MONEY" },
                cancellationToken: CancellationToken.None);

            Assert.Null(issued.Error);

            pdfFirst = await documents.CreateA4FileAsync(issued.DocumentId, CancellationToken.None);
            Assert.NotNull(pdfFirst);
            var firstText = ReadPdfText(pdfFirst);
            Assert.DoesNotContain("2ª Via", firstText, StringComparison.Ordinal);

            var printSource = services.GetRequiredService<IThermalPrintSource>();
            await printSource.RegisterPrintAsync(issued.DocumentId, isThermalPrint: false);

            pdfSecond = await documents.CreateA4FileAsync(issued.DocumentId, CancellationToken.None);
            Assert.NotNull(pdfSecond);
            var secondText = ReadPdfText(pdfSecond);
            Assert.Contains("2ª Via", secondText, StringComparison.Ordinal);
        }
        finally
        {
            Cleanup(root, pdfFirst, pdfSecond);
        }
    }

    [Fact]
    public async Task A4_reprint_registers_second_print_and_motive()
    {
        var root = Directory.CreateTempSubdirectory("logicpos-a4-reprint-");
        try
        {
            var services = await ConfigureReadyToIssueFtAsync(root);
            var customerId = await TestNamedCustomer.CreateAsync(services);
            var catalog = await services.GetRequiredService<IPosCatalogService>().LoadAsync(CancellationToken.None);
            var article = catalog.Articles.First();
            var documents = services.GetRequiredService<IPosDocumentService>();
            var issued = await documents.IssueDocumentAsync(
                "FT",
                customerId,
                [new PosSaleLine(article.Id, 1, article.CatalogPrice, 0, article.VatRateId)],
                new PosDocumentHeader { PaymentToken = "MONEY" },
                cancellationToken: CancellationToken.None);

            Assert.Null(issued.Error);

            var printSource = services.GetRequiredService<IThermalPrintSource>();
            await printSource.RegisterPrintAsync(issued.DocumentId, isThermalPrint: false);
            await printSource.RegisterReprintAsync(issued.DocumentId, 2, "Teste motivo", isThermalPrint: false, secondPrint: true);

            await using var scope = services.CreateAsyncScope();
            var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
            var prints = await database.DocumentPrints
                .AsNoTracking()
                .Where(item => item.IsDeleted == false && item.DocumentId == issued.DocumentId)
                .OrderBy(item => item.CreatedAt)
                .ToListAsync();

            Assert.Equal(2, prints.Count);
            Assert.False(prints[0].SecondPrint);
            Assert.False(prints[0].IsThermalPrint);
            Assert.True(prints[1].SecondPrint);
            Assert.False(prints[1].IsThermalPrint);
            Assert.Equal("Teste motivo", prints[1].PrintMotive);
            Assert.Equal(2, prints[1].PrintCopies);
        }
        finally
        {
            Cleanup(root, null, null);
        }
    }

    [Fact]
    public async Task WasPrinted_is_false_until_first_A4_registration()
    {
        var root = Directory.CreateTempSubdirectory("logicpos-wasprinted-");
        try
        {
            var services = await ConfigureReadyToIssueFtAsync(root);
            var customerId = await TestNamedCustomer.CreateAsync(services);
            var catalog = await services.GetRequiredService<IPosCatalogService>().LoadAsync(CancellationToken.None);
            var article = catalog.Articles.First();
            var documents = services.GetRequiredService<IPosDocumentService>();
            var issued = await documents.IssueDocumentAsync(
                "FT",
                customerId,
                [new PosSaleLine(article.Id, 1, article.CatalogPrice, 0, article.VatRateId)],
                new PosDocumentHeader { PaymentToken = "MONEY" },
                cancellationToken: CancellationToken.None);

            Assert.Null(issued.Error);
            var printSource = services.GetRequiredService<IThermalPrintSource>();
            Assert.False(await printSource.WasPrintedAsync(issued.DocumentId));
            await printSource.RegisterPrintAsync(issued.DocumentId, isThermalPrint: false);
            Assert.True(await printSource.WasPrintedAsync(issued.DocumentId));

            var secondPdf = await documents.CreateA4FileAsync(issued.DocumentId, CancellationToken.None);
            Assert.NotNull(secondPdf);
            var secondText = ReadPdfText(secondPdf);
            Assert.Contains("2ª Via", secondText, StringComparison.Ordinal);
        }
        finally
        {
            Cleanup(root, null, null);
        }
    }

    [Fact]
    public async Task Second_A4_registration_after_wasPrinted_uses_second_print_flag()
    {
        var root = Directory.CreateTempSubdirectory("logicpos-second-flag-");
        try
        {
            var services = await ConfigureReadyToIssueFtAsync(root);
            var customerId = await TestNamedCustomer.CreateAsync(services);
            var catalog = await services.GetRequiredService<IPosCatalogService>().LoadAsync(CancellationToken.None);
            var article = catalog.Articles.First();
            var documents = services.GetRequiredService<IPosDocumentService>();
            var issued = await documents.IssueDocumentAsync(
                "FT",
                customerId,
                [new PosSaleLine(article.Id, 1, article.CatalogPrice, 0, article.VatRateId)],
                new PosDocumentHeader { PaymentToken = "MONEY" },
                cancellationToken: CancellationToken.None);

            Assert.Null(issued.Error);
            var printSource = services.GetRequiredService<IThermalPrintSource>();
            await printSource.RegisterPrintAsync(issued.DocumentId, isThermalPrint: false);
            Assert.True(await printSource.WasPrintedAsync(issued.DocumentId));
            await printSource.RegisterReprintAsync(
                issued.DocumentId,
                1,
                "Segunda via",
                isThermalPrint: false,
                secondPrint: true);

            await using var scope = services.CreateAsyncScope();
            var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
            var last = await database.DocumentPrints
                .AsNoTracking()
                .Where(item => item.IsDeleted == false && item.DocumentId == issued.DocumentId)
                .OrderByDescending(item => item.CreatedAt)
                .FirstAsync();

            Assert.True(last.SecondPrint);
            Assert.False(last.IsThermalPrint);
        }
        finally
        {
            Cleanup(root, null, null);
        }
    }

    [Fact]
    public async Task A4_reprint_when_wasPrinted_uses_second_print_not_original_motive_toggle()
    {
        var repoRoot = SeedTestPaths.FindRepoRoot();
        var printingSource = File.ReadAllText(
            Path.Combine(repoRoot, "LogicPOS.App", "Hardware", "FrontOfficePrinting.cs"));
        AssertA4ReprintRegisterUsesWasPrintedAfterSpool(printingSource);

        var root = Directory.CreateTempSubdirectory("logicpos-wasprinted-reprint-");
        try
        {
            var services = await ConfigureReadyToIssueFtAsync(root);
            var customerId = await TestNamedCustomer.CreateAsync(services);
            var catalog = await services.GetRequiredService<IPosCatalogService>().LoadAsync(CancellationToken.None);
            var article = catalog.Articles.First();
            var documents = services.GetRequiredService<IPosDocumentService>();
            var issued = await documents.IssueDocumentAsync(
                "FT",
                customerId,
                [new PosSaleLine(article.Id, 1, article.CatalogPrice, 0, article.VatRateId)],
                new PosDocumentHeader { PaymentToken = "MONEY" },
                cancellationToken: CancellationToken.None);

            Assert.Null(issued.Error);
            var printSource = services.GetRequiredService<IThermalPrintSource>();
            await printSource.RegisterPrintAsync(issued.DocumentId, isThermalPrint: false);
            await printSource.RegisterReprintAsync(
                issued.DocumentId,
                1,
                "Motivo reimpressão original",
                isThermalPrint: false,
                secondPrint: true);

            await using var scope = services.CreateAsyncScope();
            var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
            var last = await database.DocumentPrints
                .AsNoTracking()
                .Where(item => item.IsDeleted == false && item.DocumentId == issued.DocumentId)
                .OrderByDescending(item => item.CreatedAt)
                .FirstAsync();

            Assert.True(last.SecondPrint);
            Assert.Equal("Motivo reimpressão original", last.PrintMotive);
        }
        finally
        {
            Cleanup(root, null, null);
        }
    }

    private static void AssertA4ReprintRegisterUsesWasPrintedAfterSpool(string printingSource)
    {
        var tryStart = printingSource.IndexOf(
            "TryReprintA4Async",
            StringComparison.Ordinal);
        Assert.True(tryStart >= 0, "TryReprintA4Async not found in FrontOfficePrinting.cs.");

        var nextMethod = printingSource.IndexOf(
            "public static async Task<bool> ShouldUseA4PrintAsync",
            tryStart,
            StringComparison.Ordinal);
        Assert.True(nextMethod > tryStart, "ShouldUseA4PrintAsync not found after TryReprintA4Async.");

        var methodChunk = Compact(printingSource[tryStart..nextMethod]);
        var thermalA4Register = ExtractA4RegisterReprintCall(methodChunk);
        Assert.False(string.IsNullOrWhiteSpace(thermalA4Register), "A4 RegisterReprintAsync call not found.");

        var printPos = methodChunk.IndexOf("PdfWindowsPrint.PrintOrOpen", StringComparison.Ordinal);
        var wasPrintedAssignPos = methodChunk.IndexOf(
            "var wasPrinted = await source.WasPrintedAsync(documentId)",
            StringComparison.Ordinal);
        var registerPos = methodChunk.IndexOf("await source.RegisterReprintAsync(", StringComparison.Ordinal);

        Assert.True(printPos >= 0, "PdfWindowsPrint.PrintOrOpen missing from TryReprintA4Async.");
        Assert.True(wasPrintedAssignPos >= 0, "WasPrintedAsync(documentId) assignment missing before A4 register.");
        Assert.True(registerPos >= 0, "RegisterReprintAsync missing from TryReprintA4Async.");
        Assert.True(printPos < wasPrintedAssignPos, "Spooler call must precede WasPrintedAsync.");
        Assert.True(wasPrintedAssignPos < registerPos, "WasPrintedAsync must precede RegisterReprintAsync.");

        Assert.Contains("isThermalPrint: false", thermalA4Register, StringComparison.Ordinal);
        Assert.Contains("secondPrint: wasPrinted", thermalA4Register, StringComparison.Ordinal);
        Assert.DoesNotContain("secondPrint: isSecondCopy", thermalA4Register, StringComparison.Ordinal);
    }

    private static string ExtractA4RegisterReprintCall(string compactMethodChunk)
    {
        var searchFrom = 0;
        while (true)
        {
            var registerStart = compactMethodChunk.IndexOf(
                "await source.RegisterReprintAsync(",
                searchFrom,
                StringComparison.Ordinal);
            if (registerStart < 0)
            {
                return string.Empty;
            }

            var slice = compactMethodChunk[registerStart..];
            if (slice.Contains("isThermalPrint: false", StringComparison.Ordinal))
            {
                var close = slice.IndexOf(");", StringComparison.Ordinal);
                if (close < 0)
                {
                    return string.Empty;
                }

                return slice[..(close + 2)];
            }

            searchFrom = registerStart + 1;
        }
    }

    private static string Compact(string value)
        => string.Join(' ', value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    [Fact]
    public async Task A4_reprint_registration_stores_copy_count_from_spooler()
    {
        var root = Directory.CreateTempSubdirectory("logicpos-reprint-copies-");
        try
        {
            var services = await ConfigureReadyToIssueFtAsync(root);
            var customerId = await TestNamedCustomer.CreateAsync(services);
            var catalog = await services.GetRequiredService<IPosCatalogService>().LoadAsync(CancellationToken.None);
            var article = catalog.Articles.First();
            var documents = services.GetRequiredService<IPosDocumentService>();
            var issued = await documents.IssueDocumentAsync(
                "FT",
                customerId,
                [new PosSaleLine(article.Id, 1, article.CatalogPrice, 0, article.VatRateId)],
                new PosDocumentHeader { PaymentToken = "MONEY" },
                cancellationToken: CancellationToken.None);

            Assert.Null(issued.Error);
            var printSource = services.GetRequiredService<IThermalPrintSource>();
            await printSource.RegisterPrintAsync(issued.DocumentId, isThermalPrint: false);
            await printSource.RegisterReprintAsync(
                issued.DocumentId,
                1,
                "Uma cópia",
                isThermalPrint: false,
                secondPrint: true);

            await using var scope = services.CreateAsyncScope();
            var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
            var last = await database.DocumentPrints
                .AsNoTracking()
                .Where(item => item.IsDeleted == false && item.DocumentId == issued.DocumentId)
                .OrderByDescending(item => item.CreatedAt)
                .FirstAsync();

            Assert.Equal(1, last.PrintCopies);
        }
        finally
        {
            Cleanup(root, null, null);
        }
    }

    [Theory]
    [InlineData("FT")]
    [InlineData("FS")]
    public async Task M09_mention_is_printed_whole_and_issued_documents_keep_their_text(string documentType)
    {
        const string legalText = "IVA - não confere direito à dedução";
        const string laterText = "Texto mudado depois da emissão";
        var root = Directory.CreateTempSubdirectory("logicpos-m09-print-");
        string? pdfFirst = null;
        string? pdfSecond = null;
        try
        {
            var services = await ConfigureReadyToIssueFtAsync(root);
            var customerId = await TestNamedCustomer.CreateAsync(services);
            var catalog = await services.GetRequiredService<IPosCatalogService>().LoadAsync(CancellationToken.None);
            var article = catalog.Articles.First();
            await using var scope = services.CreateAsyncScope();
            var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
            var m09 = await database.VatExemptionReasons.AsNoTracking().SingleAsync(item => item.Acronym == "M09");
            var zeroRateId = await database.VatRates.AsNoTracking()
                .Where(item => item.IsDeleted == false && item.Value == 0m)
                .Select(item => item.Id)
                .FirstAsync();
            var documents = services.GetRequiredService<IPosDocumentService>();
            var issued = await documents.IssueDocumentAsync(
                documentType,
                customerId,
                [new PosSaleLine(article.Id, 1, 1m, 0, zeroRateId, vatExemptionId: m09.Id)],
                new PosDocumentHeader { PaymentToken = "MONEY" },
                cancellationToken: CancellationToken.None);
            Assert.Null(issued.Error);

            var line = await database.Documents.AsNoTracking()
                .Where(item => item.Id == issued.DocumentId)
                .SelectMany(item => item.Details!)
                .SingleAsync();
            Assert.Equal("M09", line.VatExemptionCode);
            Assert.Equal(legalText, line.VatExemptionReason);

            pdfFirst = await documents.CreateA4FileAsync(issued.DocumentId, CancellationToken.None);
            Assert.NotNull(pdfFirst);
            Assert.Contains(legalText, ReadPdfText(pdfFirst), StringComparison.Ordinal);

            await database.VatExemptionReasons
                .Where(item => item.Id == m09.Id)
                .ExecuteUpdateAsync(update => update.SetProperty(item => item.Designation, laterText));
            await services.GetRequiredService<IThermalPrintSource>()
                .RegisterPrintAsync(issued.DocumentId, isThermalPrint: documentType == "FS");

            pdfSecond = await documents.CreateA4FileAsync(issued.DocumentId, CancellationToken.None);
            Assert.NotNull(pdfSecond);
            var secondText = ReadPdfText(pdfSecond);
            Assert.Contains(legalText, secondText, StringComparison.Ordinal);
            Assert.DoesNotContain(laterText, secondText, StringComparison.Ordinal);
        }
        finally
        {
            Cleanup(root, pdfFirst, pdfSecond);
        }
    }

    [Fact]
    public async Task Line_notes_are_printed_and_blank_notes_fall_back_to_the_article_notes()
    {
        var root = Directory.CreateTempSubdirectory("logicpos-line-notes-");
        string? pdf = null;
        try
        {
            var services = await ConfigureReadyToIssueFtAsync(root);
            var customerId = await TestNamedCustomer.CreateAsync(services);
            var catalog = await services.GetRequiredService<IPosCatalogService>().LoadAsync(CancellationToken.None);
            var article = catalog.Articles.First();
            await using var scope = services.CreateAsyncScope();
            var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
            await database.Articles
                .Where(item => item.Id == article.Id)
                .ExecuteUpdateAsync(update => update.SetProperty(item => item.Notes, "NotaDaFicha"));
            var documents = services.GetRequiredService<IPosDocumentService>();
            PosSaleLine Line(string? notes) =>
                new(article.Id, 1, article.CatalogPrice, 0, article.VatRateId, notes);

            var issued = await documents.IssueDocumentAsync(
                "FT",
                customerId,
                [Line("PrimeiraNota"), Line("SegundaNota"), Line("")],
                new PosDocumentHeader { PaymentToken = "MONEY" },
                cancellationToken: CancellationToken.None);
            Assert.Null(issued.Error);

            pdf = await documents.CreateA4FileAsync(issued.DocumentId, CancellationToken.None);
            Assert.NotNull(pdf);
            var text = ReadPdfText(pdf);
            Assert.Contains("PrimeiraNota", text, StringComparison.Ordinal);
            Assert.Contains("SegundaNota", text, StringComparison.Ordinal);
            Assert.Contains("NotaDaFicha", text, StringComparison.Ordinal);
        }
        finally
        {
            Cleanup(root, pdf, null);
        }
    }

    [Fact]
    public async Task Catalog_articles_carry_the_notes_of_the_article_record()
    {
        var root = Directory.CreateTempSubdirectory("logicpos-article-notes-");
        try
        {
            var services = await ConfigureReadyToIssueFtAsync(root);
            var catalog = services.GetRequiredService<IPosCatalogService>();
            var article = (await catalog.LoadAsync(CancellationToken.None)).Articles.First();
            await using var scope = services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>().Articles
                .Where(item => item.Id == article.Id)
                .ExecuteUpdateAsync(update => update.SetProperty(item => item.Notes, "NotaDaFicha"));

            var reloaded = await catalog.LoadAsync(CancellationToken.None);

            Assert.Equal("NotaDaFicha", reloaded.Articles.Single(item => item.Id == article.Id).Notes);
        }
        finally
        {
            Cleanup(root, null, null);
        }
    }

    [Fact]
    public void Preview_prints_typed_notes_and_falls_back_to_the_article_notes()
    {
        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
        DocumentPreviewLine Line(string? notes, string? articleNotes) => new()
        {
            Code = "A", Designation = "Artigo", Quantity = 1, NetUnitPrice = 10m, VatPercentage = 23m,
            Notes = notes, ArticleNotes = articleNotes
        };
        var path = DocumentPreviewFile.Write(new DocumentPreview
        {
            Acronym = "FT",
            TypeName = "Fatura",
            Lines = [Line("NotaEscrita", "FichaTapada"), Line(" ", "NotaDaFicha"), Line(null, null)]
        });
        try
        {
            var text = ReadPdfText(path);
            Assert.Contains("NotaEscrita", text, StringComparison.Ordinal);
            Assert.Contains("NotaDaFicha", text, StringComparison.Ordinal);
            Assert.DoesNotContain("FichaTapada", text, StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static async Task<IServiceProvider> ConfigureReadyToIssueFtAsync(DirectoryInfo root)
    {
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

    private static void Cleanup(DirectoryInfo root, string? pdfFirst, string? pdfSecond)
    {
        foreach (var path in new[] { pdfFirst, pdfSecond })
        {
            if (path is not null && File.Exists(path))
            {
                File.Delete(path);
            }
        }

        if (AppComposition.Services is IDisposable disposable)
        {
            disposable.Dispose();
        }

        AppLogging.CloseAndFlush();
        SqliteConnection.ClearAllPools();
        try
        {
            root.Delete(true);
        }
        catch
        {
            // Temp directories may stay locked briefly on Linux CI.
        }
    }

    private static string ReadPdfText(string path)
    {
        using var document = UglyToad.PdfPig.PdfDocument.Open(path);
        return string.Concat(document.GetPages().Select(page => page.Text));
    }
}