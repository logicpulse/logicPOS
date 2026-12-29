using LogicPOS.Application.Features.Finance.Documents.PdfGeneration;
using LogicPOS.Core.Fiscal;
using LogicPOS.Domain.Entities.Finance.Calculations;
using LogicPOS.Domain.ValueObjects;
using LogicPOS.Shared.Features.Company;
using PdfDetail = LogicPOS.Application.Features.Finance.Documents.PdfGeneration.DocumentDetail;
using PdfDocument = LogicPOS.Application.Features.Finance.Documents.PdfGeneration.Document;
using PdfPayment = LogicPOS.Application.Features.Finance.Documents.PdfGeneration.PaymentMethod;

namespace LogicPOS.Core.FrontOffice;

public sealed class DocumentPreviewLine
{
    public string Code { get; init; } = string.Empty;

    public string Designation { get; init; } = string.Empty;

    public decimal Quantity { get; init; }

    public decimal NetUnitPrice { get; init; }

    public bool PriceIncludesVat { get; init; }

    public decimal ShelfUnitPrice { get; init; }

    public decimal Discount { get; init; }

    public decimal VatPercentage { get; init; }

    public decimal TotalNet { get; init; }

    public decimal TotalFinal { get; init; }

    public string? Notes { get; init; }

    /// <summary>Notes of the article record, printed when the line has none, as on the issued document.</summary>
    public string? ArticleNotes { get; init; }

    /// <summary>VAT to correct on a note that changes only the VAT; null on every other line.</summary>
    public decimal? VatOnlyAmount { get; init; }
}

public sealed class DocumentPreview
{
    public string Acronym { get; init; } = string.Empty;

    public string TypeName { get; init; } = string.Empty;

    public string CustomerName { get; init; } = string.Empty;

    public string FiscalNumber { get; init; } = string.Empty;

    public string? Address { get; init; }

    public string? City { get; init; }

    public string? PostalCode { get; init; }

    public string? Country { get; init; }

    public string? Notes { get; init; }

    public string? PaymentCondition { get; init; }

    public string Currency { get; init; } = "EUR";

    public string? CompanyAddress { get; init; }

    public string? CompanyCity { get; init; }

    public string? CompanyPostalCode { get; init; }

    public string? CompanyCountry { get; init; }

    /// <summary>When set, used for the PDF company block (name, logo, contacts).</summary>
    public CompanyInformation? Company { get; init; }

    public ShipAddress? ShipTo { get; init; }

    public ShipAddress? ShipFrom { get; init; }

    public IReadOnlyList<DocumentPreviewLine> Lines { get; init; } = [];
}

public static class DocumentPreviewFile
{
    public static string Write(DocumentPreview preview)
    {
        var country = FiscalCountry.Parse(preview.CompanyCountry ?? preview.Company?.CountryCode2 ?? "PT");
        var useAgtRounding = country.IsAngola;
        var details = preview.Lines.Select((line, index) =>
        {
            var totals = DocumentLineCalculator.CalculateLine(
                line.ShelfUnitPrice > 0 ? line.ShelfUnitPrice : line.NetUnitPrice,
                line.PriceIncludesVat,
                line.Quantity,
                line.Discount,
                0,
                line.VatPercentage,
                useAgtRounding);
            return new PdfDetail
        {
            CreatedAt = DateTime.Now,
            Order = (uint)(index + 1),
            Code = line.Code,
            Designation = line.Designation,
            Quantity = line.Quantity,
            Price = line.NetUnitPrice,
            Discount = line.Discount,
            TaxBase = line.VatOnlyAmount is { } vat ? VatOnlyNote.TaxBase(vat, line.VatPercentage) : null,
            TotalNet = totals.TotalNet,
            TotalTax = line.VatOnlyAmount ?? totals.TotalTax,
            TotalFinal = line.VatOnlyAmount ?? totals.TotalFinal,
            Notes = string.IsNullOrWhiteSpace(line.Notes) ? line.ArticleNotes : line.Notes,
            ArticleClassAcronym = string.Empty,
            Tax = new DocumentDetailTax
            {
                Designation = "IVA",
                Type = "IVA",
                Code = "NOR",
                Description = "IVA",
                Percentage = line.VatPercentage,
                CountryRegion = country.Code2
            }
        };
        }).ToList();
        var totalNet = details.Sum(detail => detail.TotalNet);
        var totalFinal = details.Sum(detail => detail.TotalFinal);
        var document = new PdfDocument
        {
            Type = preview.Acronym,
            Status = "N",
            IsDraft = true,
            CreatedAt = DateTime.Now,
            Number = "Pré-visualização",
            TypeName = preview.TypeName,
            CustomerId = Guid.Empty,
            Customer = new DocumentCustomer
            {
                Name = string.IsNullOrWhiteSpace(preview.CustomerName) ? "Consumidor Final" : preview.CustomerName,
                FiscalNumber = preview.FiscalNumber,
                Address = preview.Address,
                City = preview.City,
                ZipCode = preview.PostalCode,
                Country = preview.Country
            },
            Currency = string.IsNullOrWhiteSpace(preview.Currency) ? "EUR" : preview.Currency,
            Hash = string.Empty,
            Notes = preview.Notes,
            PaymentCondition = preview.PaymentCondition,
            TotalNet = totalNet,
            TotalTax = totalFinal - totalNet,
            TotalFinal = totalFinal,
            Details = details,
            RelatedDocuments = [],
            ShipToAddress = preview.ShipTo ?? new ShipAddress(),
            ShipFromAddress = preview.ShipFrom ?? new ShipAddress(),
            PaymentMethods =
            [
                new PdfPayment
                {
                    Designation = "Pré-visualização",
                    Acronym = "PREV",
                    Amount = totalFinal
                }
            ]
        };
        var company = preview.Company ?? new CompanyInformation();
        company.Address ??= preview.CompanyAddress;
        company.City ??= preview.CompanyCity;
        company.PostalCode ??= preview.CompanyPostalCode;
        company.CountryCode2 ??= preview.CompanyCountry;
        company.CurrencyCode ??= document.Currency;
        var data = new DocumentPdfData
        {
            Company = company,
            Country = country,
            UseAgtRounding = useAgtRounding,
            Document = document,
            SoftwareVersion = "preview"
        };
        var path = Path.Combine(Path.GetTempPath(), "logicpos-preview.pdf");
        File.WriteAllBytes(path, A4DocumentPdf.Render(data));
        return path;
    }
}
