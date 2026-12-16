using LogicPOS.Domain.Entities.Finance.Calculations;
using LogicPOS.Application.Features.System;
using LogicPOS.Core.Authentication;
using LogicPOS.Core.Fiscal;
using LogicPOS.Domain.Entities;
using LogicPOS.Persistence.Database;
using LogicPOS.Persistence.Interceptors;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LogicPOS.Core.FrontOffice;

public sealed class LocalThermalPrintSource : IThermalPrintSource
{
    private readonly IServiceScopeFactory _scopes;
    private readonly ILoginService _login;
    private readonly IAuditingInformationService? _auditing;

    public LocalThermalPrintSource(
        IServiceScopeFactory scopes,
        ILoginService login,
        IAuditingInformationService? auditing = null)
    {
        _scopes = scopes;
        _login = login;
        _auditing = auditing;
    }

    public async Task<ThermalInvoiceJob?> GetInvoiceJobAsync(Guid documentId, CancellationToken cancellationToken = default)
    {
        var terminalId = await ResolveTerminalIdAsync(cancellationToken);
        if (terminalId is null)
        {
            return null;
        }

        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        var terminal = await database.Terminals
            .AsNoTracking()
            .Where(item => item.Id == terminalId)
            .Select(item => new
            {
                item.Designation,
                Thermal = item.ThermalPrinter == null || item.ThermalPrinter.IsDeleted
                    ? null
                    : new
                    {
                        item.ThermalPrinter.Designation,
                        item.ThermalPrinter.NetworkName,
                        item.ThermalPrinter.ThermalMaxCharsPerLineNormal,
                        item.ThermalPrinter.ThermalMaxCharsPerLineNormalBold,
                        item.ThermalPrinter.ThermalMaxCharsPerLineSmall
                    },
                Fallback = item.Printer == null || item.Printer.IsDeleted || item.Printer.Type!.ThermalPrinter == false
                    ? null
                    : new
                    {
                        item.Printer.Designation,
                        item.Printer.NetworkName,
                        item.Printer.ThermalMaxCharsPerLineNormal,
                        item.Printer.ThermalMaxCharsPerLineNormalBold,
                        item.Printer.ThermalMaxCharsPerLineSmall
                    }
            })
            .FirstOrDefaultAsync(cancellationToken);
        var chosen = terminal?.Thermal ?? terminal?.Fallback;
        if (chosen is null)
        {
            return null;
        }

        var printer = new ThermalPrinterSettings
        {
            Designation = chosen.Designation,
            NetworkName = chosen.NetworkName,
            ColumnsNormal = chosen.ThermalMaxCharsPerLineNormal ?? ThermalPrinterSettings.DefaultColumnsNormal,
            ColumnsBold = chosen.ThermalMaxCharsPerLineNormalBold ?? ThermalPrinterSettings.DefaultColumnsBold,
            ColumnsSmall = chosen.ThermalMaxCharsPerLineSmall ?? ThermalPrinterSettings.DefaultColumnsSmall
        };

        var document = await database.Documents
            .AsNoTracking()
            .Where(item => item.Id == documentId)
            .Select(doc => new ThermalDocument
            {
                Type = doc.Type,
                Number = doc.Number,
                Date = doc.CreatedAt,
                Currency = doc.Currency!.Acronym,
                CustomerName = doc.Customer.Name,
                CustomerAddress = doc.Customer.Address,
                CustomerZipCode = doc.Customer.ZipCode,
                CustomerCity = doc.Customer.City,
                CustomerCountry = doc.Customer.Country,
                CustomerFiscalNumber = PosDocumentRules.ThermalCustomerFiscalNumber(doc.Customer.FiscalNumber),
                PaymentCondition = doc.PaymentConditionId != null ? doc.PaymentCondition!.Designation : null,
                PaymentMethods = doc.PaymentMethods!.Select(payment => payment.PaymentMethod!.Designation).ToList(),
                Lines = doc.Details!.OrderBy(detail => detail.CreatedAt).Select(detail => new ThermalDocumentLine
                {
                    Designation = detail.Designation,
                    Tax = detail.Tax.Percentage,
                    TaxDesignation = detail.Tax.Designation,
                    Quantity = detail.TaxBase != null ? VatOnlyNote.DeclaredQuantity : detail.Quantity,
                    TaxBase = detail.TaxBase,
                    Unit = detail.Unit,
                    UnitPrice = detail.Price,
                    Discount = detail.Discount,
                    TotalNet = detail.TotalNet,
                    TotalTax = detail.TotalTax,
                    TotalFinal = detail.TotalFinal,
                    VatExemptionReason = detail.VatExemptionReason
                }).ToList(),
                TotalNet = doc.TotalNet,
                TotalTax = doc.TotalTax,
                TotalFinal = doc.TotalFinal,
                WithholdingTaxAmount = doc.WithholdingTaxAmount,
                CurrencyAcronym = doc.Currency!.Acronym,
                ExchangeRate = doc.ExchangeRate,
                Notes = doc.Notes,
                Hash = doc.Hash,
                Status = doc.Status,
                Atcud = doc.ATCUD,
                AtQrCode = doc.ATQRCode
            })
            .FirstOrDefaultAsync(cancellationToken);
        if (document is null)
        {
            return null;
        }

        var seriesValidation = await database.Documents
            .AsNoTracking()
            .Where(item => item.Id == documentId)
            .Select(item => item.Series!.ATDocCodeValidationSeries)
            .FirstOrDefaultAsync(cancellationToken);
        document.AtDocCodeId = seriesValidation;
        document.Atcud = AtcudFormat.OrFallback(document.Atcud, seriesValidation, document.Number);
        if (PosDocumentRules.IsCreditNote(document.Type))
        {
            var parentId = await database.Documents
                .AsNoTracking()
                .Where(item => item.Id == documentId)
                .Select(item => item.ParentId)
                .FirstOrDefaultAsync(cancellationToken);
            if (parentId is Guid id && id != Guid.Empty)
            {
                document.OriginNumber = await database.Documents
                    .AsNoTracking()
                    .Where(item => item.Id == id)
                    .Select(item => item.Number)
                    .FirstOrDefaultAsync(cancellationToken);
            }

            ApplyCreditNotePaperAmounts(document);
        }

        var parameters = await database.PreferenceParameters
            .AsNoTracking()
            .Select(item => new { item.Token, item.Value })
            .ToListAsync(cancellationToken);
        string? Value(string token) => parameters.FirstOrDefault(item => item.Token == token)?.Value;

        var storedCustomerFiscal = await database.Documents.AsNoTracking()
            .Where(item => item.Id == documentId)
            .Select(item => item.Customer.FiscalNumber)
            .FirstOrDefaultAsync(cancellationToken);

        var storedAtQr = document.AtQrCode;
        var fiscalModule = scope.ServiceProvider.GetService<IFiscalModule>();
        var fiscalDocument = new FiscalDocument
        {
            Type = document.Type,
            Number = document.Number,
            Hash = document.Hash,
            Status = document.Status,
            Atcud = document.Atcud,
            QrPayload = storedAtQr,
            WithholdingTaxAmount = document.WithholdingTaxAmount,
            CurrencyAcronym = document.CurrencyAcronym,
            ExchangeRate = document.ExchangeRate,
            TotalNet = document.TotalNet,
            TotalTax = document.TotalTax,
            TotalFinal = document.TotalFinal,
            Date = document.Date,
            CustomerFiscalNumber = PosDocumentRules.AtQrCustomerFiscalNumber(storedCustomerFiscal),
            CustomerCountry = document.CustomerCountry,
            IssuerFiscalNumber = PosDocumentRules.AtQrIssuerFiscalNumber(Value("COMPANY_FISCALNUMBER")),
            CountryCode = document.CustomerCountry,
            TaxBreakdown = await LocalAtQrTaxes.ReadAsync(database, documentId, storedAtQr, cancellationToken)
        };
        FiscalQrOnPrint.ResolveForPrint(
            storedAtQr,
            fiscalModule,
            fiscalDocument,
            out var fiscalCodeLine,
            out var atQrForPrint);
        var system = scope.ServiceProvider.GetRequiredService<ISystemInformationService>();
        var portugalCertified = ThermalFiscalPrintRules.IsPortugalCertifiedFiscalEdition(
            fiscalModule,
            system.IsPortugal());
        fiscalCodeLine = PortugalAtFiscalMarks.CertificationLine(fiscalCodeLine, document.Hash, portugalCertified);
        if (portugalCertified && PortugalAtFiscalMarks.IsAtPayload(atQrForPrint) == false)
        {
            var rebuilt = PortugalAtFiscalMarks.PayloadOrPlugin(fiscalDocument, atQrForPrint);
            if (PortugalAtFiscalMarks.IsAtPayload(rebuilt))
            {
                atQrForPrint = rebuilt;
            }
        }

        if (string.IsNullOrWhiteSpace(fiscalCodeLine) == false)
        {
            document.FiscalCodeLine = fiscalCodeLine;
        }

        if (string.IsNullOrWhiteSpace(atQrForPrint) == false)
        {
            document.AtQrCode = atQrForPrint;
        }

        var openDrawer = PosDocumentRules.IsCreditNote(document.Type) == false
            && await database.DocumentTypes
                .AsNoTracking()
                .AnyAsync(item => item.IsDeleted == false && item.Acronym == document.Type && item.PrintOpenDrawer, cancellationToken);

        var qrMethod = int.TryParse(Value("QRCODE_METHOD"), out var parsedMethod) ? parsedMethod : 1;

        return new ThermalInvoiceJob
        {
            Printer = printer,
            Document = document,
            TerminalName = terminal!.Designation,
            OpenDrawer = openDrawer,
            PrintQrCode = bool.TryParse(Value("PRINT_QRCODE"), out var printQr) == false || printQr,
            PortugalCertifiedFiscalEdition = portugalCertified,
            QrCodeMethod = qrMethod,
            Company = new ThermalCompany
            {
                Name = Value("COMPANY_NAME"),
                BusinessName = Value("COMPANY_BUSINESS_NAME"),
                Address = Value("COMPANY_ADDRESS"),
                PostalCode = Value("COMPANY_POSTALCODE"),
                City = Value("COMPANY_CITY"),
                CountryCode2 = Value("COMPANY_COUNTRY_CODE2"),
                Phone = Value("COMPANY_TELEPHONE"),
                MobilePhone = Value("COMPANY_MOBILEPHONE"),
                Email = Value("COMPANY_EMAIL"),
                Website = Value("COMPANY_WEBSITE"),
                FiscalNumber = Value("COMPANY_FISCALNUMBER"),
                TicketFinalLine1 = Value("TICKET_FOOTER_LINE1"),
                TicketFinalLine2 = Value("TICKET_FOOTER_LINE2")
            }
        };
    }

