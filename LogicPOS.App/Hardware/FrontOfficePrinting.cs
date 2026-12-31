using System.Text;
using LogicPOS.Application.Features.System;
using LogicPOS.Core;
using LogicPOS.Core.Fiscal;
using LogicPOS.Core.FrontOffice;
using LogicPOS.Core.Licensing;
using Microsoft.Extensions.DependencyInjection;

namespace LogicPOS.App.Hardware;

internal static class FrontOfficePrinting
{
    private static Encoding? _cp860;

    private static Encoding Cp860
    {
        get
        {
            if (_cp860 is not null)
            {
                return _cp860;
            }

            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            _cp860 = Encoding.GetEncoding(860, new EncoderReplacementFallback("?"), new DecoderReplacementFallback("?"));
            return _cp860;
        }
    }

    private static string? PrintBlockedMessage()
    {
        var license = AppComposition.Services?.GetService<ILicenseModule>();
        return license is { PrintEnabled: false }
            ? "A impressão está indisponível sem licença válida."
            : null;
    }

    private static async Task<bool> IsBackOfficeOnlyAsync()
    {
        var mode = AppComposition.Services?.GetService<IOperationMode>();
        return mode is not null && await mode.IsBackOfficeOnlyAsync();
    }

    /// <summary>
    /// Prints the issued document on the terminal thermal printer (GTK ThermalPrintingService.PrintInvoice).
    /// Returns an error message, or null when printed or when the terminal has no thermal printer.
    /// </summary>
    public static async Task<(bool Handled, string? Error)> TryReprintInvoiceAsync(
        Guid documentId,
        int copies,
        string reason,
        bool isSecondCopy = true)
    {
        var blocked = PrintBlockedMessage();
        if (blocked is not null)
        {
            return (false, blocked);
        }

        var circulation = await TryTransportCirculationBlockAsync(documentId);
        if (circulation is not null)
        {
            return (true, circulation);
        }

        if (await IsBackOfficeOnlyAsync())
        {
            // BackOffice mode always prints A4 via the Windows spooler — never thermal.
            return (false, null);
        }

        var source = AppComposition.Services?.GetService<IThermalPrintSource>();
        if (source is null || documentId == Guid.Empty)
        {
            return (false, null);
        }

        try
        {
            var job = await source.GetInvoiceJobAsync(documentId);
            if (job is null)
            {
                return (true, "Não há impressora térmica configurada neste terminal. Configure-a em Configuração → Terminais / Impressoras.");
            }

            var count = Math.Max(1, copies);
            var payload = ThermalInvoiceRenderer.Render(job, isSecondCopy);
            for (var copy = 0; copy < count; copy++)
            {
                await ThermalPrinterOutput.SendAsync(job.Printer, job.Document.Number, payload);
            }

            try
            {
                var motive = string.IsNullOrWhiteSpace(reason)
                    ? (isSecondCopy ? "Segunda via" : "Reimpressão")
                    : reason.Trim();
                await source.RegisterReprintAsync(documentId, count, motive, secondPrint: isSecondCopy);
            }
            catch
            {
                // The copies are already on paper
            }

            return (true, null);
        }
        catch (Exception exception)
        {
            return (true, exception.Message);
        }
    }

    public static async Task<string?> PrintInvoiceAsync(Guid documentId)
    {
        if (await ShouldUseA4PrintAsync(documentId) && await IssuedSaleUsesA4Async(documentId))
        {
            return await PrintA4OriginalAsync(documentId);
        }

        var attempt = await TryPrintInvoiceAsync(documentId);
        return attempt.Error;
    }

    /// <summary>First print on the paper picked in the payment. The paper of the type is not applied.</summary>
    public static async Task<string?> PrintInvoiceAsync(Guid documentId, bool a4)
    {
        if (a4 == false)
        {
            return (await TryPrintInvoiceAsync(documentId, forceTicket: true)).Error;
        }

        await TryOpenSaleDrawerAsync(documentId);
        return await PrintA4OriginalAsync(documentId);
    }

    /// <summary>The ticket print opens the drawer. An FS or FR on A4 has to open it here.</summary>
    private static async Task TryOpenSaleDrawerAsync(Guid documentId)
    {
        if (PrintBlockedMessage() is not null)
        {
            return;
        }

        try
        {
            var source = AppComposition.Services?.GetService<IThermalPrintSource>();
            var job = source is null ? null : await source.GetInvoiceJobAsync(documentId);
            if (job is { OpenDrawer: true } && PosDocumentRules.UsesThermalPrinter(job.Document.Type))
            {
                await OpenDrawerAsync(job.Printer);
            }
        }
        catch
        {
            // The document is issued; a failed drawer pulse must not report a print error.
        }
    }

