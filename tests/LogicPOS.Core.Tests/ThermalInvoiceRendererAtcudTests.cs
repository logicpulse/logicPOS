using System.Text;
using LogicPOS.App.Hardware;
using LogicPOS.Core.FrontOffice;

namespace LogicPOS.Core.Tests;

public sealed class ThermalInvoiceRendererAtcudTests
{
    [Fact]
    public void EscPos_omits_atcud_line_when_series_has_no_at_validation_code()
    {
        var bytes = ThermalInvoiceRenderer.Render(BuildJob(atcud: "-1", atDocCodeId: null));
        var text = Decode(bytes);
        Assert.DoesNotContain("ATCUD", text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void EscPos_prints_atcud_line_when_series_has_at_validation_code()
    {
        var bytes = ThermalInvoiceRenderer.Render(BuildJob(atcud: "ABC1234X-1", atDocCodeId: "ABC1234X"));
        var text = Decode(bytes);
        Assert.Contains("ATCUD: ABC1234X-1", text, StringComparison.Ordinal);
    }

    [Fact]
    public void EscPos_prints_atcud_from_qr_when_stored_value_is_a_placeholder()
    {
        var job = BuildJob(atcud: "-5", atDocCodeId: null, qr: "A:210803177*H:ATCOD10-5*R:2543");
        var text = Decode(ThermalInvoiceRenderer.Render(job));
        Assert.Contains("ATCUD: ATCOD10-5", text, StringComparison.Ordinal);
    }

    [Fact]
    public void EscPos_second_copy_says_segunda_via()
    {
        var text = Decode(ThermalInvoiceRenderer.Render(BuildJob(atcud: "-1", atDocCodeId: null), isSecondCopy: true));
        Assert.Contains("2.ª Via", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Original", text, StringComparison.Ordinal);
    }

    [Fact]
    public void EscPos_narrow_totals_stay_within_32_columns()
    {
        var job = BuildJob(
            atcud: "-1",
            atDocCodeId: null,
            printer: new ThermalPrinterSettings { ColumnsNormal = 36, ColumnsBold = 33, ColumnsSmall = 48 });
        var text = Decode(ThermalInvoiceRenderer.Render(job));
        var amount = 1.23m.ToString("F2", System.Globalization.CultureInfo.CurrentCulture);
        // The grand-total label is localised (e.g. "Total do Documento" in pt-PT), so match on "Total" plus the amount.
        var total = text.Split('\n').First(line =>
            line.Contains("Total", StringComparison.Ordinal) && line.Contains(amount, StringComparison.Ordinal));
        // ESC/POS style commands (ESC E 0, ESC M 1, ...) take no column on paper.
        var printable = System.Text.RegularExpressions.Regex.Replace(total, "\u001B[EMa!d][\u0000-\u0004]", string.Empty);
        Assert.True(printable.TrimEnd('\r').Length <= 32);
    }

    [Theory]
    [InlineData(48, 64)]
    [InlineData(32, 32)]
    public void EscPos_prints_the_whole_exemption_reason(int columns, int smallColumns)
    {
        var job = BuildJob(
            atcud: "-1",
            atDocCodeId: null,
            printer: new ThermalPrinterSettings { ColumnsNormal = columns, ColumnsBold = columns, ColumnsSmall = smallColumns },
            exemptionReason: "IVA - não confere direito à dedução");
        var text = Decode(ThermalInvoiceRenderer.Render(job)).Replace('\n', ' ');
        Assert.Contains("IVA - não confere direito à dedução", text, StringComparison.Ordinal);
    }

    private static ThermalInvoiceJob BuildJob(
        string? atcud,
        string? atDocCodeId,
        string? qr = null,
        ThermalPrinterSettings? printer = null,
        string? exemptionReason = null)
        => new()
        {
            Printer = printer ?? new ThermalPrinterSettings(),
            PrintQrCode = false,
            Company = new ThermalCompany
            {
                Name = "Test Co",
                FiscalNumber = "123456789"
            },
            Document = new ThermalDocument
            {
                Type = "FS",
                Number = "FS 2026A1/1",
                Date = new DateTime(2026, 10, 15),
                Currency = "EUR",
                CustomerName = "Consumidor final",
                CustomerFiscalNumber = "999999990",
                Lines =
                [
                    new ThermalDocumentLine
                    {
                        Designation = "Artigo",
                        Quantity = 1,
                        UnitPrice = 1,
                        TotalNet = 1,
                        TotalTax = exemptionReason is null ? 0.23m : 0m,
                        TotalFinal = exemptionReason is null ? 1.23m : 1m,
                        Tax = exemptionReason is null ? 23 : 0,
                        VatExemptionReason = exemptionReason
                    }
                ],
                TotalNet = 1,
                TotalTax = exemptionReason is null ? 0.23m : 0m,
                TotalFinal = exemptionReason is null ? 1.23m : 1m,
                Atcud = atcud,
                AtDocCodeId = atDocCodeId,
                AtQrCode = qr
            }
        };

    private static string Decode(byte[] payload)
    {
        return Encoding.UTF8.GetString(payload);
    }
}
