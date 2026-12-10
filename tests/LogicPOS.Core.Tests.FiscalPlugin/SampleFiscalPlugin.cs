using LogicPOS.Core.Fiscal;
using LogicPOS.Domain.Services;
using Microsoft.Extensions.DependencyInjection;

namespace LogicPOS.Core.Tests.FiscalPlugin;

public static class SampleFiscalComposition
{
    public static void AddFiscal(IServiceCollection services)
    {
        services.AddScoped<IDocumentHasher, SampleDocumentHasher>();
        services.AddSingleton<IFiscalModule, SampleFiscalPlugin>();
    }
}

/// <summary>
/// Fixed hash long enough for the AT 4-character extract. The plugin still returns
/// a non-AT payload so the host must replace it.
/// </summary>
public sealed class SampleDocumentHasher : IDocumentHasher
{
    public const string Hash = "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789abcd";

    public Task<string> GenerateDocumentHashAsync(
        Guid seriesId,
        string documentNumber,
        string documentDate,
        string systemEntryDate,
        decimal grossTotal,
        CancellationToken ct = default)
        => Task.FromResult(Hash);

    public Task<string> GenerateReceiptHashAsync(
        string lastReceiptNumber,
        string documentNumber,
        string documentDate,
        string systemEntryDate,
        decimal grossTotal,
        CancellationToken ct = default)
        => Task.FromResult(Hash);

    public string GenerateHash4Chars(string hash) =>
        string.IsNullOrEmpty(hash) || hash.Length < 31
            ? string.Empty
            : $"{hash[0]}{hash[10]}{hash[20]}{hash[30]}";
}

public sealed class SampleFiscalPlugin : IFiscalModule
{
    public bool IsAvailable => true;

    public FiscalPrint DescribePrint(FiscalDocument document)
        => new()
        {
            CodeLine = "MARK " + document.Number,
            QrPayload = "QR " + document.Number
        };

    public Task<SaftExportResult> ExportSaftAsync(DateTime start, DateTime end, CancellationToken cancellationToken = default)
        => Task.FromResult(SaftExportResult.CompletedWithoutFile());

    public Task<string?> RegisterSeriesAsync(Guid seriesId, CancellationToken cancellationToken = default)
        => Task.FromResult<string?>(null);

    public Task<string?> RequestSeriesCodeAsync(int year, string documentType, CancellationToken cancellationToken = default)
        => Task.FromResult<string?>(null);

    public Task<string?> NotifyCancellationAsync(Guid documentId, string reason, CancellationToken cancellationToken = default)
        => Task.FromResult<string?>(null);
}