    public async Task<ThermalPrinterSettings?> GetTerminalPrinterAsync(CancellationToken cancellationToken = default)
    {
        var terminalId = await ResolveTerminalIdAsync(cancellationToken);
        if (terminalId is null)
        {
            return null;
        }

        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        var row = await database.Terminals
            .AsNoTracking()
            .Where(item => item.Id == terminalId)
            .Select(item => new
            {
                Thermal = item.ThermalPrinter == null || item.ThermalPrinter.IsDeleted ? null : item.ThermalPrinter,
                Fallback = item.Printer == null || item.Printer.IsDeleted || item.Printer.Type!.ThermalPrinter == false
                    ? null
                    : item.Printer
            })
            .FirstOrDefaultAsync(cancellationToken);
        var chosen = row?.Thermal ?? row?.Fallback;
        if (chosen is null)
        {
            return null;
        }

        return new ThermalPrinterSettings
        {
            Designation = chosen.Designation,
            NetworkName = chosen.NetworkName,
            ColumnsNormal = chosen.ThermalMaxCharsPerLineNormal ?? ThermalPrinterSettings.DefaultColumnsNormal,
            ColumnsBold = chosen.ThermalMaxCharsPerLineNormalBold ?? ThermalPrinterSettings.DefaultColumnsBold,
            ColumnsSmall = chosen.ThermalMaxCharsPerLineSmall ?? ThermalPrinterSettings.DefaultColumnsSmall
        };
    }

