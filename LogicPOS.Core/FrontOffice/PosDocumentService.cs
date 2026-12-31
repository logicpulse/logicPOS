using LogicPOS.Application.Features.Finance.Documents;
using System.Reflection;
using System.Net;
using System.Net.Mail;
using System.Net.Mime;
using LogicPOS.Application.Features.Company;
using LogicPOS.Application.Features.System;
using LogicPOS.Core;
using LogicPOS.Core.BackOffice;
using LogicPOS.Core.Fiscal;
using LogicPOS.Core.Licensing;
using LogicPOS.Domain.Entities.Finance.Calculations;
using LogicPOS.Domain.Entities.Finance.Documents.Documents.Create;
using LogicPOS.Domain.Entities;
using LogicPOS.Domain.Entities.Documents;
using LogicPOS.Domain.Entities.Dtos;
using LogicPOS.Domain.Enums;
using LogicPOS.Domain.Repositories;
using LogicPOS.Domain.Services;
using LogicPOS.Domain.ValueObjects;
using LogicPOS.Persistence.Database;
using LogicPOS.Shared.Features.Company;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using PdfDocument = LogicPOS.Application.Features.Finance.Documents.PdfGeneration.Document;
using PdfDocumentDetail = LogicPOS.Application.Features.Finance.Documents.PdfGeneration.DocumentDetail;
using PdfPaymentMethod = LogicPOS.Application.Features.Finance.Documents.PdfGeneration.PaymentMethod;
using PdfReceipt = LogicPOS.Application.Features.Finance.Documents.PdfGeneration.Receipt;

namespace LogicPOS.Core.FrontOffice;

public sealed class PosSaleLine
{
    public PosSaleLine(
        Guid articleId,
        decimal quantity,
        decimal netUnitPrice,
        decimal discount,
        Guid vatRateId,
        string? notes = null,
        string? serialNumber = null,
        decimal? unitPrice = null,
        bool priceWithVat = false,
        Guid? vatExemptionId = null,
        decimal? vatOnlyAmount = null)
    {
        ArticleId = articleId;
        Quantity = quantity;
        NetUnitPrice = netUnitPrice;
        Discount = discount;
        VatRateId = vatRateId;
        Notes = notes;
        SerialNumber = string.IsNullOrWhiteSpace(serialNumber) ? null : serialNumber.Trim();
        UnitPrice = unitPrice ?? netUnitPrice;
        PriceWithVat = priceWithVat;
        VatExemptionId = vatExemptionId;
        VatOnlyAmount = vatOnlyAmount;
    }

    /// <summary>VAT to correct on a credit or debit note that changes only the VAT; null on every other line.</summary>
    public decimal? VatOnlyAmount { get; }

    public Guid ArticleId { get; }

    public decimal Quantity { get; }

    public decimal NetUnitPrice { get; }

    public decimal Discount { get; }

    public Guid VatRateId { get; }

    public string? Notes { get; }

    public string? SerialNumber { get; }

    public decimal UnitPrice { get; }

    public bool PriceWithVat { get; }

    public Guid? VatExemptionId { get; }
}

public sealed class PosLookupItem
{
    public PosLookupItem(Guid id, string label)
        : this(id, label, string.Empty, string.Empty)
    {
    }

    public PosLookupItem(Guid id, string label, string? code)
        : this(id, label, code, string.Empty)
    {
    }

    public PosLookupItem(Guid id, string label, string? code, string? detail)
    {
        Id = id;
        Label = label;
        Code = code ?? string.Empty;
        Detail = detail ?? string.Empty;
    }

    public Guid Id { get; }

    public string Label { get; }

    public string Code { get; }

    /// <summary>Secondary line in searchable document pickers (customer, NIF, date).</summary>
    public string Detail { get; }

    public override string ToString() => Label;

    public static PosLookupItem ForDocument(
        Guid id,
        string type,
        string number,
        string? customerName = null,
        string? fiscalNumber = null,
        DateTime? createdAt = null)
    {
        // Document.Number already includes the series/type token (e.g. "FT 2026A864/1008").
        // Do not prefix Type again or the picker shows "FT FT …".
        var label = DocumentLabel(type, number);
        if (string.IsNullOrWhiteSpace(label))
        {
            label = id.ToString();
        }

        var parts = new List<string>();
        if (string.IsNullOrWhiteSpace(customerName) == false)
        {
            parts.Add(customerName.Trim());
        }

        if (string.IsNullOrWhiteSpace(fiscalNumber) == false)
        {
            parts.Add(fiscalNumber.Trim());
        }

        if (createdAt is DateTime when)
        {
            parts.Add(UiDateTimeFormat.FormatShortDate(when));
        }

        return new PosLookupItem(id, label, type, parts.Count == 0 ? null : string.Join(" · ", parts));
    }

    public static string DocumentLabel(string? type, string? number)
    {
        var typeToken = (type ?? string.Empty).Trim();
        var numberToken = (number ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(numberToken))
        {
            return typeToken;
        }

        if (string.IsNullOrWhiteSpace(typeToken)
            || numberToken.Equals(typeToken, StringComparison.OrdinalIgnoreCase)
            || numberToken.StartsWith(typeToken + " ", StringComparison.OrdinalIgnoreCase)
            || (numberToken.StartsWith(typeToken, StringComparison.OrdinalIgnoreCase)
                && numberToken.Length > typeToken.Length
                && char.IsLetter(numberToken[typeToken.Length]) == false))
        {
            return numberToken;
        }

        return $"{typeToken} {numberToken}";
    }
}

public sealed class PosVatOption
{
    public PosVatOption(Guid id, string label, decimal percentage)
    {
        Id = id;
        Label = label;
        Percentage = percentage;
    }

    public Guid Id { get; }

    public string Label { get; }

    public decimal Percentage { get; }

    public override string ToString() => Label;
}

public sealed class PosDocumentPaymentMethod
{
    public PosDocumentPaymentMethod(Guid paymentMethodId, decimal amount)
    {
        PaymentMethodId = paymentMethodId;
        Amount = amount;
    }

    public Guid PaymentMethodId { get; }

    public decimal Amount { get; }
}

public sealed class PosDocumentHeader
{
    public Guid? PaymentConditionId { get; init; }

    public Guid? CurrencyId { get; init; }

    public Guid? ParentDocumentId { get; init; }

    public string? PaymentToken { get; init; }

    /// <summary>Explicit payment lines for FS/FR (and similar). When set, preferred over <see cref="PaymentToken"/>.</summary>
    public IReadOnlyList<PosDocumentPaymentMethod>? PaymentMethods { get; init; }

    public string? Notes { get; init; }

    /// <summary>Desconto global em percentagem (ecrã de pagamento).</summary>
    public decimal DiscountPercent { get; init; }

    public bool IsDraft { get; init; }

    /// <summary>
    /// Credit-note preview only. <see cref="PosDocumentService.IssueDocumentAsync"/> does not insert a draft
    /// and does not reserve the source document quantity. Ignored for every other document type.
    /// </summary>
    public bool PreviewOnly { get; init; }

    public PosShipAddress? ShipTo { get; init; }

    public PosShipAddress? ShipFrom { get; init; }

    /// <summary>
    /// Customer address typed in the document window. Non-empty fields prevail over the customer record
    /// for this document only; the customer record is not changed.
    /// </summary>
    public PosCustomerAddress? CustomerAddress { get; init; }
}

public sealed class PosCustomerAddress
{
    public string? Address { get; init; }

    public string? ZipCode { get; init; }

    public string? City { get; init; }

    public static string? Prevail(string? typed, string? record)
    {
        return string.IsNullOrWhiteSpace(typed) ? record : typed.Trim();
    }
}

public sealed class PosShipAddress
{
    public string? Address { get; init; }

    public string? Region { get; init; }

    public string? PostalCode { get; init; }

    public string? City { get; init; }

    public string? Country { get; init; }

    public string? When { get; init; }

    public string? DeliveryId { get; init; }

    public string? WarehouseId { get; init; }

    public string? LocationId { get; init; }
}

public sealed class PosCompanyAddress
{
    public string Address { get; init; } = string.Empty;

    public string City { get; init; } = string.Empty;

    public string PostalCode { get; init; } = string.Empty;

    public string Country { get; init; } = "Portugal";
}

public sealed class PosCountryPostalRule
{
    public string Designation { get; init; } = string.Empty;

    public string Code2 { get; init; } = string.Empty;

    public string Code3 { get; init; } = string.Empty;

    public string ZipCodeRegex { get; init; } = string.Empty;
}

public static class PosDocumentRules
{
    public const string Unknown = "Desconhecido";

