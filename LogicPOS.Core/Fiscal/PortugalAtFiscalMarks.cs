using System.Globalization;
using LogicPOS.Application.Features.Finance.Documents;

namespace LogicPOS.Core.Fiscal;

/// <summary>
/// Portugal certified edition: the stored QR is the AT payload (fields A–S), and the
/// print line carries the hash and the certificate number. A plugin that returns the
/// document number, or a line without «/AT», does not replace those marks.
/// </summary>
public static class PortugalAtFiscalMarks
{
    public static bool IsAtPayload(string? value) =>
        string.IsNullOrWhiteSpace(value) == false
        && value.AsSpan().TrimStart().StartsWith("A:", StringComparison.Ordinal);

    public static string? PayloadOrPlugin(FiscalDocument document, string? pluginPayload)
    {
        if (IsAtPayload(pluginPayload))
        {
            return pluginPayload;
        }

        var built = Build(document);
        return string.IsNullOrWhiteSpace(built) ? pluginPayload : built;
    }

    public static string? CertificationLine(string? pluginLine, string? hash, bool portugalCertified)
    {
        if (portugalCertified == false)
        {
            return pluginLine;
        }

        if (pluginLine?.Contains("/AT", StringComparison.Ordinal) == true)
        {
            return pluginLine;
        }

        var built = DocumentCertificationText.Build(true, false, false, hash);
        return string.IsNullOrWhiteSpace(built) ? pluginLine : built;
    }

    public static string? Build(FiscalDocument document)
    {
        if (string.IsNullOrWhiteSpace(document.IssuerFiscalNumber))
        {
            return null;
        }

        var hash4 = DocumentCertificationText.ExtractHash4Chars(document.Hash);
        if (string.IsNullOrEmpty(hash4))
        {
            return null;
        }

        AtQrTaxBreakdown breakdown;
        if (document.TaxBreakdown is not null)
        {
            breakdown = document.TaxBreakdown;
        }
        else if (document.TotalNet == 0m && document.TotalTax == 0m)
        {
            breakdown = AtQrTaxBreakdown.Empty;
        }
        else if (document.TotalTax == 0m)
        {
            breakdown = new AtQrTaxBreakdown([new AtQrTaxBucket("PT", "ISE", document.TotalNet, 0m)]);
        }
        else
        {
            breakdown = new AtQrTaxBreakdown([new AtQrTaxBucket("PT", "NOR", document.TotalNet, document.TotalTax)]);
        }

        return DocumentAtQrPayload.Build(new AtQrPayloadInput(
            document.IssuerFiscalNumber,
            document.CustomerFiscalNumber ?? string.Empty,
            string.IsNullOrWhiteSpace(document.CustomerCountry) ? "PT" : document.CustomerCountry,
            document.Type,
            string.IsNullOrWhiteSpace(document.Status) ? "N" : document.Status,
            document.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            document.Number,
            document.Atcud,
            breakdown,
            document.TotalTax,
            document.TotalFinal,
            hash4,
            WithholdingTaxAmount: document.WithholdingTaxAmount,
            CurrencyAcronym: document.CurrencyAcronym,
            ExchangeRate: document.ExchangeRate));
    }
}