    /// <summary>First copy on the Windows A4 printer. Records the print as not thermal.</summary>
    public static async Task<string?> PrintA4OriginalAsync(Guid documentId)
    {
        var blocked = PrintBlockedMessage();
        if (blocked is not null)
        {
            return blocked;
        }

        var circulation = await TryTransportCirculationBlockAsync(documentId);
        if (circulation is not null)
        {
            return circulation;
        }

        var documents = AppComposition.Services?.GetService<IPosDocumentService>();
        if (documents is null || documentId == Guid.Empty)
        {
            return "Não foi possível gerar o PDF.";
        }

        try
        {
            var path = await documents.CreateA4FileAsync(documentId);
            if (path is null)
            {
                return "Não foi possível gerar o PDF.";
            }

            var printer = await DefaultWindowsPrinterAsync(thermalDocument: false);
            var ok = await Task.Run(() => PdfWindowsPrint.PrintOrOpen(path, printer));
            if (ok == false)
            {
                return "Não foi possível enviar o documento para a impressora.";
            }

            var source = AppComposition.Services?.GetService<IThermalPrintSource>();
            var second = source is not null && await source.WasPrintedAsync(documentId);
            await TryRegisterA4PrintAsync(documentId, secondPrint: second);
            return null;
        }
        catch (PrintCancelledException)
        {
            return null;
        }
        catch (Exception exception)
        {
            return exception.Message;
        }
    }

    private static async Task<bool> IssuedSaleUsesA4Async(Guid documentId)
    {
        var source = AppComposition.Services?.GetService<IThermalPrintSource>();
        var job = source is null ? null : await source.GetInvoiceJobAsync(documentId);
        var type = job?.Document.Type;
        if (string.IsNullOrWhiteSpace(type))
        {
            return false;
        }

        return PosDocumentRules.IssuedDocumentUsesA4(type, ticketPaper: false);
    }

    /// <summary>
    /// Windows name of the terminal thermal printer, when that name is installed.
    /// A4 documents use <see cref="PdfPrinterMemory.LastA4Printer"/>, the last choice in Imprimir como or the PDF preview.
    /// </summary>
    public static async Task<string?> DefaultWindowsPrinterAsync(bool thermalDocument)
    {
        if (thermalDocument && await IsBackOfficeOnlyAsync() == false)
        {
            var thermal = await TerminalThermalWindowsNameAsync();
            if (string.IsNullOrWhiteSpace(thermal) == false)
            {
                return thermal;
            }
        }

        return PdfPrinterMemory.LastA4Printer();
    }