    /// <summary>
    /// GTK FrameworkUtils.GetDocumentTypeValidSourceDocuments — types that may appear as
    /// Documento de origem for at least one target document type.
    /// </summary>
    private static readonly HashSet<string> AllSourceDocumentTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "GR", "GT", "GA", "GC", "GD",
        "CM", "DC",
        "FC",
        "OR", "PF", "PP", "FP",
        "FT", "FS", "FR"
    };

    public static bool IsWayBill(string? acronym)
    {
        return string.IsNullOrWhiteSpace(acronym) == false && new DocumentTypeAnalyzer(acronym).IsWayBill();
    }

    /// <summary>
    /// GTK: Budget / Proforma disable the source-document picker entirely.
    /// </summary>
    public static bool AllowsSourceDocumentPicker(string? targetAcronym)
    {
        var type = NormalizeAcronym(targetAcronym);
        return type is not ("OR" or "PF" or "PP" or "FP");
    }

    /// <summary>GTK: Credit notes require a source document.</summary>
    public static bool RequiresSourceDocument(string? targetAcronym)
        => NormalizeAcronym(targetAcronym) == "NC";

    /// <summary>
    /// GTK GetDocumentTypeValidSourceDocuments mapped to acronyms for the selected target type.
    /// </summary>
    public static IReadOnlyList<string> ValidSourceTypesFor(string? targetAcronym)
    {
        var type = NormalizeAcronym(targetAcronym);
        return type switch
        {
            // Invoice, SimplifiedInvoice, InvoiceAndPayment, CurrentAccountInput
            "FT" or "FS" or "FR" or "CC" =>
            [
                "GR", "GT", "GA", "GC", "GD",
                "CM", "DC",
                "FC",
                "OR", "PF", "PP", "FP"
            ],
            // CreditNote — FT / FS / FR (InvoiceWayBill omitted: no Avalonia acronym)
            // Debit note rectifies the same documents
            "NC" or "ND" => ["FT", "FS", "FR"],
            // MovementOfGoods + WorkingDocuments (conference / consignation)
            "GR" or "GT" or "GA" or "GC" or "GD" or "CM" or "DC" or "FC" =>
            [
                "FT", "FS", "FR",
                "CM", "DC",
                "OR", "PF", "PP", "FP"
            ],
            _ => []
        };
    }

    /// <summary>
    /// GTK source filter: not disabled/draft, DocumentStatusStatus not A (cancelled) or F (invoiced),
    /// and type can be a parent for some target.
    /// </summary>
    public static bool CanUseAsSourceDocument(string? sourceType, string? statusCode, bool isDraft)
    {
        if (isDraft)
        {
            return false;
        }

        var status = (statusCode ?? string.Empty).Trim();
        if (status is "A" or "F"
            || string.Equals(status, "Anulado", StringComparison.OrdinalIgnoreCase)
            || string.Equals(status, "Faturado", StringComparison.OrdinalIgnoreCase)
            || string.Equals(status, "Rascunho", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var type = NormalizeAcronym(sourceType);
        return string.IsNullOrEmpty(type) == false && AllSourceDocumentTypes.Contains(type);
    }

    public static bool IsValidSourceForTarget(string? sourceType, string? targetAcronym)
    {
        var source = NormalizeAcronym(sourceType);
        if (string.IsNullOrEmpty(source) || AllowsSourceDocumentPicker(targetAcronym) == false)
        {
            return false;
        }

        return ValidSourceTypesFor(targetAcronym)
            .Any(item => string.Equals(item, source, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Target document types that may use <paramref name="sourceType"/> as Documento de origem
    /// (inverse of <see cref="ValidSourceTypesFor"/>). Order: NC first for invoices, then FT family, then guias.
    /// </summary>
    public static IReadOnlyList<string> ValidTargetTypesForSource(string? sourceType)
    {
        var source = NormalizeAcronym(sourceType);
        if (string.IsNullOrEmpty(source) || AllSourceDocumentTypes.Contains(source) == false)
        {
            return [];
        }

        // Prefer credit note for invoice-family sources; otherwise sales invoice, then guias / working docs.
        string[] candidates =
        [
            "NC",
            "FT", "FS", "FR", "CC",
            "GR", "GT", "GA", "GC", "GD",
            "CM", "DC", "FC"
        ];

        return candidates
            .Where(target => IsValidSourceForTarget(source, target))
            .ToList();
    }

    /// <summary>
    /// Default target when opening Novo documento from a listing row (first of
    /// <see cref="ValidTargetTypesForSource"/>: NC for FT/FS/FR; FT otherwise when compatible).
    /// </summary>
    public static string? PreferredTargetTypeForSource(string? sourceType)
        => ValidTargetTypesForSource(sourceType).FirstOrDefault();

    private static string NormalizeAcronym(string? acronym)
        => (acronym ?? string.Empty).Trim().ToUpperInvariant();

    public static bool RequiresNamedCustomer(string? acronym, bool isAngola = false)
    {
        _ = isAngola;
        // FR may use consumidor final (CIVA art. 40.º). NC uses the origin customer, including consumidor final.
        return acronym is "FT" or "ND";
    }

    /// <summary>FS e FR abrem com Consumidor Final. A fatura (FT) e os restantes tipos abrem sem cliente.</summary>
    public static bool DefaultsToFinalConsumer(string? acronym)
    {
        var token = NormalizeAcronym(acronym);
        return token is "FS" or "FR";
    }

    public const string FinalConsumerName = "Consumidor Final";

    /// <summary>
    /// Mesma identificação do portal: nome «Consumidor Final» ou NIF 999999990.
    /// </summary>
    public static bool IsFinalConsumerBuyer(string? name, string? fiscalNumber)
    {
        if (string.Equals(name?.Trim(), FinalConsumerName, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(fiscalNumber))
        {
            return false;
        }

        var digits = new string(fiscalNumber.Where(char.IsDigit).ToArray());
        return digits == FinalConsumerFiscalNumber;
    }

    /// <summary>Texto pt-PT de <c>dialog_message_cant_create_cc_document_with_default_entity</c>.</summary>
    public const string FinalConsumerInvoiceRefusal =
        "Não pode criar faturas com o cliente consumidor final ou com um cliente sem nome/NIF!\nUse um cliente válido e tente novamente.";

    /// <summary>
    /// Recusa só FT. FS e FR continuam a poder usar consumidor final. Null: o documento pode ser gravado.
    /// </summary>
    public static string? RefuseFinalConsumerInvoice(string? documentType, string? customerName, string? fiscalNumber)
    {
        if (NormalizeAcronym(documentType) != "FT")
        {
            return null;
        }

        return IsFinalConsumerBuyer(customerName, fiscalNumber) ? FinalConsumerInvoiceRefusal : null;
    }

    public const decimal ServiceSimplifiedInvoiceCap = 100m;

    public const decimal RetailSimplifiedInvoiceCap = 1000m;

    public const string ProductsClassAcronym = "P";

    public const string FinalConsumerFiscalNumber = "999999990";

    public sealed record SettledSaleContext(
        string? Module,
        decimal InvoiceTotal,
        bool IsAngola,
        bool RegimeArtigo53,
        bool VendedorAmbulante,
        bool AllLinesAreProducts,
        string? BuyerFiscalNumber);

    /// <summary>Restauração, café e estacionamento — teto de 100 €.</summary>
    public static bool UsesServiceHundredCap(string? module) => UsesServiceModeCap(module);

    public static bool UsesServiceModeCap(string? module)
    {
        var token = NormalizeModule(module);
        return token is "restaurant" or "cafe" or "parking";
    }

    public static bool UsesRetailMode(string? module)
    {
        var token = NormalizeModule(module);
        return token is "retail" or "bakery" or "butchery" or "clothingstore" or "hardwarestore"
            or "seafoodstore" or "shoestore";
    }

    public static bool ClosesWithPaymentTicketOnly(string? module) => NormalizeModule(module) == "parking";

    public static bool IsSujeitoPassivo(string? fiscalNumber)
    {
        var digits = NormalizeFiscalDigits(fiscalNumber);
        return digits.Length > 0 && (digits[0] is '5' or '6');
    }

    /// <summary>NIF do campo B do QR AT (dígitos; consumidor final usa 999999990).</summary>
    public static string AtQrCustomerFiscalNumber(string? storedFiscalNumber)
    {
        var digits = NormalizeFiscalDigits(storedFiscalNumber);
        return digits.Length == 0 ? FinalConsumerFiscalNumber : digits;
    }

    /// <summary>NIF do emitente no QR AT — apenas dígitos, sem espaços.</summary>
    public static string AtQrIssuerFiscalNumber(string? issuerFiscalNumber)
        => NormalizeFiscalDigits(issuerFiscalNumber);

    /// <summary>NIF impresso na face; vazio ou consumidor final genérico ficam fora do talão.</summary>
    public static string? ThermalCustomerFiscalNumber(string? storedFiscalNumber)
    {
        if (string.IsNullOrWhiteSpace(storedFiscalNumber))
        {
            return null;
        }

        var trimmed = storedFiscalNumber.Trim();
        return string.Equals(trimmed, FinalConsumerFiscalNumber, StringComparison.OrdinalIgnoreCase) ? null : trimmed;
    }

    public static string? ResolveInvoiceFaceFiscalNumber(string? typedNif, bool isFinalConsumer, string? customerFiscalNumber)
    {
        var typed = NormalizeFiscalDigits(typedNif);
        if (typed.Length > 0)
        {
            return string.Equals(typed, FinalConsumerFiscalNumber, StringComparison.OrdinalIgnoreCase) ? null : typedNif!.Trim();
        }

        if (isFinalConsumer)
        {
            return null;
        }

        return ThermalCustomerFiscalNumber(customerFiscalNumber);
    }

    public static string? ResolveBuyerFiscalNumberForCap(string? typedNif, bool isFinalConsumer, string? customerFiscalNumber)
    {
        var typed = NormalizeFiscalDigits(typedNif);
        if (typed.Length > 0)
        {
            return string.Equals(typed, FinalConsumerFiscalNumber, StringComparison.OrdinalIgnoreCase) ? null : typed;
        }

        if (isFinalConsumer)
        {
            return null;
        }

        return string.IsNullOrWhiteSpace(customerFiscalNumber) ? null : customerFiscalNumber.Trim();
    }

    public static decimal? ResolveSimplifiedInvoiceCap(SettledSaleContext context)
    {
        if (context.IsAngola)
        {
            return null;
        }

        if (context.RegimeArtigo53)
        {
            return null;
        }

        if (UsesServiceModeCap(context.Module))
        {
            return ServiceSimplifiedInvoiceCap;
        }

        var thousandPath = context.AllLinesAreProducts && IsSujeitoPassivo(context.BuyerFiscalNumber) == false
            && (UsesRetailMode(context.Module) || (context.VendedorAmbulante && UsesServiceModeCap(context.Module) == false));
        return thousandPath ? RetailSimplifiedInvoiceCap : ServiceSimplifiedInvoiceCap;
    }

    public static string ResolveSettledSaleDocumentType(SettledSaleContext context)
    {
        if (context.IsAngola)
        {
            return "FR";
        }

        var cap = ResolveSimplifiedInvoiceCap(context);
        if (cap is null || context.InvoiceTotal <= cap.Value)
        {
            return "FS";
        }

        return "FR";
    }

    /// <summary>Documento para venda liquidada no pagamento (Ok), por modo e total.</summary>
    public static string ResolveSettledSaleDocumentType(string? module, decimal invoiceTotal, bool isAngola)
        => ResolveSettledSaleDocumentType(new SettledSaleContext(module, invoiceTotal, isAngola, false, false, true, null));

    public static bool CanIssueSimplifiedInvoice(SettledSaleContext context)
    {
        var cap = ResolveSimplifiedInvoiceCap(context);
        return cap is null || context.InvoiceTotal <= cap.Value;
    }

    /// <summary>FS can be picked in the payment only where the automatic rule could issue it.</summary>
    public static bool CanChooseSimplifiedInvoice(SettledSaleContext context)
        => context.IsAngola == false && CanIssueSimplifiedInvoice(context);

    /// <summary>Type picked in the payment. No pick, or an FS over the cap, keeps the automatic type.</summary>
    public static string ResolveChosenDocumentType(SettledSaleContext context, string? chosen)
        => chosen switch
        {
            "FR" => chosen,
            _ => ResolveSettledSaleDocumentType(context)
        };

    /// <summary>Types the lines screen can issue from the bill, in the order they are shown.</summary>
    public static readonly IReadOnlyList<string> BillDocumentTypes = ["FS", "FR", "FT", "OR", "PF", "PP", "FP", "GT", "GR", "GC"];

    /// <summary>Only these are paid on the spot. The others are issued without asking for a payment.</summary>
    public static bool IsPaidOnIssue(string? acronym)
        => NormalizeAcronym(acronym) is "FS" or "FR";

    /// <summary>A budget, a proforma or a waybill does not invoice the sale, so the bill can stay open.</summary>
    public static bool InvoicesTheBill(string? acronym)
        => NormalizeAcronym(acronym) is "FS" or "FR" or "FT";

    /// <summary>One line discount worth the line and the customer discounts, for a document without a global one.</summary>
    public static decimal CombineDiscounts(decimal lineDiscount, decimal customerDiscount)
        => 100m - ((100m - lineDiscount) * (100m - customerDiscount) / 100m);

    public static string? ValidateCompanyBuyerForSettledSale(
        SettledSaleContext context,
        string? customerName,
        string? customerAddress,
        string? customerFiscalNumber,
        bool isFinalConsumer)
    {
        if (context.IsAngola || context.RegimeArtigo53)
        {
            return null;
        }

        if (IsSujeitoPassivo(context.BuyerFiscalNumber) == false)
        {
            return null;
        }

        var cap = ResolveSimplifiedInvoiceCap(context);
        if (cap is null || context.InvoiceTotal <= cap.Value)
        {
            return null;
        }

        if (isFinalConsumer
            || string.IsNullOrWhiteSpace(customerName)
            || string.IsNullOrWhiteSpace(customerAddress)
            || string.IsNullOrWhiteSpace(customerFiscalNumber))
        {
            return "Acima do teto, a fatura-recibo exige um cliente com nome, morada e o mesmo NIF.";
        }

        var buyer = NormalizeFiscalDigits(context.BuyerFiscalNumber);
        var customer = NormalizeFiscalDigits(customerFiscalNumber);
        return string.Equals(buyer, customer, StringComparison.OrdinalIgnoreCase)
            ? null
            : "Acima do teto, a fatura-recibo exige um cliente com nome, morada e o mesmo NIF.";
    }

    public static bool AllLinesAreProducts(IEnumerable<string?>? classAcronyms)
    {
        if (classAcronyms is null)
        {
            return false;
        }

        var list = classAcronyms as IReadOnlyList<string?> ?? classAcronyms.ToList();
        if (list.Count == 0)
        {
            return false;
        }

        return list.All(item => string.Equals(item, ProductsClassAcronym, StringComparison.OrdinalIgnoreCase));
    }

    private static string? NormalizeModule(string? module)
    {
        if (string.IsNullOrWhiteSpace(module))
        {
            return null;
        }

        return module.Trim().Replace(" ", string.Empty).Replace("-", string.Empty).Replace("_", string.Empty)
            .Replace("é", "e", StringComparison.OrdinalIgnoreCase)
            .ToLowerInvariant();
    }

    private static string NormalizeFiscalDigits(string? fiscalNumber)
    {
        if (string.IsNullOrWhiteSpace(fiscalNumber))
        {
            return string.Empty;
        }

        var chars = fiscalNumber.Where(char.IsLetterOrDigit).ToArray();
        return new string(chars).ToUpperInvariant();
    }

    public static bool IsCreditNote(string? acronym)
        => string.Equals(acronym, "NC", StringComparison.OrdinalIgnoreCase);

    /// <summary>FS and FR print on the terminal thermal printer. Accepts an acronym or a number such as "FS A001/1".</summary>
    public static bool UsesThermalPrinter(string? acronymOrNumber)
    {
        var token = FirstToken(acronymOrNumber);
        return string.Equals(token, "FS", StringComparison.OrdinalIgnoreCase)
            || string.Equals(token, "FR", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>FS and FR are front-office tickets. A credit note of either follows that paper.</summary>
    public static bool CreditNoteUsesTicket(string? sourceType) => UsesThermalPrinter(sourceType);

    /// <summary>
    /// Paper for one print. FS and FR stay on the ticket, including a reprint.
    /// FT stays on A4. A credit note follows the source: ticket when that FS or FR was issued on the ticket,
    /// A4 when the source was issued on A4. <paramref name="sourceIssuedOnTicket"/> is the source
    /// <c>DocumentPrint.IsThermalPrint</c> (null when the source has no print yet — then the source type decides).
    /// <see cref="DocumentPrintPaper.SecondCopy"/> is the 2.ª via mark and does not change the paper.
    /// </summary>
    public static DocumentPrintPaper ChoosePrintPaper(
        string? documentType,
        string? sourceType,
        bool? sourceIssuedOnTicket,
        bool alreadyPrinted,
        bool backOfficeOnly)
    {
        var ticket = backOfficeOnly == false && UsesTicketPaper(documentType, sourceType, sourceIssuedOnTicket);
        return new DocumentPrintPaper(ticket, alreadyPrinted);
    }

    private static bool UsesTicketPaper(string? documentType, string? sourceType, bool? sourceIssuedOnTicket)
    {
        if (IsCreditNote(documentType) == false)
        {
            return UsesThermalPrinter(documentType);
        }

        if (CreditNoteUsesTicket(sourceType) == false)
        {
            return false;
        }

        return sourceIssuedOnTicket != false;
    }

    /// <summary>
    /// The sale payment prints an FT on A4, and a credit note on A4 when the source was not a ticket.
    /// FS, FR and other tickets stay on the thermal printer. <paramref name="ticketPaper"/> is the
    /// result of <see cref="ChoosePrintPaper"/>.
    /// </summary>
    public static bool IssuedDocumentUsesA4(string? documentType, bool ticketPaper)
    {
        if (ticketPaper)
        {
            return false;
        }

        var token = FirstToken(documentType);
        return string.Equals(token, "FT", StringComparison.OrdinalIgnoreCase)
            || IsCreditNote(token);
    }

    /// <summary>Null when the source has no print yet. True when any stored print used the ticket.</summary>
    public static bool? SourceIssuedOnTicket(bool hasPrint, bool anyThermal)
        => hasPrint ? anyThermal : null;

    public readonly record struct DocumentPrintPaper(bool Ticket, bool SecondCopy);

    private static string? FirstToken(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var token = value.Trim().Split([' ', '\t'], 2, StringSplitOptions.RemoveEmptyEntries)[0];
        var slash = token.IndexOf('/');
        return slash > 0 ? token[..slash] : token;
    }

    /// <summary>Despacho n.º 8632/2014: printed documents do not show negative amounts.</summary>
    public static decimal CreditNotePaperAmount(decimal value) => Math.Abs(value);

    public static bool RequiresPaymentCondition(string? acronym)
        => string.IsNullOrWhiteSpace(acronym) == false
            && new DocumentTypeAnalyzer(acronym).RequiresPaymentCondition();

    /// <summary>
    /// FrontOffice "Fatura" / paid sale: default to Pronto Pagamento (PP) when the type requires a condition.
    /// </summary>
    public static Guid? ResolveImmediatePaymentConditionId(IEnumerable<PosLookupItem> conditions)
    {
        var list = conditions as IList<PosLookupItem> ?? conditions.ToList();
        if (list.Count == 0)
        {
            return null;
        }

        var pronto = list.FirstOrDefault(item =>
            string.Equals(item.Code, "PP", StringComparison.OrdinalIgnoreCase)
            || string.Equals(item.Label, "Pronto Pagamento", StringComparison.OrdinalIgnoreCase));
        return (pronto ?? list[0]).Id;
    }

    public static bool RequireFullPayment(string? acronym)
        => string.IsNullOrWhiteSpace(acronym) == false
            && new DocumentTypeAnalyzer(acronym).RequireFullPayment();

    /// <summary>FS/FR/VD/TRV: show and require payment-method lines (web Novo Documento).</summary>
    public static bool RequiresPaymentMethods(string? acronym)
        => string.IsNullOrWhiteSpace(acronym) == false
            && new DocumentTypeAnalyzer(acronym).UsesPaymentMethodsByAcronym();

    public static bool SupportsOptionalTransport(string? acronym)
    {
        return string.IsNullOrWhiteSpace(acronym) == false && new DocumentTypeAnalyzer(acronym).IsSalesInvoiceFamily();
    }

    public const string TransportCustomerCityRequired =
        "Falta a cidade do cliente. Preencha a cidade na morada do cliente antes de emitir o documento de transporte.";

    // The transport document copies the customer address from the customer record, and its city is mandatory.
    public static string? ValidateTransportCustomer(string? customerCity)
    {
        return string.IsNullOrWhiteSpace(customerCity) ? TransportCustomerCityRequired : null;
    }

    public static string? ValidateTransport(
        PosShipAddress destination,
        PosShipAddress origin,
        IReadOnlyList<PosCountryPostalRule> countries)
    {
        var shipTo = ToAddress(destination);
        var shipFrom = ToAddress(origin);
        if (shipTo.HasRequiredTransportFields(true) == false || IsPlaceholder(destination))
        {
            return "Preencha a morada de destino. O código postal é obrigatório.";
        }

        if (shipFrom.HasRequiredTransportFields(true) == false || IsPlaceholder(origin))
        {
            return "Preencha a morada de origem. O código postal é obrigatório.";
        }

        // A regra vem da ficha do país (tabelas auxiliares), não de um formato único.
        var destinationPostal = PostalRuleError(destination, countries, "destino");
        if (destinationPostal is not null)
        {
            return destinationPostal;
        }

        var originPostal = PostalRuleError(origin, countries, "origem");
        if (originPostal is not null)
        {
            return originPostal;
        }

        var dates = CheckTransportDates(ParseWhen(origin.When), ParseWhen(destination.When));
        if (dates.Message is not null)
        {
            return dates.Message;
        }

        if (ShipAddress.HasCompleteTransportData(shipTo, shipFrom, true) == false)
        {
            return "A data/hora de entrega tem de ser posterior à data/hora de expedição.";
        }

        return null;
    }

    public static (bool DispatchValid, bool ArrivalValid, string? Message) CheckTransportDates(DateTime? dispatch, DateTime? arrival)
    {
        var today = DateTime.Today;
        var dispatchValid = dispatch.HasValue && dispatch.Value.Date >= today;
        var arrivalOnOrAfterToday = arrival.HasValue && arrival.Value.Date >= today;
        // Compare full date/time — same calendar day with a later delivery time is valid.
        var arrivalAfterDispatch = dispatch.HasValue && arrival.HasValue && arrival.Value > dispatch.Value;
        var arrivalValid = arrivalOnOrAfterToday && arrivalAfterDispatch;

        string? message = null;
        if (dispatchValid == false && arrivalOnOrAfterToday == false)
        {
            message = "As datas de expedição e de entrega não podem ser anteriores a hoje.";
        }
        else if (dispatchValid == false)
        {
            message = "A data de expedição não pode ser anterior a hoje.";
        }
        else if (arrivalOnOrAfterToday == false)
        {
            message = "A data de entrega não pode ser anterior a hoje.";
        }
        else if (dispatch.HasValue && dispatch.Value <= DateTime.Now)
        {
            dispatchValid = false;
            message = "A hora de expedição já passou. Corrija a hora antes de emitir.";
        }
        else if (arrivalAfterDispatch == false)
        {
            message = "A data/hora de entrega tem de ser posterior à data/hora de expedição.";
        }

        return (dispatchValid, arrivalValid, message);
    }

    public static ShipAddress ToAddress(PosShipAddress address, IReadOnlyList<PosCountryPostalRule>? countries = null)
    {
        return new ShipAddress
        {
            AddressDetail = address.Address?.Trim(),
            Region = address.Region?.Trim(),
            PostalCode = address.PostalCode?.Trim(),
            City = address.City?.Trim(),
            Country = ToIsoCountry(address.Country, countries),
            DeliveryDate = ParseWhen(address.When),
            DeliveryID = address.DeliveryId?.Trim(),
            WarehouseID = address.WarehouseId?.Trim(),
            LocationID = address.LocationId?.Trim()
        };
    }

    /// <summary>Espanha na ficha fica ES na comunicação às Finanças.</summary>
    public static string ToIsoCountry(string? value, IReadOnlyList<PosCountryPostalRule>? countries)
    {
        var text = value?.Trim() ?? string.Empty;
        if (text.Length == 0)
        {
            return "PT";
        }

        if (countries is not null)
        {
            var match = FindCountry(countries, text);
            if (match is not null && string.IsNullOrWhiteSpace(match.Code2) == false)
            {
                return match.Code2.Trim().ToUpperInvariant();
            }
        }

        if (text.Equals("Portugal", StringComparison.OrdinalIgnoreCase) || text.Equals("PT", StringComparison.OrdinalIgnoreCase))
        {
            return "PT";
        }

        return text.Length == 2 ? text.ToUpperInvariant() : text;
    }

    private static bool IsPlaceholder(PosShipAddress address)
    {
        // O distrito é opcional: a AT não o exige e o botão Empresa preenche "Desconhecido".
        return IsUnknown(address.Address)
            || IsUnknown(address.City)
            || IsUnknown(address.Country)
            || IsPlaceholderPostal(address.PostalCode);
    }

    private static bool IsUnknown(string? value)
    {
        return string.IsNullOrWhiteSpace(value) || string.Equals(value.Trim(), Unknown, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsPlaceholderPostal(string? value)
    {
        var text = value?.Trim();
        return string.IsNullOrWhiteSpace(text) || text is "0000-000" or "000-000";
    }

    private static string? PostalRuleError(PosShipAddress address, IReadOnlyList<PosCountryPostalRule> countries, string side)
    {
        var country = FindCountry(countries, address.Country);
        var typed = string.IsNullOrWhiteSpace(address.Country) ? "Portugal" : address.Country.Trim();
        if (country is null)
        {
            return $"O país de {side} ({typed}) não está nas tabelas auxiliares.";
        }

        if (string.IsNullOrWhiteSpace(country.ZipCodeRegex))
        {
            return null;
        }

        var postal = address.PostalCode?.Trim() ?? string.Empty;
        bool matches;
        try
        {
            matches = System.Text.RegularExpressions.Regex.IsMatch(
                postal,
                country.ZipCodeRegex,
                System.Text.RegularExpressions.RegexOptions.CultureInvariant,
                TimeSpan.FromSeconds(1));
        }
        catch (ArgumentException)
        {
            return $"A regra de código postal de {CountryLabel(country)} nas tabelas auxiliares é inválida.";
        }
        catch (System.Text.RegularExpressions.RegexMatchTimeoutException)
        {
            return $"A regra de código postal de {CountryLabel(country)} demorou demasiado.";
        }

        return matches
            ? null
            : $"O código postal de {side} não cumpre a regra do país {CountryLabel(country)}.";
    }

    private static PosCountryPostalRule? FindCountry(IReadOnlyList<PosCountryPostalRule> countries, string? country)
    {
        var text = string.IsNullOrWhiteSpace(country) ? "Portugal" : country.Trim();
        return countries.FirstOrDefault(item =>
            string.Equals(item.Designation, text, StringComparison.OrdinalIgnoreCase)
            || string.Equals(item.Code2, text, StringComparison.OrdinalIgnoreCase)
            || string.Equals(item.Code3, text, StringComparison.OrdinalIgnoreCase));
    }

    private static string CountryLabel(PosCountryPostalRule country)
    {
        return string.IsNullOrWhiteSpace(country.Designation) ? country.Code2 : country.Designation;
    }

    /// <summary>
    /// O documento guarda o motivo como sigla (M06) ou código, não como identificador.
    /// </summary>
    public static Guid? MatchVatExemptionId(IEnumerable<PosLookupItem> reasons, string? storedCode, string? storedDesignation)
    {
        var code = storedCode?.Trim();
        var name = storedDesignation?.Trim();
        if (string.IsNullOrEmpty(code) && string.IsNullOrEmpty(name))
        {
            return null;
        }

        if (string.IsNullOrEmpty(code) == false)
        {
            foreach (var item in reasons)
            {
                if (item.Id == Guid.Empty)
                {
                    continue;
                }

                if (string.Equals(item.Code, code, StringComparison.OrdinalIgnoreCase)
                    || item.Label.StartsWith(code + " - ", StringComparison.OrdinalIgnoreCase))
                {
                    return item.Id;
                }
            }
        }

        if (string.IsNullOrEmpty(name))
        {
            return null;
        }

        foreach (var item in reasons)
        {
            if (item.Id == Guid.Empty)
            {
                continue;
            }

            var separator = item.Label.IndexOf(" - ", StringComparison.Ordinal);
            var labelName = (separator >= 0 ? item.Label[(separator + 3)..] : item.Label).Trim();
            if (string.Equals(labelName, name, StringComparison.OrdinalIgnoreCase))
            {
                return item.Id;
            }
        }

        return null;
    }

    private static DateTime? ParseWhen(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var text = value.Trim();
        if (DateTime.TryParseExact(text, "yyyy-MM-ddTHH:mm:ss", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var exact))
        {
            return exact;
        }

        return DateTime.TryParse(text, System.Globalization.CultureInfo.GetCultureInfo("pt-PT"), System.Globalization.DateTimeStyles.None, out var parsed)
            ? parsed
            : null;
    }
}

public sealed class PosCopiedLine
{
    public PosCopiedLine(
        Guid articleId,
        string code,
        string designation,
        decimal quantity,
        decimal price,
        decimal discount,
        Guid vatRateId,
        decimal vatPercentage,
        bool priceIncludesVat = false,
        string? serialNumber = null,
        string? notes = null,
        Guid? vatExemptionId = null,
        decimal? taxableBase = null,
        decimal vatAmount = 0m)
    {
        TaxableBase = taxableBase;
        VatAmount = vatAmount;
        ArticleId = articleId;
        Code = code;
        Designation = designation;
        Quantity = quantity;
        Price = price;
        Discount = discount;
        VatRateId = vatRateId;
        VatPercentage = vatPercentage;
        PriceIncludesVat = priceIncludesVat;
        SerialNumber = string.IsNullOrWhiteSpace(serialNumber) ? null : serialNumber.Trim();
        Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
        VatExemptionId = vatExemptionId;
    }

    public Guid ArticleId { get; }

    public string Code { get; }

    public string Designation { get; }

    public decimal Quantity { get; }

    public decimal Price { get; }

    public decimal Discount { get; }

    public Guid VatRateId { get; }

    public decimal VatPercentage { get; }

    /// <summary>Net amount as stored on the source line; null when the source line corrects only VAT.</summary>
    public decimal? TaxableBase { get; }

    public decimal VatAmount { get; }

    public bool PriceIncludesVat { get; }

    public string? SerialNumber { get; }

    public string? Notes { get; }

    public Guid? VatExemptionId { get; }
}

/// <summary>Full source document used to seed a new document from an existing one.</summary>
public sealed class PosDocumentCopySource
{
    public required string Type { get; init; }

    public Guid CustomerId { get; init; }

    public string? Notes { get; init; }

    public Guid? PaymentConditionId { get; init; }

    public Guid? CurrencyId { get; init; }

    public Guid? ParentDocumentId { get; init; }

    public PosShipAddress? ShipTo { get; init; }

    public PosShipAddress? ShipFrom { get; init; }

    public IReadOnlyList<PosCopiedLine> Lines { get; init; } = [];

    public decimal DocumentDiscount { get; init; }
}

public sealed class PosDocumentResult
{
    public const string SeriesMissingPrefix = "SERIES_MISSING:";

    private PosDocumentResult(bool succeeded, Guid documentId, string? number, string? error)
    {
        Succeeded = succeeded;
        DocumentId = documentId;
        Number = number;
        Error = error;
    }

    public bool Succeeded { get; }

    public Guid DocumentId { get; }

    public string? Number { get; }

    public string? Error { get; }

    /// <summary>True when the POS should ask before creating the fiscal year / document series.</summary>
    public bool NeedsSeriesConfirmation =>
        Succeeded == false
        && Error is not null
        && Error.StartsWith(SeriesMissingPrefix, StringComparison.Ordinal);

    public string? MissingSeriesDocumentType =>
        NeedsSeriesConfirmation ? Error![SeriesMissingPrefix.Length..] : null;

    public static PosDocumentResult Ok(string number) => new(true, Guid.Empty, number, null);

    public static PosDocumentResult Ok(Guid documentId, string number) => new(true, documentId, number, null);

    public static PosDocumentResult Fail(string error) => new(false, Guid.Empty, null, error);

    public static PosDocumentResult NeedSeriesConfirmation(string documentType) =>
        Fail($"{SeriesMissingPrefix}{documentType}");
}

public sealed class PosDocumentService : IPosDocumentService
{
    private const string SimplifiedInvoice = "FS";

    private readonly IServiceScopeFactory _scopes;
    private readonly ILicenseModule _license;
    private readonly ISystemInformationService _systemInformation;

    public PosDocumentService(
        IServiceScopeFactory scopes,
        ILicenseModule license,
        ISystemInformationService systemInformation)
    {
        _scopes = scopes;
        _license = license;
        _systemInformation = systemInformation;
    }

    public async Task<PosDocumentResult> IssueSimplifiedInvoiceAsync(
        Guid customerId,
        string? paymentToken,
        decimal discountPercent,
        decimal? amountDelivered,
        string? notes,
        IReadOnlyList<PosSaleLine> lines,
        string documentType = "FS",
        bool createMissingSeries = false,
        string? invoiceFaceFiscalNumber = null,
        IReadOnlyList<PosDocumentPaymentMethod>? paymentMethods = null,
        CancellationToken cancellationToken = default)
    {
        if (_license.DocumentsEnabled == false)
        {
            return PosDocumentResult.Fail("A criação de documentos está indisponível sem licença válida.");
        }

        if (lines.Count == 0)
        {
            return PosDocumentResult.Fail("O ticket não tem artigos.");
        }

        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        var finalConsumerRefusal = await RefuseFinalConsumerInvoiceAsync(
            database, documentType, customerId, cancellationToken);
        if (finalConsumerRefusal is not null)
        {
            return PosDocumentResult.Fail(finalConsumerRefusal);
        }

        var useMixedPayments = paymentMethods is { Count: > 1 };
        if (useMixedPayments == false && string.IsNullOrWhiteSpace(paymentToken))
        {
            return PosDocumentResult.Fail("Selecione um Método de Pagamento");
        }

        PaymentMethod? paymentMethod = null;
        CreateDocumentPaymentMethodDto[] paymentMethodDtos;
        if (useMixedPayments)
        {
            foreach (var portion in paymentMethods!)
            {
                if (portion.PaymentMethodId == Guid.Empty || portion.Amount <= 0)
                {
                    return PosDocumentResult.Fail("Indique o método de pagamento e o valor entregue.");
                }
            }

            var ids = paymentMethods.Select(item => item.PaymentMethodId).Distinct().ToList();
            var rows = await database.PaymentMethods
                .AsNoTracking()
                .Where(method => method.IsDeleted == false && ids.Contains(method.Id))
                .Select(method => new { method.Id, method.Token })
                .ToListAsync(cancellationToken);
            if (rows.Count != ids.Count)
            {
                return PosDocumentResult.Fail("Método de pagamento não encontrado.");
            }

            paymentMethodDtos = paymentMethods
                .Select(item => new CreateDocumentPaymentMethodDto(item.PaymentMethodId, item.Amount.Round()))
                .ToArray();
        }
        else
        {
            paymentMethod = await database.PaymentMethods
                .AsNoTracking()
                .FirstOrDefaultAsync(
                    method => method.IsDeleted == false && method.Token == paymentToken,
                    cancellationToken);

            if (paymentMethod is null)
            {
                return PosDocumentResult.Fail("Método de pagamento não encontrado.");
            }

            paymentMethodDtos = [new CreateDocumentPaymentMethodDto(paymentMethod.Id, 0)];
        }

        var seriesResult = await EnsureSeriesAsync(
            scope.ServiceProvider,
            database,
            documentType,
            createMissingSeries,
            cancellationToken);
        if (seriesResult.Succeeded == false)
        {
            return seriesResult;
        }

        var atSeriesRefusal = await RefuseMissingSeriesAtCodeAsync(
            scope.ServiceProvider,
            documentType,
            cancellationToken);
        if (atSeriesRefusal is not null)
        {
            return PosDocumentResult.Fail(Explain(atSeriesRefusal));
        }

        var country = SystemCountry;
        var useAgtRounding = UseAgtRoundingForDocuments();
        var details = lines.Select(line => ToCreateDetail(line, country, useAgtRounding)).ToList();

        Guid? paymentConditionId = null;
        if (PosDocumentRules.RequiresPaymentCondition(documentType))
        {
            var conditions = await database.PaymentConditions
                .AsNoTracking()
                .Where(item => item.IsDeleted == false)
                .OrderBy(item => item.Order)
                .ThenBy(item => item.Designation)
                .Select(item => new PosLookupItem(item.Id, item.Designation, item.Acronym))
                .ToListAsync(cancellationToken);
            paymentConditionId = PosDocumentRules.ResolveImmediatePaymentConditionId(conditions);
            if (paymentConditionId is null)
            {
                return PosDocumentResult.Fail("A condição de pagamento é obrigatória para este tipo de documento.");
            }
        }

        var dto = new CreateDocumentDto(
            Type: documentType,
            CustomerId: customerId,
            PaymentConditionId: paymentConditionId,
            CurrencyId: null,
            ParentId: null,
            ShipToAddress: null,
            ShipFromAddress: null,
            Discount: discountPercent,
            Customer: null,
            ExchangeRate: 1,
            TotalDelivery: useMixedPayments ? null : amountDelivered,
            Notes: string.IsNullOrWhiteSpace(notes) ? null : notes.Trim(),
            Details: details,
            PaymentMethods: paymentMethodDtos,
            IsDraft: false);

        var references = new DocumentReferences(
            scope.ServiceProvider.GetRequiredService<IDocumentRepository>(),
            scope.ServiceProvider.GetRequiredService<IPaymentMethodRepository>(),
            scope.ServiceProvider.GetRequiredService<IDocumentSeriesRepository>(),
            scope.ServiceProvider.GetRequiredService<ICurrencyRepository>(),
            scope.ServiceProvider.GetRequiredService<ICustomerRepository>(),
            scope.ServiceProvider.GetRequiredService<IPaymentConditionRepository>(),
            scope.ServiceProvider.GetRequiredService<IArticleRepository>(),
            scope.ServiceProvider.GetRequiredService<IVatRateRepository>(),
            scope.ServiceProvider.GetRequiredService<IVatExemptionReasonRepository>());

        var buyer = await database.Customers.AsNoTracking()
            .Where(item => item.Id == customerId && item.IsDeleted == false)
            .Select(item => new { item.Name, item.FiscalNumber })
            .FirstOrDefaultAsync(cancellationToken);
        var buyerIsFinalConsumer = buyer is not null
            && string.Equals(buyer.Name, "Consumidor Final", StringComparison.OrdinalIgnoreCase);

        var capRefusal = await RefuseSimplifiedInvoiceOutsideCapAsync(
            scope.ServiceProvider,
            database,
            documentType,
            isDraft: false,
            customerId,
            discountPercent,
            currencyId: null,
            exchangeRate: 1,
            details,
            invoiceFaceFiscalNumber,
            cancellationToken);
        if (capRefusal is not null)
        {
            return PosDocumentResult.Fail(capRefusal);
        }

        var created = await Document.CreateAsync(
            dto,
            references.DocumentRepository,
            references,
            scope.ServiceProvider.GetRequiredService<IDocumentHasher>(),
            country,
            terminalId: null,
            cancellationToken);

        if (created.IsFailure)
        {
            return PosDocumentResult.Fail(Explain(created.Error.Message));
        }

        var document = created.Value!;
        if (document.Customer is not null)
        {
            var face = PosDocumentRules.ResolveInvoiceFaceFiscalNumber(
                invoiceFaceFiscalNumber,
                buyerIsFinalConsumer,
                buyer?.FiscalNumber);
            if (string.IsNullOrWhiteSpace(face) == false)
            {
                document.Customer.FiscalNumber = face;
            }
            else if (buyerIsFinalConsumer)
            {
                document.Customer.FiscalNumber = PosDocumentRules.FinalConsumerFiscalNumber;
            }
        }

        if (useMixedPayments
            && document.PaymentMethods is { Count: > 1 })
        {
            var mixedError = PosMixedPaymentValidation.ValidatePortions(
                document.TotalFinal,
                document.PaymentMethods.Select(item => item.Amount).ToList());
            if (mixedError is not null)
            {
                return PosDocumentResult.Fail(mixedError);
            }
        }

        await database.Documents.AddAsync(document, cancellationToken);
        await ApplyDocumentStockAsync(database, document, isDraft: false, cancellationToken);
        await ApplyLocalFiscalMarksAsync(scope.ServiceProvider, document, cancellationToken);
        await database.SaveChangesAsync(cancellationToken);
        InvalidateCustomerSearchIfCreated(dto);
        return PosDocumentResult.Ok(document.Id, document.Number);
    }

    private static async Task<string?> RefuseFinalConsumerInvoiceAsync(
        LogicPOSDbContext database,
        string documentType,
        Guid customerId,
        CancellationToken cancellationToken)
    {
        if (customerId == CustomerWellKnownIds.FinalConsumer)
        {
            var byId = PosDocumentRules.RefuseFinalConsumerInvoice(
                documentType,
                PosDocumentRules.FinalConsumerName,
                PosDocumentRules.FinalConsumerFiscalNumber);
            if (byId is not null)
            {
                return byId;
            }
        }

        var buyer = await database.Customers.AsNoTracking()
            .Where(item => item.Id == customerId && item.IsDeleted == false)
            .Select(item => new { item.Name, item.FiscalNumber })
            .FirstOrDefaultAsync(cancellationToken);
        return buyer is null
            ? null
            : PosDocumentRules.RefuseFinalConsumerInvoice(documentType, buyer.Name, buyer.FiscalNumber);
    }

    private static void InvalidateCustomerSearchIfCreated(CreateDocumentDto dto)
    {
        if (dto.CustomerId is null && dto.Customer is not null)
        {
            AppComposition.Services?.GetService<PosCustomerService>()?.InvalidateSearch();
        }
    }

    /// <summary>
    /// Persists ATQRCode on local (non-draft) issue when the fiscal plugin returns a QrPayload.
    /// Public edition uses <see cref="NullFiscalModule"/> and leaves ATQRCode empty.
    /// </summary>
    private static async Task ApplyLocalFiscalMarksAsync(
        IServiceProvider services,
        Document document,
        CancellationToken cancellationToken)
    {
        if (document.IsDraft)
        {
            return;
        }

        string? issuerFiscalNumber = null;
        var companyInformation = services.GetService<ICompanyInformationService>();
        if (companyInformation is not null)
        {
            var company = await companyInformation.GetCompanyInformationAsync(cancellationToken);
            issuerFiscalNumber = company.FiscalNumber;
        }

        if (string.IsNullOrWhiteSpace(issuerFiscalNumber))
        {
            var preferences = services.GetRequiredService<LogicPOSDbContext>();
            issuerFiscalNumber = await preferences.PreferenceParameters.AsNoTracking()
                .Where(item => item.Token == "COMPANY_FISCALNUMBER")
                .Select(item => item.Value)
                .FirstOrDefaultAsync(cancellationToken);
        }

        var currency = document.Currency?.Acronym;
        if (currency is null && document.ExchangeRate > 0m && document.ExchangeRate != 1m)
        {
            currency = await services.GetRequiredService<ICurrencyRepository>()
                .GetAcronymAsync(document.CurrencyId, cancellationToken);
        }

        var fiscalDocument = ToFiscalDocument(document, issuerFiscalNumber, currency);
        var module = services.GetService<IFiscalModule>();
        if (string.IsNullOrWhiteSpace(document.ATQRCode))
        {
            var mark = FiscalMarks.Read(module, fiscalDocument);
            if (string.IsNullOrWhiteSpace(mark.QrPayload) == false)
            {
                document.ATQRCode = mark.QrPayload;
            }
        }

        var system = services.GetService<ISystemInformationService>();
        if (ThermalFiscalPrintRules.IsPortugalCertifiedFiscalEdition(module, system?.IsPortugal() == true) == false)
        {
            return;
        }

        var atPayload = PortugalAtFiscalMarks.PayloadOrPlugin(fiscalDocument, document.ATQRCode);
        if (PortugalAtFiscalMarks.IsAtPayload(atPayload))
        {
            document.ATQRCode = atPayload;
        }
    }

    private static FiscalDocument ToFiscalDocument(Document document, string? issuerFiscalNumber, string? currency)
        => new()
        {
            Type = document.Type,
            Number = document.Number,
            Hash = document.Hash,
            Status = document.Status,
            Atcud = document.ATCUD,
            QrPayload = document.ATQRCode,
            WithholdingTaxAmount = document.WithholdingTaxAmount,
            CurrencyAcronym = currency,
            ExchangeRate = document.ExchangeRate,
            TotalNet = document.TotalNet,
            TotalTax = document.TotalTax,
            TotalFinal = document.TotalFinal,
            Date = document.CreatedAt,
            CustomerFiscalNumber = PosDocumentRules.AtQrCustomerFiscalNumber(document.Customer?.FiscalNumber),
            CustomerCountry = document.Customer?.Country,
            IssuerFiscalNumber = PosDocumentRules.AtQrIssuerFiscalNumber(issuerFiscalNumber),
            TaxBreakdown = AtQrTaxBreakdown.FromDetails(document.Details)
        };

    private static async Task ApplyDocumentStockAsync(
        LogicPOSDbContext database,
        Document document,
        bool isDraft,
        CancellationToken cancellationToken)
    {
        if (isDraft || document.IsDraft)
        {
            return;
        }

        var stockMode = await ResolveStockModeAsync(database, document.Type, cancellationToken);
        if (stockMode == ProcessArticleStockMode.None)
        {
            return;
        }

        var details = document.Details ?? [];
        await LocalDocumentStockProcessor.ApplyOnContextAsync(
            database,
            document,
            details,
            stockMode,
            reverse: false,
            cancellationToken);
    }

    private static async Task<ProcessArticleStockMode> ResolveStockModeAsync(
        LogicPOSDbContext database,
        string documentType,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(documentType))
        {
            return ProcessArticleStockMode.None;
        }

        var mode = await database.DocumentTypes.AsNoTracking()
            .Where(item => item.IsDeleted == false && item.Acronym == documentType)
            .Select(item => (ProcessArticleStockMode?)item.StockMode)
            .FirstOrDefaultAsync(cancellationToken);
        return mode ?? ProcessArticleStockMode.None;
    }

    private static async Task<PosDocumentResult> EnsureSeriesAsync(
        IServiceProvider services,
        LogicPOSDbContext database,
        string documentType,
        bool createIfMissing,
        CancellationToken cancellationToken)
    {
        var existing = await services.GetRequiredService<IDocumentSeriesRepository>()
            .GetActiveSeriesByDocumentTypeForDocumentCreationAsync(documentType, null, cancellationToken);
        if (existing is not null)
        {
            return PosDocumentResult.Ok(existing.Acronym);
        }

        if (createIfMissing == false)
        {
            return PosDocumentResult.NeedSeriesConfirmation(documentType);
        }

        var year = DateTime.Now.Year;
        var fiscalYear = await database.FiscalYears
            .FirstOrDefaultAsync(item => item.IsDeleted == false && item.Year == year, cancellationToken);

        if (fiscalYear is null)
        {
            var createdYear = await FiscalYear.CreateAsync(
                new CreateFiscalYearDto(year.ToString(), year.ToString(), year, false, null),
                services.GetRequiredService<IFiscalYearRepository>(),
                cancellationToken);
            if (createdYear.IsFailure)
            {
                return PosDocumentResult.Fail(createdYear.Error.Message);
            }

            fiscalYear = createdYear.Value!;
            await database.FiscalYears.AddAsync(fiscalYear, cancellationToken);
            await database.SaveChangesAsync(cancellationToken);
        }

        var documentTypeEntity = await database.DocumentTypes
            .AsNoTracking()
            .FirstOrDefaultAsync(item => item.IsDeleted == false && item.Acronym == documentType, cancellationToken);
        if (documentTypeEntity is null)
        {
            return PosDocumentResult.Fail($"Não existe o tipo de documento {documentType}.");
        }

        var createdSeries = await DocumentSeries.CreateAsync(
            new CreateDocumentSeriesDto(
                NextNumber: 1,
                NumberRangeBegin: 1,
                NumberRangeEnd: 9999999,
                Designation: $"{documentTypeEntity.Designation} {year}",
                Acronym: $"{documentType}{year}",
                DocumentTypeId: documentTypeEntity.Id,
                FiscalYearId: fiscalYear.Id,
                AtValidationCode: null,
                Notes: null),
            services.GetRequiredService<IDocumentSeriesRepository>(),
            new DocumentSeriesReferences(
                services.GetRequiredService<IFiscalYearRepository>(),
                services.GetRequiredService<IDocumentTypeRepository>()),
            cancellationToken);

        if (createdSeries.IsFailure)
        {
            return PosDocumentResult.Fail(createdSeries.Error.Message);
        }

        await database.DocumentSeries.AddAsync(createdSeries.Value!, cancellationToken);
        await database.SaveChangesAsync(cancellationToken);
        return PosDocumentResult.Ok(createdSeries.Value!.Acronym);
    }

    public async Task EnsureFiscalSetupAsync(CancellationToken cancellationToken = default)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var database = services.GetRequiredService<LogicPOSDbContext>();
        var year = DateTime.Now.Year;
        var fiscalYear = await database.FiscalYears
            .FirstOrDefaultAsync(item => item.IsDeleted == false && item.Year == year, cancellationToken);

        if (fiscalYear is null)
        {
            var createdYear = await FiscalYear.CreateAsync(
                new CreateFiscalYearDto(year.ToString(), year.ToString(), year, false, null),
                services.GetRequiredService<IFiscalYearRepository>(),
                cancellationToken);
            if (createdYear.IsFailure)
            {
                return;
            }

            fiscalYear = createdYear.Value!;
            await database.FiscalYears.AddAsync(fiscalYear, cancellationToken);
            await database.SaveChangesAsync(cancellationToken);
        }

        var documentTypes = await database.DocumentTypes
            .Where(item => item.IsDeleted == false && item.Acronym != "")
            .ToListAsync(cancellationToken);
        var series = await database.DocumentSeries
            .Where(item => item.IsDeleted == false)
            .ToListAsync(cancellationToken);

        foreach (var documentType in documentTypes)
        {
            var current = series.FirstOrDefault(item => item.DocumentTypeId == documentType.Id);
            if (current is not null)
            {
                continue;
            }

            var designation = string.IsNullOrWhiteSpace(documentType.Designation)
                ? documentType.Acronym
                : documentType.Designation;
            var createdSeries = await DocumentSeries.CreateAsync(
                new CreateDocumentSeriesDto(
                    NextNumber: 1,
                    NumberRangeBegin: 1,
                    NumberRangeEnd: 9999999,
                    Designation: $"{designation} {year}",
                    Acronym: $"{documentType.Acronym}{year}",
                    DocumentTypeId: documentType.Id,
                    FiscalYearId: fiscalYear.Id,
                    AtValidationCode: null,
                    Notes: null),
                services.GetRequiredService<IDocumentSeriesRepository>(),
                new DocumentSeriesReferences(
                    services.GetRequiredService<IFiscalYearRepository>(),
                    services.GetRequiredService<IDocumentTypeRepository>()),
                cancellationToken);
            if (createdSeries.IsSuccess)
            {
                await database.DocumentSeries.AddAsync(createdSeries.Value!, cancellationToken);
            }
        }

        await database.SaveChangesAsync(cancellationToken);
    }

    private async Task<string?> RefuseSimplifiedInvoiceOutsideCapAsync(
        IServiceProvider services,
        LogicPOSDbContext database,
        string documentType,
        bool isDraft,
        Guid customerId,
        decimal discountPercent,
        Guid? currencyId,
        decimal? exchangeRate,
        IReadOnlyList<CreateDocumentDetailDto> details,
        string? invoiceFaceFiscalNumber,
        CancellationToken cancellationToken)
    {
        if (isDraft || string.Equals(documentType, SimplifiedInvoice, StringComparison.OrdinalIgnoreCase) == false)
        {
            return null;
        }

        if (_systemInformation.IsPortugal() == false)
        {
            return null;
        }

        var marks = await database.PreferenceParameters.AsNoTracking()
            .Where(item => item.IsDeleted == false
                && (item.Token == CompanyFiscalMarkTokens.RegimeArtigo53
                    || item.Token == CompanyFiscalMarkTokens.VendedorAmbulante))
            .Select(item => new { item.Token, item.Value })
            .ToListAsync(cancellationToken);
        var state = CompanyFiscalMarks.Read(marks.Select(item => (item.Token, item.Value)));

        var articleIds = details.Select(item => item.ArticleId).Distinct().ToList();
        var classes = await database.Articles.AsNoTracking()
            .Where(article => articleIds.Contains(article.Id))
            .Select(article => new { article.Id, Acronym = article.Class!.Acronym })
            .ToListAsync(cancellationToken);
        var classByArticle = classes.ToDictionary(item => item.Id, item => (string?)item.Acronym);
        var lineClasses = details.Select(item =>
            classByArticle.TryGetValue(item.ArticleId, out var acronym) ? acronym : null);

        var cardFiscalNumber = await database.Customers.AsNoTracking()
            .Where(item => item.Id == customerId && item.IsDeleted == false)
            .Select(item => item.FiscalNumber)
            .FirstOrDefaultAsync(cancellationToken);
        var buyerFiscalNumber = PosDocumentRules.ResolveBuyerFiscalNumberForCap(
            invoiceFaceFiscalNumber,
            isFinalConsumer: false,
            cardFiscalNumber);

        var references = new DocumentReferences(
            services.GetRequiredService<IDocumentRepository>(),
            services.GetRequiredService<IPaymentMethodRepository>(),
            services.GetRequiredService<IDocumentSeriesRepository>(),
            services.GetRequiredService<ICurrencyRepository>(),
            services.GetRequiredService<ICustomerRepository>(),
            services.GetRequiredService<IPaymentConditionRepository>(),
            services.GetRequiredService<IArticleRepository>(),
            services.GetRequiredService<IVatRateRepository>(),
            services.GetRequiredService<IVatExemptionReasonRepository>());
        var preview = await Document.CreatePreviewAsync(
            new CreateDocumentPreviewDto(
                documentType,
                currencyId,
                null,
                null,
                discountPercent,
                exchangeRate,
                null,
                null,
                details),
            references,
            SystemCountry,
            cancellationToken);
        if (preview.IsFailure)
        {
            return Explain(preview.Error.Message);
        }

        var context = new PosDocumentRules.SettledSaleContext(
            _systemInformation.GetModule(),
            DocumentMoneyTotal.Canonical(preview.Value!.TotalFinal),
            false,
            state.RegimeArtigo53,
            state.VendedorAmbulante,
            PosDocumentRules.AllLinesAreProducts(lineClasses),
            buyerFiscalNumber);
        return PosDocumentRules.CanIssueSimplifiedInvoice(context)
            ? null
            : "A fatura simplificada não cabe neste total para o modo e o cliente indicados.";
    }

    private static string Explain(string message)
    {
        if (message.Contains("não foi comunicada", StringComparison.OrdinalIgnoreCase))
        {
            return "Não foi possível gravar a fatura simplificada porque a série ainda não foi comunicada à AT. O ticket mantém-se.";
        }

        return message;
    }

    public async Task<IReadOnlyList<string>> ListRecentAsync(CancellationToken cancellationToken = default)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        var documents = await database.Documents
            .AsNoTracking()
            .Where(document => document.IsDeleted == false)
            .OrderByDescending(document => document.CreatedAt)
            .Take(40)
            .Select(document => new { document.Number, document.CreatedAt, document.TotalFinal })
            .ToListAsync(cancellationToken);

        return documents
            .Select(document => $"{document.Number}    {UiDateTimeFormat.FormatShortDateTime(document.CreatedAt)}    {document.TotalFinal:C}")
            .ToList();
    }

    public async Task<(decimal Day, decimal Month, decimal Year)> GetSalesTotalsAsync(CancellationToken cancellationToken = default)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        var now = DateTime.Now;
        var startYear = new DateTime(now.Year, 1, 1);
        var startMonth = new DateTime(now.Year, now.Month, 1);
        var startDay = now.Date;
        var documents = await database.Documents
            .AsNoTracking()
            .Where(document => document.IsDeleted == false && document.CreatedAt >= startYear && document.CreatedAt < startDay.AddDays(1))
            .Select(document => new { document.CreatedAt, document.TotalFinal })
            .ToListAsync(cancellationToken);

        return (
            documents.Where(document => document.CreatedAt >= startDay).Sum(document => document.TotalFinal),
            documents.Where(document => document.CreatedAt >= startMonth).Sum(document => document.TotalFinal),
            documents.Sum(document => document.TotalFinal));
    }

    public async Task<PosDocumentPage> ListByPeriodAsync(
        DateTime start,
        DateTime end,
        int page,
        int pageSize,
        string? search = null,
        CancellationToken cancellationToken = default,
        Guid? customerId = null,
        string? documentType = null)
    {
        var from = start;
        var to = end < start ? start : end;
        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        var query = database.Documents
            .AsNoTracking()
            .Where(document => document.IsDeleted == false && document.CreatedAt >= from && document.CreatedAt <= to);
        if (customerId is Guid customer && customer != Guid.Empty)
        {
            query = query.Where(document => document.CustomerId == customer);
        }

        if (string.IsNullOrWhiteSpace(documentType) == false)
        {
            var type = documentType.Trim();
            query = query.Where(document => document.Type == type);
        }

        var size = Math.Clamp(pageSize, 1, 100);
        var current = Math.Max(1, page);
        var term = string.IsNullOrWhiteSpace(search) ? null : search.Trim();
        var projected = query
            .OrderByDescending(document => document.CreatedAt)
            .Select(document => new
            {
                document.Id,
                document.CreatedAt,
                document.Number,
                document.Type,
                document.Status,
                document.IsDraft,
                document.TotalFinal,
                document.Paid,
                document.ParentId,
                EntityName = document.Customer.Name,
                TaxId = document.Customer.FiscalNumber
            });
        // Accent folding is not available in SQL Contains; filter after materialization when searching.
        List<(Guid Id, DateTime CreatedAt, string Number, string Type, string Status, bool IsDraft, decimal TotalFinal, bool Paid, Guid? ParentId, string EntityName, string TaxId)> documents;
        int total;
        if (term is null)
        {
            total = await query.CountAsync(cancellationToken);
            documents = (await projected
                .Skip((current - 1) * size)
                .Take(size)
                .ToListAsync(cancellationToken))
                .Select(document => (document.Id, document.CreatedAt, document.Number, document.Type, document.Status, document.IsDraft, document.TotalFinal, document.Paid, document.ParentId, document.EntityName, document.TaxId))
                .ToList();
        }
        else
        {
            var all = await projected.ToListAsync(cancellationToken);
            var matched = all
                .Where(document => TextSearch.ContainsAny(term, document.Number, document.EntityName, document.TaxId))
                .Select(document => (document.Id, document.CreatedAt, document.Number, document.Type, document.Status, document.IsDraft, document.TotalFinal, document.Paid, document.ParentId, document.EntityName, document.TaxId))
                .ToList();
            total = matched.Count;
            documents = matched
                .Skip((current - 1) * size)
                .Take(size)
                .ToList();
        }

        var parentIds = documents.Where(document => document.ParentId != null).Select(document => document.ParentId!.Value).Distinct().ToList();
        var parentNumbers = parentIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await database.Documents
                .AsNoTracking()
                .Where(document => parentIds.Contains(document.Id))
                .Select(document => new { document.Id, document.Number })
                .ToDictionaryAsync(document => document.Id, document => document.Number, cancellationToken);

        var rows = documents.Select(document =>
        {
            var finalMoney = DocumentMoneyTotal.Canonical(document.TotalFinal);
            var paid = document.Paid ? finalMoney : 0m;
            var associated = document.ParentId is Guid parentId && parentNumbers.TryGetValue(parentId, out var number)
                ? number
                : string.Empty;
            return new PosDocumentRow
            {
                Id = document.Id,
                DocumentDate = document.CreatedAt,
                Number = document.Number,
                Type = document.Type,
                StatusCode = document.Status,
                IsDraft = document.IsDraft,
                Status = DescribeStatus(document.IsDraft, document.Status),
                EntityName = document.EntityName,
                TaxId = document.TaxId,
                FinalTotal = finalMoney,
                PaidAmount = paid,
                DebitAmount = finalMoney - paid,
                AssociatedDocuments = associated
            };
        }).ToList();
        if (current <= 1 && string.IsNullOrWhiteSpace(search) && customerId is null && string.IsNullOrWhiteSpace(documentType))
        {
            rows = LocalDraftStore.Merge(rows, start, end).ToList();
        }

        return new PosDocumentPage
        {
            Items = rows,
            Page = current,
            TotalCount = total,
            TotalPages = Math.Max(1, (int)Math.Ceiling(total / (double)size))
        };
    }

    private static string DescribeStatus(bool isDraft, string status)
    {
        if (isDraft)
        {
            return "Rascunho";
        }

        return status switch
        {
            "N" => "Normal",
            "A" => "Anulado",
            "F" => "Faturado",
            _ => status
        };
    }

    public async Task<IReadOnlyList<PosDocumentTypeOption>> ListDocumentTypesAsync(CancellationToken cancellationToken = default)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        return await database.DocumentTypes
            .AsNoTracking()
            .Where(item => item.IsDeleted == false && item.Acronym != "")
            .OrderBy(item => item.Designation)
            .Select(item => new PosDocumentTypeOption(item.Id, item.Acronym, item.Designation))
            .ToListAsync(cancellationToken);
    }

    public async Task<string> GetSeriesLabelAsync(string documentType, CancellationToken cancellationToken = default)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var series = await scope.ServiceProvider.GetRequiredService<IDocumentSeriesRepository>()
            .GetActiveSeriesByDocumentTypeForDocumentCreationAsync(documentType, null, cancellationToken);
        return series?.Acronym ?? string.Empty;
    }

    public async Task<IReadOnlyList<PosLookupItem>> ListPaymentConditionsAsync(CancellationToken cancellationToken = default)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        var rows = await database.PaymentConditions
            .AsNoTracking()
            .Where(item => item.IsDeleted == false)
            .OrderBy(item => item.Order)
            .ThenBy(item => item.Designation)
            .Select(item => new { item.Id, item.Designation, item.Acronym })
            .ToListAsync(cancellationToken);
        return rows
            .Select(item => new PosLookupItem(item.Id, PaymentConditionLabels.Display(item.Designation), item.Acronym))
            .ToList();
    }

    public async Task<IReadOnlyList<PosLookupItem>> ListPaymentMethodsAsync(CancellationToken cancellationToken = default)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        return await database.PaymentMethods
            .AsNoTracking()
            .Where(item => item.IsDeleted == false)
            .OrderBy(item => item.Order)
            .ThenBy(item => item.Designation)
            .Select(item => new PosLookupItem(item.Id, item.Designation, item.Token ?? item.Acronym))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<PosLookupItem>> ListCurrenciesAsync(CancellationToken cancellationToken = default)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        return await database.Currencies
            .AsNoTracking()
            .Where(item => item.IsDeleted == false)
            .OrderBy(item => item.Order)
            .ThenBy(item => item.Designation)
            .Select(item => new PosLookupItem(item.Id, item.Designation, item.Acronym))
            .ToListAsync(cancellationToken);
    }

    public async Task<PosCompanyAddress> GetCompanyAddressAsync(CancellationToken cancellationToken = default)
    {
        var company = await GetCompanyInformationAsync(cancellationToken);
        return new PosCompanyAddress
        {
            Address = company.Address ?? string.Empty,
            City = company.City ?? string.Empty,
            PostalCode = company.PostalCode ?? string.Empty,
            Country = string.Equals(company.CountryCode2, "PT", StringComparison.OrdinalIgnoreCase) ? "Portugal" : company.CountryCode2 ?? "Portugal"
        };
    }

    public async Task<CompanyInformation> GetCompanyInformationAsync(CancellationToken cancellationToken = default)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        return await ReadCompanyAsync(database, cancellationToken);
    }

    public async Task DeleteDraftAsync(Guid documentId, CancellationToken cancellationToken = default)
    {
        if (LocalDraftStore.Delete(documentId))
        {
            return;
        }

        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        var document = await database.Documents
            .FirstOrDefaultAsync(item => item.Id == documentId && item.IsDraft && item.IsDeleted == false, cancellationToken);
        if (document is null)
        {
            return;
        }

        document.IsDeleted = true;
        document.DeletedAt = DateTime.Now;
        await database.SaveChangesAsync(cancellationToken);
    }

    public async Task<string?> CancelDocumentAsync(Guid documentId, string reason, CancellationToken cancellationToken = default)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        var document = await database.Documents.FirstOrDefaultAsync(item => item.Id == documentId && item.IsDeleted == false, cancellationToken);
        if (document is null)
        {
            return "Documento não encontrado.";
        }

        if (document.IsDraft)
        {
            document.IsDeleted = true;
            document.DeletedAt = DateTime.Now;
            await database.SaveChangesAsync(cancellationToken);
            return null;
        }

        var hasReceipt = false;
        var hasCreditNote = false;
        var hasDebitNote = false;
        if (InvoiceCancellationGuard.IsSalesInvoiceFamily(document.Type))
        {
            hasReceipt = await database.Payments
                .AnyAsync(
                    payment => payment.DocumentId == document.Id
                        && payment.Receipt != null
                        && payment.Receipt.IsDeleted == false
                        && payment.Receipt.Status == "N",
                    cancellationToken);
            hasCreditNote = await database.Documents
                .AnyAsync(
                    item => item.IsDeleted == false
                        && item.Type == "NC"
                        && item.Status == "N"
                        && item.ParentId == document.Id,
                    cancellationToken);
            hasDebitNote = await database.Documents
                .AnyAsync(
                    item => item.IsDeleted == false
                        && item.IsDraft == false
                        && item.Type == "ND"
                        && item.Status == "N"
                        && item.ParentId == document.Id,
                    cancellationToken);
        }

        var refusal = InvoiceCancellationGuard.Validate(
            document.Type,
            document.Status,
            document.IsDraft,
            hasReceipt,
            hasCreditNote,
            reason,
            hasDebitNote);
        if (refusal is not null)
        {
            return refusal;
        }

        document.Status = "A";
        document.StatusReason = reason.Trim();
        document.StatusDate = DateTime.Now.ToString("yyyy-MM-dd");
        var stockMode = await ResolveStockModeAsync(database, document.Type, cancellationToken);
        if (stockMode != ProcessArticleStockMode.None)
        {
            var details = await database.DocumentDetails
                .Where(item => item.DocumentId == document.Id && item.IsDeleted == false)
                .ToListAsync(cancellationToken);
            await LocalDocumentStockProcessor.ApplyOnContextAsync(
                database,
                document,
                details,
                stockMode,
                reverse: true,
                cancellationToken);
        }

        await database.SaveChangesAsync(cancellationToken);
        var fiscal = scope.ServiceProvider.GetService<IFiscalModule>();
        if (fiscal is { IsAvailable: true })
        {
            var note = await fiscal.NotifyCancellationAsync(documentId, document.StatusReason, cancellationToken);
            if (string.IsNullOrWhiteSpace(note) == false)
            {
                return "Documento anulado. " + note;
            }
        }

        return document.Type is "FT" or "FS" or "FR"
            ? "Documento anulado. Emita uma nota de crédito se a certificação o exigir."
            : null;
    }

    public async Task<PosEmailDraft> PrepareDocumentEmailAsync(IReadOnlyList<string> documentNumbers, string? fiscalNumber, CancellationToken cancellationToken = default)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        var parameters = await database.PreferenceParameters
            .AsNoTracking()
            .Select(item => new { item.Token, item.Value })
            .ToListAsync(cancellationToken);
        string? Value(string token) => parameters.FirstOrDefault(item => item.Token == token)?.Value;
        var company = await ReadCompanyAsync(database, cancellationToken);
        string? to = null;
        if (string.IsNullOrWhiteSpace(fiscalNumber) == false)
        {
            to = await database.Customers.AsNoTracking()
                .Where(item => item.IsDeleted == false && item.FiscalNumber == fiscalNumber)
                .Select(item => item.Email)
                .FirstOrDefaultAsync(cancellationToken);
        }

        var html = string.Equals(Value("SEND_MAIL_FINANCE_DOCUMENTS_HTML_BODY"), "true", StringComparison.OrdinalIgnoreCase);
        return FinanceEmailTemplate.Compose(
            Value("SEND_MAIL_FINANCE_DOCUMENTS_SUBJECT"),
            Value("SEND_MAIL_FINANCE_DOCUMENTS_BODY"),
            html,
            company.Name,
            company.BusinessName,
            company.Website,
            company.Email,
            company.Phone,
            company.Address,
            company.PostalCode,
            company.City,
            company.CountryCode2,
            documentNumbers,
            to);
    }

    public async Task<string?> SendDocumentsByEmailAsync(
        IReadOnlyList<Guid> documentIds,
        string to,
        string subject,
        string body,
        string? cc = null,
        string? bcc = null,
        bool sendReceipts = false,
        CancellationToken cancellationToken = default)
    {
        _ = sendReceipts;
        if (documentIds.Count == 0)
        {
            return "Selecione um documento para enviar.";
        }

        await using var scope = _scopes.CreateAsyncScope();
        var configuration = scope.ServiceProvider.GetRequiredService<Microsoft.Extensions.Configuration.IConfiguration>();
        var host = configuration["LogicPOS:Mail:Host"];
        var from = configuration["LogicPOS:Mail:From"];
        if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(from))
        {
            return "O envio de email precisa de LogicPOS:Mail:Host e LogicPOS:Mail:From em appsettings.json.";
        }

        var port = int.TryParse(configuration["LogicPOS:Mail:Port"], out var parsed) ? parsed : 25;
        using var message = new MailMessage
        {
            From = new MailAddress(from),
            Subject = subject,
            Body = body,
            IsBodyHtml = body.Contains("<br", StringComparison.OrdinalIgnoreCase)
        };
        AddAddresses(message.To, to);
        AddAddresses(message.CC, cc);
        AddAddresses(message.Bcc, bcc);
        foreach (var documentId in documentIds)
        {
            var path = await CreateA4FileAsync(documentId, cancellationToken);
            if (string.IsNullOrWhiteSpace(path) || File.Exists(path) == false)
            {
                return "Não foi possível criar o PDF do documento.";
            }

            var fileName = Path.GetFileName(path);
            var attachment = new Attachment(path, MediaTypeNames.Application.Pdf)
            {
                Name = fileName
            };
            if (attachment.ContentDisposition is { } disposition)
            {
                disposition.FileName = fileName;
                disposition.DispositionType = DispositionTypeNames.Attachment;
            }

            message.Attachments.Add(attachment);
        }

        using var client = new SmtpClient(host, port);
        var user = configuration["LogicPOS:Mail:User"];
        var password = configuration["LogicPOS:Mail:Password"];
        if (string.IsNullOrWhiteSpace(user) == false)
        {
            client.Credentials = new NetworkCredential(user, password);
        }

        client.EnableSsl = string.Equals(configuration["LogicPOS:Mail:Ssl"], "true", StringComparison.OrdinalIgnoreCase);
        await client.SendMailAsync(message, cancellationToken);
        return null;
    }

    private static void AddAddresses(MailAddressCollection target, string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return;
        }

        foreach (var address in raw.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            target.Add(address);
        }
    }

    public async Task<IReadOnlyList<PosVatOption>> ListVatRatesAsync(CancellationToken cancellationToken = default)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        var rates = await database.VatRates
            .AsNoTracking()
            .Where(item => item.IsDeleted == false)
            .Select(item => new { item.Id, item.Designation, item.Value })
            .ToListAsync(cancellationToken);
        return rates
            .OrderBy(item => item.Value)
            .Select(item => new PosVatOption(item.Id, $"{item.Designation} ({item.Value:0.##}%)", item.Value))
            .ToList();
    }

    public async Task<IReadOnlyList<PosCountryPostalRule>> ListCountryPostalRulesAsync(CancellationToken cancellationToken = default)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        var countries = await database.Countries
            .AsNoTracking()
            .Where(item => item.IsDeleted == false)
            .Select(item => new PosCountryPostalRule
            {
                Designation = item.Designation,
                Code2 = item.Code2,
                Code3 = item.Code3,
                ZipCodeRegex = item.ZipCodeRegex
            })
            .ToListAsync(cancellationToken);
        return countries;
    }

    public async Task<IReadOnlyList<PosLookupItem>> ListVatExemptionReasonsAsync(CancellationToken cancellationToken = default)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        var reasons = await database.VatExemptionReasons
            .AsNoTracking()
            .Where(item => item.IsDeleted == false)
            .Select(item => new { item.Id, item.Code, item.Designation, item.Acronym })
            .ToListAsync(cancellationToken);
        return reasons
            .OrderBy(item => item.Code)
            .Select(item => ToExemptionLookup(item.Id, item.Code, item.Designation, item.Acronym))
            .ToList();
    }

    private static PosLookupItem ToExemptionLookup(Guid id, string? code, string? designation, string? acronym)
    {
        var token = string.IsNullOrWhiteSpace(acronym) ? code : acronym;
        var label = string.IsNullOrWhiteSpace(token)
            ? designation ?? string.Empty
            : token + " - " + designation;
        return new PosLookupItem(id, label, code);
    }

    public async Task<IReadOnlyList<PosLookupItem>> ListSourceDocumentsAsync(
        string? search = null,
        CancellationToken cancellationToken = default)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        // GTK source picker: hide cancelled (A) and invoiced (F) documents.
        var query = database.Documents
            .AsNoTracking()
            .Where(item => item.IsDeleted == false
                && item.IsDraft == false
                && item.Status != "A"
                && item.Status != "F");
        var term = string.IsNullOrWhiteSpace(search) ? null : search.Trim();
        if (term is "—" or "-")
        {
            term = null;
        }

        var projected = query
            .OrderByDescending(item => item.CreatedAt)
            .Select(item => new
            {
                item.Id,
                item.Type,
                item.Number,
                CustomerName = item.Customer.Name,
                FiscalNumber = item.Customer.FiscalNumber,
                item.CreatedAt
            });

        // Empty picker: recent window. Typed search: find beyond that window (same fields as Documentos).
        List<(Guid Id, string Type, string Number, string CustomerName, string FiscalNumber, DateTime CreatedAt)> documents;
        if (term is null)
        {
            documents = (await projected.Take(250).ToListAsync(cancellationToken))
                .Select(item => (item.Id, item.Type, item.Number, item.CustomerName, item.FiscalNumber, item.CreatedAt))
                .ToList();
        }
        else
        {
            var narrowed = await projected
                .Where(item =>
                    item.Number.Contains(term)
                    || item.CustomerName.Contains(term)
                    || item.FiscalNumber.Contains(term))
                .Take(500)
                .ToListAsync(cancellationToken);
            var matched = narrowed
                .Where(item => TextSearch.ContainsAny(term, item.Number, item.CustomerName, item.FiscalNumber))
                .Select(item => (item.Id, item.Type, item.Number, item.CustomerName, item.FiscalNumber, item.CreatedAt))
                .ToList();
            if (matched.Count == 0)
            {
                // Accent-folded name match is not expressible in SQL Contains; scan a wider recent set.
                var recent = await projected.Take(2000).ToListAsync(cancellationToken);
                matched = recent
                    .Where(item => TextSearch.ContainsAny(term, item.Number, item.CustomerName, item.FiscalNumber))
                    .Select(item => (item.Id, item.Type, item.Number, item.CustomerName, item.FiscalNumber, item.CreatedAt))
                    .Take(100)
                    .ToList();
            }

            documents = matched.Take(100).ToList();
        }

        return documents
            .Select(item => PosLookupItem.ForDocument(
                item.Id,
                item.Type,
                item.Number,
                item.CustomerName,
                item.FiscalNumber,
                item.CreatedAt))
            .ToList();
    }

    public async Task<IReadOnlyList<PosCopiedLine>> LoadDocumentLinesAsync(Guid documentId, CancellationToken cancellationToken = default)
    {
        var source = await LoadDocumentForCopyAsync(documentId, cancellationToken);
        return source?.Lines ?? [];
    }

    public async Task<Guid?> GetDocumentCustomerIdAsync(Guid documentId, CancellationToken cancellationToken = default)
    {
        var source = await LoadDocumentForCopyAsync(documentId, cancellationToken);
        return source is null || source.CustomerId == Guid.Empty ? null : source.CustomerId;
    }

    public async Task<PosDocumentCopySource?> LoadDocumentForCopyAsync(Guid documentId, CancellationToken cancellationToken = default)
    {
        var stored = LocalDraftStore.Find(documentId);
        if (stored is not null)
        {
            return new PosDocumentCopySource
            {
                Type = stored.Acronym,
                CustomerId = stored.CustomerId,
                Notes = stored.Notes,
                PaymentConditionId = stored.PaymentConditionId,
                CurrencyId = stored.CurrencyId,
                ParentDocumentId = stored.ParentDocumentId,
                ShipTo = stored.ShipTo,
                ShipFrom = stored.ShipFrom,
                Lines = LocalDraftStore.Lines(documentId) ?? []
            };
        }

        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        var header = await database.Documents.AsNoTracking()
            .Where(item => item.Id == documentId && item.IsDeleted == false)
            .Select(item => new
            {
                item.Type,
                item.CustomerId,
                item.Discount,
                item.Notes,
                item.PaymentConditionId,
                item.CurrencyId,
                item.ParentId,
                ToAddress = item.ShipToAddress.AddressDetail,
                ToRegion = item.ShipToAddress.Region,
                ToPostal = item.ShipToAddress.PostalCode,
                ToCity = item.ShipToAddress.City,
                ToCountry = item.ShipToAddress.Country,
                ToWhen = item.ShipToAddress.DeliveryDate,
                ToDeliveryId = item.ShipToAddress.DeliveryID,
                ToWarehouseId = item.ShipToAddress.WarehouseID,
                FromAddress = item.ShipFromAddress.AddressDetail,
                FromRegion = item.ShipFromAddress.Region,
                FromPostal = item.ShipFromAddress.PostalCode,
                FromCity = item.ShipFromAddress.City,
                FromCountry = item.ShipFromAddress.Country,
                FromWhen = item.ShipFromAddress.DeliveryDate,
                FromDeliveryId = item.ShipFromAddress.DeliveryID,
                FromWarehouseId = item.ShipFromAddress.WarehouseID
            })
            .FirstOrDefaultAsync(cancellationToken);
        if (header is null)
        {
            return null;
        }

        var rows = await database.DocumentDetails
            .AsNoTracking()
            .Where(item => item.DocumentId == documentId && item.IsDeleted == false)
            .OrderBy(item => item.Order)
            .Select(item => new
            {
                item.ArticleId,
                item.Code,
                item.Designation,
                item.Quantity,
                item.Price,
                item.Discount,
                VatRateId = item.Tax.TaxId,
                VatPercentage = item.Tax.Percentage,
                item.TotalNet,
                item.TotalTax,
                item.TaxBase,
                item.SerialNumber,
                item.Notes,
                item.VatExemptionCode,
                item.VatExemptionReason,
                PriceIncludesVat = item.Article != null && item.Article.PriceWithVat
            })
            .ToListAsync(cancellationToken);
        var exemptionLookup = await database.VatExemptionReasons
            .AsNoTracking()
            .Where(item => item.IsDeleted == false)
            .Select(item => new { item.Id, item.Code, item.Designation, item.Acronym })
            .ToListAsync(cancellationToken);
        var exemptions = exemptionLookup
            .Select(item => ToExemptionLookup(item.Id, item.Code, item.Designation, item.Acronym))
            .ToList();

        return new PosDocumentCopySource
        {
            Type = header.Type ?? string.Empty,
            CustomerId = header.CustomerId,
            Notes = header.Notes,
            PaymentConditionId = header.PaymentConditionId,
            CurrencyId = header.CurrencyId == Guid.Empty ? null : header.CurrencyId,
            ParentDocumentId = header.ParentId,
            DocumentDiscount = header.Discount,
            ShipTo = ToPosShip(
                header.ToAddress, header.ToRegion, header.ToPostal, header.ToCity, header.ToCountry,
                header.ToWhen, header.ToDeliveryId, header.ToWarehouseId),
            ShipFrom = ToPosShip(
                header.FromAddress, header.FromRegion, header.FromPostal, header.FromCity, header.FromCountry,
                header.FromWhen, header.FromDeliveryId, header.FromWarehouseId),
            Lines = rows
                .Select(item => new PosCopiedLine(
                    item.ArticleId,
                    item.Code,
                    item.Designation,
                    item.Quantity,
                    item.Price,
                    item.Discount,
                    item.VatRateId,
                    item.VatPercentage,
                    item.PriceIncludesVat,
                    item.SerialNumber,
                    item.Notes,
                    PosDocumentRules.MatchVatExemptionId(exemptions, item.VatExemptionCode, item.VatExemptionReason),
                    item.TaxBase is null ? item.TotalNet : null,
                    item.TotalTax))
                .ToList()
        };
    }

    private static PosShipAddress? ToPosShip(
        string? address,
        string? region,
        string? postal,
        string? city,
        string? country,
        DateTime? when,
        string? deliveryId,
        string? warehouseId)
    {
        if (string.IsNullOrWhiteSpace(address))
        {
            return null;
        }

        return new PosShipAddress
        {
            Address = address,
            Region = region,
            PostalCode = postal,
            City = city,
            Country = country,
            When = when?.ToString("O"),
            DeliveryId = deliveryId,
            WarehouseId = warehouseId
        };
    }

    public async Task<PosLookupItem?> GetDocumentLookupAsync(Guid documentId, CancellationToken cancellationToken = default)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        var row = await database.Documents.AsNoTracking()
            .Where(item => item.Id == documentId && item.IsDeleted == false)
            .Select(item => new
            {
                item.Id,
                item.Type,
                item.Number,
                CustomerName = item.Customer.Name,
                FiscalNumber = item.Customer.FiscalNumber,
                item.CreatedAt
            })
            .FirstOrDefaultAsync(cancellationToken);
        return row is null
            ? null
            : PosLookupItem.ForDocument(
                row.Id,
                row.Type,
                row.Number,
                row.CustomerName,
                row.FiscalNumber,
                row.CreatedAt);
    }

    // Without a typed address the document keeps the customer record (DocumentCreator reads it).
    private static async Task<LogicPOS.Domain.ValueObjects.DocumentCustomer?> TypedDocumentCustomerAsync(
        IServiceProvider services,
        Guid customerId,
        PosCustomerAddress? typed,
        CancellationToken cancellationToken)
    {
        if (typed is null || customerId == Guid.Empty)
        {
            return null;
        }

        var customer = await services.GetRequiredService<ICustomerRepository>()
            .CreateDocumentCustomerAsync(customerId, cancellationToken);
        customer.Address = PosCustomerAddress.Prevail(typed.Address, customer.Address);
        customer.ZipCode = PosCustomerAddress.Prevail(typed.ZipCode, customer.ZipCode);
        customer.City = PosCustomerAddress.Prevail(typed.City, customer.City);
        return customer;
    }

    public async Task<PosDocumentResult> IssueDocumentAsync(
        string documentType,
        Guid customerId,
        IReadOnlyList<PosSaleLine> lines,
        PosDocumentHeader? header = null,
        bool createMissingSeries = false,
        CancellationToken cancellationToken = default)
    {
        if (_license.DocumentsEnabled == false)
        {
            return PosDocumentResult.Fail("A criação de documentos está indisponível sem licença válida.");
        }

        if (lines.Count == 0)
        {
            return PosDocumentResult.Fail("O documento não tem artigos.");
        }

        // Preview of a credit note is a PDF only. Issuing (IsDraft false, PreviewOnly false) still persists
        // the note, which is what reserves the source document quantity. Other types keep this method.
        if (header?.PreviewOnly == true && PosDocumentRules.IsCreditNote(documentType))
        {
            return PosDocumentResult.Ok(Guid.Empty, "preview");
        }

        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        var finalConsumerRefusal = await RefuseFinalConsumerInvoiceAsync(
            database, documentType, customerId, cancellationToken);
        if (finalConsumerRefusal is not null)
        {
            return PosDocumentResult.Fail(finalConsumerRefusal);
        }

        var seriesResult = await EnsureSeriesAsync(
            scope.ServiceProvider,
            database,
            documentType,
            createMissingSeries,
            cancellationToken);
        if (seriesResult.Succeeded == false)
        {
            return seriesResult;
        }
        var isDraft = header?.IsDraft == true;
        var typeRules = new DocumentTypeAnalyzer(documentType);
        // FT/orçamento/etc.: sem liquidação no emit — não forçar NU/MONEY. FS/FR exigem método.
        var paymentMethods = Array.Empty<CreateDocumentPaymentMethodDto>();
        if (header?.PaymentMethods is { Count: > 0 })
        {
            paymentMethods = header.PaymentMethods
                .Where(item => item.PaymentMethodId != Guid.Empty && item.Amount > 0)
                .Select(item => new CreateDocumentPaymentMethodDto(item.PaymentMethodId, item.Amount))
                .ToArray();
            if (paymentMethods.Length == 0
                && (typeRules.RequireFullPayment() || typeRules.UsesPaymentMethodsByAcronym()))
            {
                return PosDocumentResult.Fail("Indique o método de pagamento e o valor entregue.");
            }
        }
        else if (typeRules.RequireFullPayment()
            || typeRules.UsesPaymentMethodsByAcronym()
            || string.IsNullOrWhiteSpace(header?.PaymentToken) == false)
        {
            var paymentToken = string.IsNullOrWhiteSpace(header?.PaymentToken) ? "MONEY" : header!.PaymentToken!;
            var paymentMethod = await database.PaymentMethods
                .AsNoTracking()
                .FirstOrDefaultAsync(
                    method => method.IsDeleted == false
                        && (method.Token == paymentToken || method.Acronym == paymentToken),
                    cancellationToken);
            if (paymentMethod is null && isDraft)
            {
                paymentMethod = await database.PaymentMethods
                    .AsNoTracking()
                    .Where(method => method.IsDeleted == false)
                    .OrderBy(method => method.Order)
                    .FirstOrDefaultAsync(cancellationToken);
            }

            if (paymentMethod is null)
            {
                return PosDocumentResult.Fail("Método de pagamento não encontrado.");
            }

            paymentMethods = [new CreateDocumentPaymentMethodDto(paymentMethod.Id, 0)];
        }

        var currencyId = header?.CurrencyId is Guid selectedCurrency && selectedCurrency != Guid.Empty
            ? selectedCurrency
            : (Guid?)null;
        var exchangeRate = 1m;
        if (currencyId is Guid currencyToUse)
        {
            var currency = await database.Currencies
                .AsNoTracking()
                .FirstOrDefaultAsync(item => item.Id == currencyToUse, cancellationToken);
            if (currency is not null && currency.ExchangeRate > 0)
            {
                exchangeRate = currency.ExchangeRate;
            }
        }

        var country = SystemCountry;
        var useAgtRounding = UseAgtRoundingForDocuments();
        var details = lines.Select(line => ToCreateDetail(line, country, useAgtRounding)).ToList();
        var vatOnlyRefusal = await VatOnlyNoteGuard.RefuseAsync(
            database,
            documentType,
            header?.ParentDocumentId,
            customerId,
            _systemInformation.IsPortugal(),
            details,
            cancellationToken);
        if (vatOnlyRefusal is not null)
        {
            return PosDocumentResult.Fail(vatOnlyRefusal);
        }

        var postalRules = await ListCountryPostalRulesAsync(cancellationToken);

        if (_systemInformation.IsPortugal() && typeRules.IsWayBill())
        {
            var obligation = await TransportGuideCirculationGate.ReadObligationMarkedAsync(database, cancellationToken);
            var offlineRefusal = TransportGuideCirculationRules.IssueRefusalWhenOffline(
                obligation,
                documentType,
                isDraft,
                DatabaseStartup.UsesCloud());
            if (offlineRefusal is not null)
            {
                return PosDocumentResult.Fail(offlineRefusal);
            }
        }

        var dto = new CreateDocumentDto(
            Type: documentType,
            CustomerId: customerId,
            PaymentConditionId: header?.PaymentConditionId is Guid paymentCondition && paymentCondition != Guid.Empty ? paymentCondition : null,
            CurrencyId: currencyId,
            ParentId: header?.ParentDocumentId is Guid parent && parent != Guid.Empty ? parent : null,
            ShipToAddress: header?.ShipTo is null ? null : PosDocumentRules.ToAddress(header.ShipTo, postalRules),
            ShipFromAddress: header?.ShipFrom is null ? null : PosDocumentRules.ToAddress(header.ShipFrom, postalRules),
            Discount: header?.DiscountPercent ?? 0,
            Customer: await TypedDocumentCustomerAsync(scope.ServiceProvider, customerId, header?.CustomerAddress, cancellationToken),
            ExchangeRate: exchangeRate,
            TotalDelivery: null,
            Notes: string.IsNullOrWhiteSpace(header?.Notes) ? null : header!.Notes.Trim(),
            Details: details,
            PaymentMethods: paymentMethods,
            IsDraft: isDraft);

        var references = new DocumentReferences(
            scope.ServiceProvider.GetRequiredService<IDocumentRepository>(),
            scope.ServiceProvider.GetRequiredService<IPaymentMethodRepository>(),
            scope.ServiceProvider.GetRequiredService<IDocumentSeriesRepository>(),
            scope.ServiceProvider.GetRequiredService<ICurrencyRepository>(),
            scope.ServiceProvider.GetRequiredService<ICustomerRepository>(),
            scope.ServiceProvider.GetRequiredService<IPaymentConditionRepository>(),
            scope.ServiceProvider.GetRequiredService<IArticleRepository>(),
            scope.ServiceProvider.GetRequiredService<IVatRateRepository>(),
            scope.ServiceProvider.GetRequiredService<IVatExemptionReasonRepository>());

        if (isDraft == false)
        {
            var atSeriesRefusal = await RefuseMissingSeriesAtCodeAsync(
                scope.ServiceProvider,
                documentType,
                cancellationToken);
            if (atSeriesRefusal is not null)
            {
                return PosDocumentResult.Fail(Explain(atSeriesRefusal));
            }
        }

        var capRefusal = await RefuseSimplifiedInvoiceOutsideCapAsync(
            scope.ServiceProvider,
            database,
            documentType,
            isDraft,
            customerId,
            header?.DiscountPercent ?? 0,
            currencyId,
            exchangeRate,
            details,
            invoiceFaceFiscalNumber: null,
            cancellationToken);
        if (capRefusal is not null)
        {
            return PosDocumentResult.Fail(capRefusal);
        }

        var created = await Document.CreateAsync(
            dto,
            references.DocumentRepository,
            references,
            scope.ServiceProvider.GetRequiredService<IDocumentHasher>(),
            country,
            terminalId: null,
            cancellationToken);
        if (created.IsFailure)
        {
            return PosDocumentResult.Fail(Explain(created.Error.Message));
        }

        var document = created.Value!;
        await database.Documents.AddAsync(document, cancellationToken);
        await ApplyDocumentStockAsync(database, document, isDraft, cancellationToken);
        await ApplyLocalFiscalMarksAsync(scope.ServiceProvider, document, cancellationToken);
        await database.SaveChangesAsync(cancellationToken);
        InvalidateCustomerSearchIfCreated(dto);
        return PosDocumentResult.Ok(document.Id, document.Number);
    }

    public Task<PosAtSendResult> SendTransportDocumentToAtAsync(Guid documentId, CancellationToken cancellationToken = default)
    {
        _ = documentId;
        _ = cancellationToken;
        return Task.FromResult(PosAtSendResult.Fail("A comunicação à AT só está disponível com o posto em modo cloud."));
    }

    public async Task<string?> TryGetTransportCirculationRefusalAsync(
        Guid documentId,
        CancellationToken cancellationToken = default)
    {
        if (documentId == Guid.Empty || _systemInformation.IsPortugal() == false)
        {
            return null;
        }

        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        return await TransportGuideCirculationGate.GetCirculationRefusalAsync(
            database,
            documentId,
            DatabaseStartup.UsesCloud(),
            cancellationToken);
    }

    public async Task<bool> UsesTicketPaperAsync(Guid documentId, CancellationToken cancellationToken = default)
    {
        if (documentId == Guid.Empty)
        {
            return false;
        }

        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        var header = await database.Documents
            .AsNoTracking()
            .Where(item => item.Id == documentId)
            .Select(item => new { item.Type, item.ParentId })
            .FirstOrDefaultAsync(cancellationToken);
        if (header is null)
        {
            return false;
        }

        string? sourceType = null;
        bool? sourceIssuedOnTicket = null;
        if (PosDocumentRules.IsCreditNote(header.Type) && header.ParentId is Guid parentId && parentId != Guid.Empty)
        {
            sourceType = await database.Documents
                .AsNoTracking()
                .Where(item => item.Id == parentId)
                .Select(item => item.Type)
                .FirstOrDefaultAsync(cancellationToken);
            sourceIssuedOnTicket = await SourceIssuedOnTicketAsync(database, parentId, cancellationToken);
        }

        var backOfficeOnly = scope.ServiceProvider.GetService<IOperationMode>() is { } mode
            && await mode.IsBackOfficeOnlyAsync(cancellationToken);
        return PosDocumentRules.ChoosePrintPaper(
            header.Type,
            sourceType,
            sourceIssuedOnTicket,
            alreadyPrinted: false,
            backOfficeOnly).Ticket;
    }

    public async Task<string?> CreateA4FileAsync(Guid documentId, CancellationToken cancellationToken = default)
    {
        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        var document = await database.Documents
            .AsNoTracking()
            .Where(item => item.Id == documentId)
            .Select(doc => new PdfDocument
            {
                Type = doc.Type,
                Status = doc.Status,
                IsDraft = doc.IsDraft,
                CreatedAt = doc.CreatedAt,
                Number = doc.Number,
                TypeName = doc.Series!.DocumentType!.Designation,
                Customer = doc.Customer,
                CustomerId = doc.CustomerId,
                Currency = doc.Currency!.Acronym,
                ExchangeRate = doc.ExchangeRate,
                Hash = doc.Hash,
                Discount = doc.Discount,
                TotalDiscount = doc.TotalDiscount,
                TotalFinal = doc.TotalFinal,
                TotalNet = doc.TotalNet,
                TotalTax = doc.TotalTax,
                WithholdingTaxAmount = doc.WithholdingTaxAmount,
                Notes = doc.Notes,
                AtQRCode = doc.ATQRCode,
                Atcud = doc.ATCUD,
                AtDocCodeId = doc.Series!.ATDocCodeValidationSeries,
                ShipFromAddress = doc.ShipFromAddress,
                ShipToAddress = doc.ShipToAddress,
                PaymentCondition = doc.PaymentConditionId != null ? doc.PaymentCondition!.Designation : null,
                PaymentMethods = doc.PaymentMethods!.Select(payment => new PdfPaymentMethod
                {
                    Designation = payment.PaymentMethod!.Designation,
                    Acronym = payment.PaymentMethod.Acronym,
                    Amount = payment.Amount
                }).ToList(),
                Details = doc.Details!.Select(detail => new PdfDocumentDetail
                {
                    CreatedAt = detail.CreatedAt,
                    Order = detail.Order,
                    Code = detail.Code,
                    Designation = detail.Designation,
                    Quantity = detail.TaxBase != null ? VatOnlyNote.DeclaredQuantity : detail.Quantity,
                    TaxBase = detail.TaxBase,
                    Unit = detail.Unit,
                    Price = detail.Price,
                    TotalNet = detail.TotalNet,
                    TotalTax = detail.TotalTax,
                    Tax = detail.Tax,
                    TotalFinal = detail.TotalFinal,
                    VatExemptionReason = detail.VatExemptionReason,
                    ArticleClassAcronym = detail.Article!.Class!.Acronym,
                    Notes = detail.Notes,
                    Discount = detail.Discount,
                    SerialNumber = detail.SerialNumber
                }).ToList()
            })
            .FirstOrDefaultAsync(cancellationToken);
        if (document is null)
        {
            return null;
        }

        document.CustomerOrder = await database.Customers
            .AsNoTracking()
            .Where(customer => customer.Id == document.CustomerId)
            .Select(customer => customer.Order)
            .FirstOrDefaultAsync(cancellationToken);
        document.Details = document.Details.OrderBy(detail => detail.CreatedAt).ToList();
        var parent = await ReadParentDocumentAsync(database, documentId, cancellationToken);
        document.RelatedDocuments = parent is { } source ? [source.Number] : [];

        var country = SystemCountry;
        var fiscalWithholding = document.WithholdingTaxAmount;
        document.WithholdingTaxAmount = DocumentLineCalculator.EffectiveServiceWithholding(
            country, document.WithholdingTaxAmount);
        UseCreditNotePaperAmounts(document);
        var data = new LogicPOS.Application.Features.Finance.Documents.PdfGeneration.DocumentPdfData
        {
            Company = await ReadCompanyAsync(database, cancellationToken),
            Country = country,
            UseAgtRounding = UseAgtRoundingForDocuments(),
            Document = document,
            SoftwareVersion = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0"
        };
        var storedAtQr = document.AtQRCode;
        var fiscalModule = scope.ServiceProvider.GetService<IFiscalModule>();
        var fiscalDocument = new FiscalDocument
        {
            Type = document.Type,
            Number = document.Number,
            Hash = document.Hash,
            QrPayload = storedAtQr,
            WithholdingTaxAmount = fiscalWithholding,
            CurrencyAcronym = document.Currency,
            ExchangeRate = document.ExchangeRate,
            Status = document.Status,
            Atcud = document.Atcud,
            TotalNet = document.TotalNet,
            TotalTax = document.TotalTax,
            TotalFinal = document.TotalFinal,
            Date = document.CreatedAt,
            CustomerFiscalNumber = PosDocumentRules.AtQrCustomerFiscalNumber(document.Customer?.FiscalNumber),
            CustomerCountry = document.Customer?.Country,
            IssuerFiscalNumber = PosDocumentRules.AtQrIssuerFiscalNumber(data.Company.FiscalNumber),
            CountryCode = data.Company.CountryCode2,
            TaxBreakdown = await LocalAtQrTaxes.ReadAsync(database, documentId, storedAtQr, cancellationToken)
        };
        FiscalQrOnPrint.ResolveForPrint(
            storedAtQr,
            fiscalModule,
            fiscalDocument,
            out var fiscalCodeLine,
            out var atQrForPrint);
        var portugalCertified = ThermalFiscalPrintRules.IsPortugalCertifiedFiscalEdition(
            fiscalModule,
            _systemInformation.IsPortugal());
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
            document.AtQRCode = atQrForPrint;
        }

        document.Atcud = AtcudFormat.OrFallback(document.Atcud, document.AtDocCodeId, document.Number);

        var wasPrinted = await database.DocumentPrints.AsNoTracking()
            .AnyAsync(item => item.IsDeleted == false && item.DocumentId == documentId, cancellationToken);
        var backOfficeOnly = scope.ServiceProvider.GetService<IOperationMode>() is { } mode
            && await mode.IsBackOfficeOnlyAsync(cancellationToken);
        bool? sourceIssuedOnTicket = null;
        if (PosDocumentRules.IsCreditNote(document.Type) && parent is { } origin)
        {
            sourceIssuedOnTicket = await SourceIssuedOnTicketAsync(database, origin.Id, cancellationToken);
        }

        var paper = PosDocumentRules.ChoosePrintPaper(
            document.Type,
            parent?.Type,
            sourceIssuedOnTicket,
            wasPrinted,
            backOfficeOnly);
        // Portuguese rules: after the original was delivered, further copies are 2ª via.
        var creditPair = PosDocumentRules.IsCreditNote(document.Type) && wasPrinted == false;

        var safeNumber = string.Concat(document.Number.Select(character => Path.GetInvalidFileNameChars().Contains(character) ? '_' : character));
        var path = Path.Combine(Path.GetTempPath(), $"logicpos-{safeNumber}.pdf");
        var bytes = paper.Ticket
            ? (creditPair ? ThermalTicketPdf.RenderWithHouseCopy(data) : ThermalTicketPdf.Render(data, paper.SecondCopy))
            : (creditPair ? A4DocumentPdf.RenderWithHouseCopy(data) : A4DocumentPdf.Render(data, paper.SecondCopy));
        await File.WriteAllBytesAsync(path, bytes, cancellationToken);
        return path;
    }

    private static async Task<(Guid Id, string Type, string Number)?> ReadParentDocumentAsync(
        LogicPOSDbContext database,
        Guid documentId,
        CancellationToken cancellationToken)
    {
        var parentId = await database.Documents
            .AsNoTracking()
            .Where(item => item.Id == documentId)
            .Select(item => item.ParentId)
            .FirstOrDefaultAsync(cancellationToken);
        if (parentId is not Guid id || id == Guid.Empty)
        {
            return null;
        }

        var parent = await database.Documents
            .AsNoTracking()
            .Where(item => item.Id == id)
            .Select(item => new { item.Id, item.Type, item.Number })
            .FirstOrDefaultAsync(cancellationToken);
        return parent is null ? null : (parent.Id, parent.Type, parent.Number);
    }

    /// <summary>Null when the source has no print. True when any source print was the ticket.</summary>
    private static async Task<bool?> SourceIssuedOnTicketAsync(
        LogicPOSDbContext database,
        Guid parentId,
        CancellationToken cancellationToken)
    {
        var flags = await database.DocumentPrints
            .AsNoTracking()
            .Where(item => item.IsDeleted == false && item.DocumentId == parentId)
            .Select(item => item.IsThermalPrint)
            .ToListAsync(cancellationToken);
        if (flags.Count == 0)
        {
            return null;
        }

        return flags.Any(flag => flag);
    }

    private static void UseCreditNotePaperAmounts(PdfDocument document)
    {
        if (PosDocumentRules.IsCreditNote(document.Type) == false)
        {
            return;
        }

        document.TotalDiscount = PosDocumentRules.CreditNotePaperAmount(document.TotalDiscount);
        document.TotalNet = PosDocumentRules.CreditNotePaperAmount(document.TotalNet);
        document.TotalTax = PosDocumentRules.CreditNotePaperAmount(document.TotalTax);
        document.TotalFinal = PosDocumentRules.CreditNotePaperAmount(document.TotalFinal);
        document.WithholdingTaxAmount = PosDocumentRules.CreditNotePaperAmount(document.WithholdingTaxAmount);
        foreach (var detail in document.Details)
        {
            detail.Quantity = PosDocumentRules.CreditNotePaperAmount(detail.Quantity);
            detail.Price = PosDocumentRules.CreditNotePaperAmount(detail.Price);
            detail.TotalNet = PosDocumentRules.CreditNotePaperAmount(detail.TotalNet);
            detail.TotalTax = PosDocumentRules.CreditNotePaperAmount(detail.TotalTax);
            detail.TotalFinal = PosDocumentRules.CreditNotePaperAmount(detail.TotalFinal);
        }

        if (document.PaymentMethods is null)
        {
            return;
        }

        foreach (var method in document.PaymentMethods)
        {
            method.Amount = PosDocumentRules.CreditNotePaperAmount(method.Amount);
        }
    }

    public async Task<string?> CreateReceiptFileAsync(Guid receiptId, CancellationToken cancellationToken = default)
    {
        if (receiptId == Guid.Empty)
        {
            return null;
        }

        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        var receipt = await database.Receipts
            .AsNoTracking()
            .Include(item => item.PaymentMethod)
            .FirstOrDefaultAsync(item => item.Id == receiptId && item.IsDeleted == false, cancellationToken);
        if (receipt is null)
        {
            return null;
        }

        var links = await database.Payments
            .AsNoTracking()
            .Where(item => item.IsDeleted == false && item.ReceiptId == receiptId)
            .Select(item => new { item.DocumentId, item.CreditAmount, item.DebitAmount })
            .ToListAsync(cancellationToken);
        var documentIds = links.Select(item => item.DocumentId).ToHashSet();
        var documents = await database.Documents
            .AsNoTracking()
            .Where(item => item.IsDeleted == false && documentIds.Contains(item.Id))
            .Select(item => new
            {
                item.Id,
                item.Number,
                item.CreatedAt,
                item.TotalFinal,
                item.Paid,
                item.CustomerId,
                item.Customer
            })
            .ToListAsync(cancellationToken);
        var byId = documents.ToDictionary(item => item.Id);
        var customer = documents.Select(item => item.Customer).FirstOrDefault(item => item is not null);
        var customerId = documents.Select(item => item.CustomerId).FirstOrDefault(item => item != Guid.Empty);
        var customerOrder = customerId == Guid.Empty
            ? 0u
            : await database.Customers.AsNoTracking()
                .Where(item => item.Id == customerId)
                .Select(item => item.Order)
                .FirstOrDefaultAsync(cancellationToken);
        var currency = await database.Currencies.AsNoTracking()
            .Where(item => item.IsDeleted == false && item.Acronym == receipt.CurrencyCode)
            .Select(item => new { item.Designation, item.Acronym })
            .FirstOrDefaultAsync(cancellationToken);

        var pdf = new PdfReceipt
        {
            RefNo = string.IsNullOrWhiteSpace(receipt.RefNo) ? receipt.SourceId : receipt.RefNo,
            Amount = receipt.Amount,
            AmountInWords = receipt.AmountInWords,
            Notes = receipt.Notes,
            CurrencyCode = receipt.CurrencyCode,
            CurrencyDesignation = currency?.Designation ?? receipt.CurrencyCode,
            CurrencyAcronym = currency?.Acronym ?? receipt.CurrencyCode,
            Atcud = receipt.Atcud,
            QrCode = receipt.QrCode,
            CreatedAt = receipt.CreatedAt,
            Status = receipt.Status,
            WithholdingTaxAmount = receipt.WithholdingTaxAmount,
            PaymentMethod = receipt.PaymentMethod?.Designation ?? string.Empty,
            RelatedDocs = documents.Select(item => item.Number).ToArray(),
            Customer = new PdfReceipt.ReceiptCustomer
            {
                Id = customerId,
                Name = customer?.Name ?? string.Empty,
                Order = customerOrder,
                FiscalNumber = customer?.FiscalNumber ?? string.Empty,
                Address = customer?.Address,
                City = customer?.City,
                ZipCode = customer?.ZipCode,
                Country = customer?.Country
            },
            Payments = links
                .Where(item => byId.ContainsKey(item.DocumentId))
                .Select(item =>
                {
                    var document = byId[item.DocumentId];
                    return new PdfReceipt.ReceiptPayment
                    {
                        CreditAmount = item.CreditAmount,
                        DebitAmount = item.DebitAmount,
                        Document = new PdfReceipt.ReceiptPayment.ReceiptPaymentDocument
                        {
                            Id = document.Id,
                            CreatedAt = document.CreatedAt,
                            Number = document.Number,
                            TotalFinal = document.TotalFinal,
                            Paid = document.Paid
                        }
                    };
                })
                .ToList()
        };

        var data = new LogicPOS.Application.Features.Finance.Documents.PdfGeneration.DocumentPdfData
        {
            Company = await ReadCompanyAsync(database, cancellationToken),
            Country = SystemCountry,
            UseAgtRounding = UseAgtRoundingForDocuments(),
            Receipt = pdf,
            SoftwareVersion = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0"
        };
        var safeNumber = string.Concat((pdf.RefNo ?? "recibo").Select(character => Path.GetInvalidFileNameChars().Contains(character) ? '_' : character));
        var path = Path.Combine(Path.GetTempPath(), $"logicpos-recibo-{safeNumber}.pdf");
        var bytes = new Pdf.ReceiptModel(data).ToPdf();
        await File.WriteAllBytesAsync(path, bytes, cancellationToken);
        return path;
    }

    public async Task<DocumentPrintDialogOptions?> GetPrintDialogOptionsAsync(
        Guid documentId,
        CancellationToken cancellationToken = default)
    {
        if (documentId == Guid.Empty)
        {
            return null;
        }

        await using var scope = _scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<LogicPOSDbContext>();
        var row = await database.Documents
            .AsNoTracking()
            .Where(item => item.Id == documentId)
            .Select(item => new { item.Number, item.Type })
            .FirstOrDefaultAsync(cancellationToken);
        if (row is null)
        {
            return null;
        }

        var type = await database.DocumentTypes
            .AsNoTracking()
            .Where(item => item.IsDeleted == false && item.Acronym == row.Type)
            .Select(item => new { item.PrintCopies, item.PrintRequestMotive })
            .FirstOrDefaultAsync(cancellationToken);

        return new DocumentPrintDialogOptions
        {
            Number = row.Number,
            PrintCopies = Math.Clamp(type is null || type.PrintCopies <= 0 ? 1 : type.PrintCopies, 1, 4),
            PrintRequestMotive = type?.PrintRequestMotive ?? true
        };
    }

    private static async Task<CompanyInformation> ReadCompanyAsync(LogicPOSDbContext database, CancellationToken cancellationToken)
    {
        var parameters = await database.PreferenceParameters
            .AsNoTracking()
            .Select(item => new { item.Token, item.Value })
            .ToListAsync(cancellationToken);
        string? Value(string token) => parameters.FirstOrDefault(item => item.Token == token)?.Value;
        return new CompanyInformation
        {
            Name = Value("COMPANY_NAME"),
            BusinessName = Value("COMPANY_BUSINESS_NAME"),
            CommercialName = Value("TICKET_PRINT_COMERCIAL_NAME"),
            LogoPng = Value("REPORT_FILENAME_LOGO"),
            LogoBmp = Value("TICKET_FILENAME_LOGO"),
            Address = Value("COMPANY_ADDRESS"),
            City = Value("COMPANY_CITY"),
            PostalCode = Value("COMPANY_POSTALCODE"),
            CountryCode2 = Value("COMPANY_COUNTRY_CODE2"),
            Phone = Value("COMPANY_TELEPHONE"),
            MobilePhone = Value("COMPANY_MOBILEPHONE"),
            Email = Value("COMPANY_EMAIL"),
            Website = Value("COMPANY_WEBSITE"),
            FiscalNumber = Value("COMPANY_FISCALNUMBER"),
            StockCapital = Value("COMPANY_STOCK_CAPITAL"),
            DocumentFinalLine1 = Value("REPORT_FOOTER_LINE1"),
            DocumentFinalLine2 = Value("REPORT_FOOTER_LINE2"),
            TaxEntity = Value("COMPANY_TAX_ENTITY"),
            Fax = Value("COMPANY_FAX"),
            TicketFinalLine1 = Value("TICKET_FOOTER_LINE1"),
            TicketFinalLine2 = Value("TICKET_FOOTER_LINE2"),
            CurrencyCode = Value("SYSTEM_CURRENCY")
        };
    }

    private async Task<string?> RefuseMissingSeriesAtCodeAsync(
        IServiceProvider services,
        string documentType,
        CancellationToken cancellationToken)
    {
        var fiscal = services.GetService<IFiscalModule>();
        var fiscalAvailable = fiscal?.IsAvailable == true;
        var series = await services.GetRequiredService<IDocumentSeriesRepository>()
            .GetActiveSeriesByDocumentTypeForDocumentCreationAsync(documentType, null, cancellationToken);
        return FiscalSeriesAtRules.RefusalMessageIfMissing(
            documentType,
            series?.ATDocCodeValidationSeries,
            SystemCountry,
            fiscalAvailable);
    }

    private FiscalCountry SystemCountry => _systemInformation.Country;

    private bool UseAgtRoundingForDocuments() => _systemInformation.IsAngola();

    private static CreateDocumentDetailDto ToCreateDetail(PosSaleLine line, FiscalCountry country, bool useAgtRounding)
    {
        return new CreateDocumentDetailDto(
            ArticleId: line.ArticleId,
            Quantity: line.Quantity,
            Price: line.UnitPrice,
            VatExemptionId: line.VatExemptionId,
            VatRateId: line.VatRateId == Guid.Empty ? null : line.VatRateId,
            Discount: line.Discount,
            PriceType: null,
            Notes: line.Notes,
            Country2Code: country.Code2,
            SerialNumber: line.SerialNumber,
            UseAgtRounding: useAgtRounding,
            PriceIncludesVat: line.PriceWithVat,
            VatOnlyAmount: line.VatOnlyAmount);
    }
}