    public async Task<CustomerDisplaySettings?> GetCustomerDisplayAsync(CancellationToken cancellationToken = default)
    {
        var terminalId = await ResolveTerminalIdAsync(cancellationToken);
        if (terminalId is null)
        {
            return null;
        }

        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        var display = await database.Terminals
            .AsNoTracking()
            .Where(item => item.Id == terminalId && item.PoleDisplay != null && item.PoleDisplay.IsDeleted == false)
            .Select(item => new
            {
                item.PoleDisplay!.COMPort,
                item.PoleDisplay.CharactersPerLine,
                item.PoleDisplay.StandByLine1,
                item.PoleDisplay.StandByLine2
            })
            .FirstOrDefaultAsync(cancellationToken);
        if (display is null || string.IsNullOrWhiteSpace(display.COMPort))
        {
            return null;
        }

        return new CustomerDisplaySettings
        {
            ComPort = display.COMPort,
            Columns = display.CharactersPerLine == 0 ? 20 : (int)display.CharactersPerLine,
            StandByLine1 = display.StandByLine1,
            StandByLine2 = display.StandByLine2
        };
    }

    private static void ApplyCreditNotePaperAmounts(ThermalDocument document)
    {
        document.TotalNet = PosDocumentRules.CreditNotePaperAmount(document.TotalNet);
        document.TotalTax = PosDocumentRules.CreditNotePaperAmount(document.TotalTax);
        document.TotalFinal = PosDocumentRules.CreditNotePaperAmount(document.TotalFinal);
        foreach (var line in document.Lines)
        {
            line.Quantity = PosDocumentRules.CreditNotePaperAmount(line.Quantity);
            line.UnitPrice = PosDocumentRules.CreditNotePaperAmount(line.UnitPrice);
            line.TotalNet = PosDocumentRules.CreditNotePaperAmount(line.TotalNet);
            line.TotalTax = PosDocumentRules.CreditNotePaperAmount(line.TotalTax);
            line.TotalFinal = PosDocumentRules.CreditNotePaperAmount(line.TotalFinal);
        }
    }

