using LogicPOS.Application.Features.Finance.Documents.PdfGeneration;
using LogicPOS.Domain.ValueObjects;
using LogicPOS.Shared.Features.Company;
using LogicPOS.Core.FrontOffice.Pdf;
using QuestPDF.Fluent;
using QuestPDF.Infrastructure;
using SkiaSharp;
using Xunit;
using PdfDocument = LogicPOS.Application.Features.Finance.Documents.PdfGeneration.Document;

namespace LogicPOS.Core.Tests;

/// <summary>Company and document data of any size must still produce a PDF, never a layout exception.</summary>
public sealed class DocumentPdfLayoutFacts
{
    static DocumentPdfLayoutFacts() => QuestPDF.Settings.License = LicenseType.Community;

    public static TheoryData<string> AllTypes => new() { "FT", "FR", "NC", "PP", "GT", "RC" };

    [Theory]
    [MemberData(nameof(AllTypes))]
    public void Tall_company_logo_does_not_break_the_layout(string type)
    {
        var data = CreateData(type);
        data.Company.LogoPng = CreateLogo(200, 1000);

        AssertRenders(type, data);
    }

    [Theory]
    [MemberData(nameof(AllTypes))]
    public void Long_notes_continue_on_the_next_page(string type)
    {
        var data = CreateData(type);
        var notes = string.Join("\n", Enumerable.Range(1, 120).Select(i => $"Linha {i}"));
        data.Document!.Notes = notes;
        data.Receipt!.Notes = notes;

        AssertRenders(type, data);
    }

    [Theory]
    [InlineData("FR")]
    [InlineData("GT")]
    public void Many_related_documents_do_not_break_the_layout(string type)
    {
        var data = CreateData(type);
        data.Document!.RelatedDocuments = Enumerable.Range(1, 200).Select(i => $"FT 2026S1/{i}").ToList();

        AssertRenders(type, data);
    }

    [Fact]
    public void Long_payment_method_names_do_not_break_the_invoice_receipt()
    {
        var data = CreateData("FR");
        data.Document!.PaymentMethods = Enumerable.Range(1, 4).Select(_ => new PaymentMethod
        {
            Designation = "Transferência bancária para a conta principal da empresa em Luanda",
            Acronym = "TB",
            Amount = 285m
        }).ToList();

        AssertRenders("FR", data);
    }

    private static void AssertRenders(string type, DocumentPdfData data)
    {
        IDocument model = type switch
        {
            "RC" => new ReceiptModel(data),
            "GT" => new GuideModel(data),
            "PP" => new InformativeModel(data),
            "NC" => new CreditNoteModel(data),
            "FR" => new InvoiceReceiptModel(data),
            _ => new InvoiceModel(data)
        };

        Assert.NotEmpty(model.GeneratePdf());
    }

    private static string CreateLogo(int width, int height)
    {
        using var bitmap = new SKBitmap(width, height);
        bitmap.Erase(SKColors.Navy);
        using var image = SKImage.FromBitmap(bitmap);
        using var png = image.Encode(SKEncodedImageFormat.Png, 100);
        return Convert.ToBase64String(png.ToArray());
    }

    private static DocumentPdfData CreateData(string type)
    {
        var createdAt = new DateTime(2026, 1, 2);
        ShipAddress Address() => new()
        {
            AddressDetail = "Rua 1", City = "Luanda", Country = "AO", DeliveryDate = createdAt
        };

        return new DocumentPdfData
        {
            Country = FiscalCountry.Angola,
            SoftwareVersion = "1.0",
            Company = new CompanyInformation { Name = "Empresa", Address = "Rua 1", City = "Luanda" },
            Document = new PdfDocument
            {
                Type = type,
                TypeName = "Documento",
                Number = $"{type} 2026S1/1",
                Status = "N",
                CreatedAt = createdAt,
                Hash = new string('A', 172),
                Currency = "AOA",
                Customer = new DocumentCustomer { Name = "Cliente", FiscalNumber = "5417000000" },
                PaymentMethods = [new PaymentMethod { Designation = "Numerário", Acronym = "NU", Amount = 1140m }],
                RelatedDocuments = [],
                ShipFromAddress = Address(),
                ShipToAddress = Address(),
                TotalNet = 1000m,
                TotalTax = 140m,
                TotalFinal = 1140m,
                Details =
                [
                    new DocumentDetail
                    {
                        Code = "A1", Designation = "Artigo", Quantity = 1, Unit = "UN", Price = 1000m,
                        TotalNet = 1000m, TotalTax = 140m, TotalFinal = 1140m, ArticleClassAcronym = "P",
                        Tax = new DocumentDetailTax { Percentage = 14, Code = "NOR", Designation = "Normal" }
                    }
                ]
            },
            Receipt = new Receipt
            {
                RefNo = "RC 2026S1/1",
                Status = "N",
                CreatedAt = createdAt,
                QrCode = "RC 2026S1/1",
                CurrencyCode = "AOA",
                AmountInWords = "mil",
                Customer = new Receipt.ReceiptCustomer { Name = "Cliente", FiscalNumber = "5417000000" },
                Payments = []
            }
        };
    }
}