    public static async Task<bool> NamesTerminalThermalPrinterAsync(string? printerName)
    {
        if (string.IsNullOrWhiteSpace(printerName))
        {
            return false;
        }

        var source = AppComposition.Services?.GetService<IThermalPrintSource>();
        var settings = source is null ? null : await source.GetTerminalPrinterAsync();
        if (settings is null)
        {
            return false;
        }

        return string.Equals(settings.Designation, printerName.Trim(), StringComparison.OrdinalIgnoreCase)
            || string.Equals(settings.NetworkName, printerName.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<string?> TerminalThermalWindowsNameAsync()
    {
        var source = AppComposition.Services?.GetService<IThermalPrintSource>();
        var settings = source is null ? null : await source.GetTerminalPrinterAsync();
        if (settings is null)
        {
            return null;
        }

        IReadOnlyList<string> installed;
        try
        {
            installed = WindowsPrinters.Installed();
        }
        catch
        {
            return null;
        }

        return MatchInstalled(installed, settings.Designation) ?? MatchInstalled(installed, settings.NetworkName);
    }

    private static string? MatchInstalled(IReadOnlyList<string> installed, string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        return installed.FirstOrDefault(item => string.Equals(item, name.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Thermal attempt. <see cref="Unavailable"/> is the PDF fallback flag, independent of the message language.</summary>
    internal readonly record struct ThermalPrintAttempt(bool Handled, string? Error, bool Unavailable);

    /// <summary>
    /// The PDF preview prints A4 when thermal did not take the job, or when the terminal has no usable thermal printer.
    /// </summary>
    public static bool YieldsToPdfPrint(ThermalPrintAttempt attempt)
        => attempt.Handled == false || attempt.Unavailable;

    /// <summary>
    /// Same as <see cref="PrintInvoiceAsync"/>, but also tells whether a thermal printer handled the document.
    /// </summary>
    public static async Task<ThermalPrintAttempt> TryPrintInvoiceAsync(Guid documentId, bool forceTicket = false)
    {
        var blocked = PrintBlockedMessage();
        if (blocked is not null)
        {
            return new ThermalPrintAttempt(false, blocked, false);
        }

        var circulation = await TryTransportCirculationBlockAsync(documentId);
        if (circulation is not null)
        {
            return new ThermalPrintAttempt(true, circulation, false);
        }

        if (await IsBackOfficeOnlyAsync())
        {
            // BackOffice mode always prints A4 via the Windows spooler — never thermal.
            return new ThermalPrintAttempt(false, null, false);
        }

        var source = AppComposition.Services?.GetService<IThermalPrintSource>();
        if (source is null || documentId == Guid.Empty)
        {
            return new ThermalPrintAttempt(false, null, false);
        }

        try
        {
            var job = await source.GetInvoiceJobAsync(documentId);
            if (job is null)
            {
                return new ThermalPrintAttempt(
                    true,
                    "Não há impressora térmica configurada neste terminal. Configure-a em Configuração → Terminais / Impressoras.",
                    true);
            }

            if (forceTicket == false
                && PosDocumentRules.IssuedDocumentUsesA4(job.Document.Type, ticketPaper: false)
                && await ShouldUseA4PrintAsync(documentId))
            {
                return new ThermalPrintAttempt(false, null, false);
            }

            var alreadyPrinted = await source.WasPrintedAsync(documentId);
            if (PosDocumentRules.IsCreditNote(job.Document.Type))
            {
                await ThermalPrinterOutput.SendAsync(job.Printer, job.Document.Number, ThermalInvoiceRenderer.Render(job));
                await ThermalPrinterOutput.SendAsync(
                    job.Printer,
                    job.Document.Number,
                    ThermalInvoiceRenderer.Render(job, isSecondCopy: true));
            }
            else
            {
                await ThermalPrinterOutput.SendAsync(
                    job.Printer,
                    job.Document.Number,
                    ThermalInvoiceRenderer.Render(job, isSecondCopy: alreadyPrinted));
            }

            if (job.OpenDrawer)
            {
                try
                {
                    await OpenDrawerAsync(job.Printer);
                }
                catch
                {
                    // The invoice is already printed; a failed drawer pulse must not report a print error
                }
            }

            try
            {
                if (alreadyPrinted && PosDocumentRules.IsCreditNote(job.Document.Type) == false)
                {
                    await source.RegisterReprintAsync(documentId, 1, "Segunda via", secondPrint: true);
                }
                else
                {
                    await source.RegisterPrintAsync(documentId);
                }
            }
            catch
            {
                // The ticket is already on paper; a failed print record must not report a print error
            }

            return new ThermalPrintAttempt(true, null, false);
        }
        catch (ThermalPrinterNotFoundException exception)
        {
            return new ThermalPrintAttempt(true, exception.Message, true);
        }
        catch (Exception exception)
        {
            return new ThermalPrintAttempt(true, exception.Message, false);
        }
    }

    /// <summary>Records a successful A4/PDF spooler job (not used for save-to-file or e-mail).</summary>
    public static async Task TryRegisterA4PrintAsync(Guid documentId, bool secondPrint = false)
    {
        var source = AppComposition.Services?.GetService<IThermalPrintSource>();
        if (source is null || documentId == Guid.Empty)
        {
            return;
        }

        try
        {
            if (secondPrint)
            {
                await source.RegisterReprintAsync(
                    documentId,
                    1,
                    "Segunda via",
                    isThermalPrint: false,
                    secondPrint: true);
            }
            else
            {
                await source.RegisterPrintAsync(documentId, isThermalPrint: false);
            }
        }
        catch
        {
            // The document is already on paper; a failed audit must not surface as a print error.
        }
    }

    /// <summary>Reprints via the Windows A4/PDF path (BackOffice and non-ticket documents).</summary>
    public static async Task<(bool Handled, string? Error, bool Cancelled)> TryReprintA4Async(
        Guid documentId,
        int copies,
        string reason,
        bool isSecondCopy,
        string? printer)
    {
        var blocked = PrintBlockedMessage();
        if (blocked is not null)
        {
            return (false, blocked, false);
        }

        var circulation = await TryTransportCirculationBlockAsync(documentId);
        if (circulation is not null)
        {
            return (true, circulation, false);
        }

        var documents = AppComposition.Services?.GetService<IPosDocumentService>();
        if (documents is null || documentId == Guid.Empty)
        {
            return (true, "Não foi possível gerar o PDF.", false);
        }

        try
        {
            var path = await documents.CreateA4FileAsync(documentId);
            if (path is null)
            {
                return (true, "Não foi possível gerar o PDF.", false);
            }

            var count = Math.Max(1, copies);
            var copiesSent = 0;
            var cancelled = false;
            for (var copy = 0; copy < count; copy++)
            {
                try
                {
                    var ok = await Task.Run(() => PdfWindowsPrint.PrintOrOpen(path, printer));
                    if (ok == false)
                    {
                        throw new InvalidOperationException("Não foi possível enviar o documento para a impressora.");
                    }

                    copiesSent++;
                }
                catch (PrintCancelledException)
                {
                    cancelled = true;
                    break;
                }
            }

            if (copiesSent == 0)
            {
                return (true, null, cancelled);
            }

            var source = AppComposition.Services?.GetService<IThermalPrintSource>();
            if (source is not null)
            {
                try
                {
                    var wasPrinted = await source.WasPrintedAsync(documentId);
                    var motive = string.IsNullOrWhiteSpace(reason)
                        ? (isSecondCopy ? "Segunda via" : "Reimpressão")
                        : reason.Trim();
                    await source.RegisterReprintAsync(
                        documentId,
                        copiesSent,
                        motive,
                        isThermalPrint: false,
                        secondPrint: wasPrinted);
                }
                catch
                {
                    // Copies are already on paper.
                }
            }

            return (true, null, cancelled);
        }
        catch (Exception exception)
        {
            return (true, exception.Message, false);
        }
    }

    public static async Task<bool> ShouldUseA4PrintAsync(string? acronymOrNumber)
    {
        var backOfficeOnly = await IsBackOfficeOnlyAsync();
        return PosDocumentRules.ChoosePrintPaper(acronymOrNumber, null, null, false, backOfficeOnly).Ticket == false;
    }

    /// <summary>Paper of a stored document, including a credit note that follows its source.</summary>
    public static async Task<bool> ShouldUseA4PrintAsync(Guid documentId)
    {
        var documents = AppComposition.Services?.GetService<IPosDocumentService>();
        if (documents is null || documentId == Guid.Empty)
        {
            return true;
        }

        return await documents.UsesTicketPaperAsync(documentId) == false;
    }

    /// <summary>
    /// Prints the kitchen ticket when TICKET_PRINT_TICKET is on (GTK ThermalPrintingService.PrintTicket).
    /// Returns null when printing is off, there is no printer, or the ticket was sent.
    /// </summary>
    public static async Task<string?> PrintOrderTicketAsync(string table, IReadOnlyList<PosTicketLine> lines)
    {
        var blocked = PrintBlockedMessage();
        if (blocked is not null)
        {
            return blocked;
        }

        var source = AppComposition.Services?.GetService<IThermalPrintSource>();
        if (source is null || lines.Count == 0 || await source.IsOrderTicketEnabledAsync() == false)
        {
            return null;
        }

        var printer = await source.GetTerminalPrinterAsync();
        if (printer is null)
        {
            return "Não há impressora térmica configurada neste terminal. Configure-a em Configuração → Terminais / Impressoras.";
        }

        try
        {
            await ThermalPrinterOutput.SendAsync(printer, "Pedido", RenderOrderTicket(table, lines, printer.ColumnsNormal));
            return null;
        }
        catch (Exception exception)
        {
            return exception.Message;
        }
    }

    public static async Task<string?> PrintParkingPaymentTicketAsync(decimal total, string paymentToken)
    {
        var blocked = PrintBlockedMessage();
        if (blocked is not null)
        {
            return blocked;
        }

        var source = AppComposition.Services?.GetService<IThermalPrintSource>();
        if (source is null)
        {
            return "Não há impressora térmica configurada neste terminal. Configure-a em Configuração → Terminais / Impressoras.";
        }

        var printer = await source.GetTerminalPrinterAsync();
        if (printer is null)
        {
            return "Não há impressora térmica configurada neste terminal. Configure-a em Configuração → Terminais / Impressoras.";
        }

        try
        {
            var payload = RenderParkingPaymentTicket(total, paymentToken, printer.ColumnsNormal);
            await ThermalPrinterOutput.SendAsync(printer, "Pagamento", payload);
            return null;
        }
        catch (Exception exception)
        {
            return exception.Message;
        }
    }

    private static byte[] RenderParkingPaymentTicket(decimal total, string paymentToken, int columns)
    {
        var width = Math.Max(16, columns);
        var text = new StringBuilder();
        text.AppendLine("TALÃO DE PAGAMENTO");
        text.AppendLine(new string('-', width));
        text.AppendLine(DateTime.Now.ToString("dd/MM/yyyy HH:mm"));
        text.AppendLine($"Total: {MoneyFormat.Format(total)}");
        text.AppendLine($"Método: {paymentToken}");
        text.AppendLine(new string('-', width));
        text.AppendLine();
        var payload = new List<byte> { 0x1B, 0x40, 0x1B, 0x74, 0x03 };
        payload.AddRange(Cp860.GetBytes(text.ToString()));
        payload.AddRange([0x1B, 0x64, 0x04, 0x1D, 0x56, 0x00]);
        return payload.ToArray();
    }

    private static byte[] RenderOrderTicket(string table, IReadOnlyList<PosTicketLine> lines, int columns)
    {
        var width = Math.Max(16, columns);
        var text = new StringBuilder();
        text.AppendLine("PEDIDO");
        text.AppendLine(new string('-', width));
        if (string.IsNullOrWhiteSpace(table) == false)
        {
            text.AppendLine(table);
        }

        text.AppendLine(DateTime.Now.ToString("dd/MM/yyyy HH:mm"));
        text.AppendLine(new string('-', width));
        foreach (var line in lines)
        {
            text.AppendLine($"{line.Quantity:0.###}  {line.Designation}");
        }

        text.AppendLine();
        text.AppendLine();
        var payload = new List<byte> { 0x1B, 0x40, 0x1B, 0x74, 0x03 };
        payload.AddRange(Cp860.GetBytes(text.ToString()));
        payload.AddRange([0x1B, 0x64, 0x04, 0x1D, 0x56, 0x00]);
        return payload.ToArray();
    }

    /// <summary>
    /// ESC/POS cash-drawer pulse (ESC p 0 25 250) on the terminal thermal printer.
    /// Returns an error when there is no printer; null when the pulse was sent.
    /// </summary>
    public static async Task<string?> OpenDrawerAsync()
    {
        const string missingPrinter =
            "Não há impressora térmica configurada neste terminal. Configure-a em Configuração → Terminais / Impressoras.";
        var source = AppComposition.Services?.GetService<IThermalPrintSource>();
        if (source is null)
        {
            return missingPrinter;
        }

        var printer = await source.GetTerminalPrinterAsync();
        if (printer is null)
        {
            return missingPrinter;
        }

        try
        {
            await OpenDrawerAsync(printer);
            return null;
        }
        catch (Exception exception)
        {
            return exception.Message;
        }
    }

    public static Task OpenDrawerAsync(ThermalPrinterSettings printer)
        => ThermalPrinterOutput.SendAsync(printer, "Gaveta", [0x1B, 0x70, 0x00, 0x19, 0xFA]);

    public static async Task<string?> PrintCashMovementAsync(string title, decimal amount, string? note, decimal drawerTotal)
    {
        var blocked = PrintBlockedMessage();
        if (blocked is not null)
        {
            return blocked;
        }

        var printer = await TerminalPrinterAsync();
        if (printer is null)
        {
            return "Não há impressora térmica configurada neste terminal. Configure-a em Configuração → Terminais / Impressoras.";
        }

        var width = Math.Max(16, printer.ColumnsNormal);
        var payload = RenderLines(lines =>
        {
            lines.Add(title.ToUpperInvariant());
            lines.Add(new string('-', width));
            lines.Add(DateTime.Now.ToString("dd/MM/yyyy HH:mm"));
            lines.Add(Pair("Valor", amount.ToString("0.00"), width));
            if (string.IsNullOrWhiteSpace(note) == false)
            {
                lines.Add(note.Trim());
            }

            lines.Add(Pair("Total em caixa", drawerTotal.ToString("0.00"), width));
        });
        return await SendAsync(printer, title, payload);
    }

    public static async Task<string?> PrintCashReportAsync(PosCashReport report)
    {
        var blocked = PrintBlockedMessage();
        if (blocked is not null)
        {
            return blocked;
        }

        var printer = await TerminalPrinterAsync();
        if (printer is null)
        {
            return "Não há impressora térmica configurada neste terminal. Configure-a em Configuração → Terminais / Impressoras.";
        }

        return await SendAsync(printer, report.Title, RenderCashReport(report, printer.ColumnsNormal));
    }

    public static async Task<string?> PrintTestAsync(ThermalPrinterSettings printer)
    {
        var blocked = PrintBlockedMessage();
        if (blocked is not null)
        {
            return blocked;
        }

        var width = Math.Max(16, printer.ColumnsNormal);
        var payload = RenderLines(lines =>
        {
            lines.Add("TESTE DE IMPRESSÃO");
            lines.Add(new string('-', width));
            lines.Add(printer.Designation ?? string.Empty);
            lines.Add(Pair("Papel", $"{printer.PaperWidthMm} mm", width));
            lines.Add(DateTime.Now.ToString("dd/MM/yyyy HH:mm"));
        });
        return await SendAsync(printer, "Teste", payload);
    }

    private static async Task<ThermalPrinterSettings?> TerminalPrinterAsync()
    {
        var source = AppComposition.Services?.GetService<IThermalPrintSource>();
        return source is null ? null : await source.GetTerminalPrinterAsync();
    }

    private static async Task<string?> SendAsync(ThermalPrinterSettings printer, string documentName, byte[] payload)
    {
        try
        {
            await ThermalPrinterOutput.SendAsync(printer, documentName, payload);
            return null;
        }
        catch (Exception exception)
        {
            return exception.Message;
        }
    }

    private static byte[] RenderCashReport(PosCashReport report, int columns)
    {
        var width = Math.Max(16, columns);
        return RenderLines(lines =>
        {
            lines.Add(report.Title.ToUpperInvariant());
            if (string.IsNullOrWhiteSpace(report.Subtitle) == false)
            {
                lines.Add(report.Subtitle);
            }

            lines.Add(new string('-', width));
            lines.Add(Pair("Abertura", report.OpenedAt.ToString("dd/MM/yyyy HH:mm"), width));
            if (report.ClosedAt is DateTime closed)
            {
                lines.Add(Pair("Fecho", closed.ToString("dd/MM/yyyy HH:mm"), width));
            }

            lines.Add(Pair("Fundo de caixa", report.OpeningCash.ToString("0.00"), width));
            lines.Add(Pair("Entradas", report.CashIn.ToString("0.00"), width));
            lines.Add(Pair("Saídas", report.CashOut.ToString("0.00"), width));
            lines.Add(Pair("Total em caixa", report.ClosingCash.ToString("0.00"), width));
            AppendGroup(lines, width, "Famílias", report.Families);
            AppendGroup(lines, width, "Pagamentos", report.Payments);
        });
    }

    private static void AppendGroup(List<string> lines, int width, string title, IReadOnlyList<PosCashReportLine> rows)
    {
        if (rows.Count == 0)
        {
            return;
        }

        lines.Add(string.Empty);
        lines.Add(title.ToUpperInvariant());
        foreach (var row in rows)
        {
            var right = $"{row.Quantity:0.##}  {row.Total:0.00}";
            lines.Add(Pair(string.IsNullOrWhiteSpace(row.Name) ? "—" : row.Name, right, width));
        }
    }

    private static byte[] RenderLines(Action<List<string>> fill)
    {
        var lines = new List<string>();
        fill(lines);
        lines.Add(string.Empty);
        lines.Add(string.Empty);
        var text = new StringBuilder();
        foreach (var line in lines)
        {
            text.AppendLine(line);
        }

        var payload = new List<byte> { 0x1B, 0x40, 0x1B, 0x74, 0x03 };
        payload.AddRange(Cp860.GetBytes(text.ToString()));
        payload.AddRange([0x1B, 0x64, 0x04, 0x1D, 0x56, 0x00]);
        return payload.ToArray();
    }

    private static async Task<string?> TryTransportCirculationBlockAsync(Guid documentId)
    {
        if (documentId == Guid.Empty)
        {
            return null;
        }

        var scopes = AppComposition.Services?.GetService<IServiceScopeFactory>();
        if (scopes is null)
        {
            return null;
        }

        var system = AppComposition.Services?.GetService<ISystemInformationService>();
        return await TransportGuideCirculationGate.TryGetRefusalForPortugalAsync(scopes, system, documentId);
    }

    private static string Pair(string left, string right, int width)
    {
        if (left.Length + right.Length + 1 > width)
        {
            var keep = Math.Max(0, width - right.Length - 1);
            left = keep == 0 ? string.Empty : left[..keep];
        }

        return left.PadRight(Math.Max(left.Length, width - right.Length)) + right;
    }
}