    public async Task<bool> IsOrderTicketEnabledAsync(CancellationToken cancellationToken = default)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        var value = await database.PreferenceParameters
            .AsNoTracking()
            .Where(item => item.IsDeleted == false && item.Token == "TICKET_PRINT_TICKET")
            .Select(item => item.Value)
            .FirstOrDefaultAsync(cancellationToken);
        return IsOn(value);
    }

    public async Task RegisterPrintAsync(Guid documentId, bool isThermalPrint = true, CancellationToken cancellationToken = default)
    {
        await AddPrintAsync(documentId, 1, null, secondPrint: false, isThermalPrint, cancellationToken);
    }

    public async Task<bool> WasPrintedAsync(Guid documentId, CancellationToken cancellationToken = default)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        return await database.DocumentPrints.AsNoTracking()
            .AnyAsync(item => item.IsDeleted == false && item.DocumentId == documentId, cancellationToken);
    }

    public Task RegisterReprintAsync(
        Guid documentId,
        int copies,
        string reason,
        bool isThermalPrint = true,
        bool secondPrint = true,
        CancellationToken cancellationToken = default)
        => AddPrintAsync(documentId, Math.Max(1, copies), reason, secondPrint, isThermalPrint, cancellationToken);

    private async Task AddPrintAsync(
        Guid documentId,
        int copies,
        string? reason,
        bool secondPrint,
        bool isThermalPrint,
        CancellationToken cancellationToken)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        database.DocumentPrints.Add(new DocumentPrint
        {
            DocumentId = documentId,
            PrintCopies = copies,
            PrintMotive = reason,
            SecondPrint = secondPrint,
            IsThermalPrint = isThermalPrint,
            Designation = secondPrint ? "Segunda via" : "Original"
        });
        await database.SaveChangesAsync(cancellationToken);
    }

    private async Task<Guid?> ResolveTerminalIdAsync(CancellationToken cancellationToken)
    {
        var auditingId = _auditing?.GetTerminalId();
        if (auditingId is Guid id && id != Guid.Empty)
        {
            return id;
        }

        return await _login.GetFirstTerminalIdAsync(cancellationToken);
    }

    private static bool IsOn(string? value)
        => string.Equals(value, "true", StringComparison.OrdinalIgnoreCase) || value == "1";
}
