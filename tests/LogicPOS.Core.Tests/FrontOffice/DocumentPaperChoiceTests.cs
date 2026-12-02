using System.Text;
using LogicPOS.App.Hardware;
using LogicPOS.Core.FrontOffice;

namespace LogicPOS.Core.Tests.FrontOffice;

public sealed class DocumentPaperChoiceTests
{
    [Theory]
    [InlineData("FS", null, "unset", false, true, false)]
    [InlineData("FR", null, "unset", false, true, false)]
    [InlineData("fs", null, "unset", true, true, true)]
    [InlineData("FR", null, "unset", true, true, true)]
    [InlineData("FS A001/1", null, "unset", true, true, true)]
    [InlineData("FT", null, "unset", false, false, false)]
    [InlineData("FT", null, "unset", true, false, true)]
    [InlineData("FT A001/1", null, "ticket", false, false, false)]
    [InlineData("NC", "FS", "ticket", false, true, false)]
    [InlineData("NC", "FR", "ticket", true, true, true)]
    [InlineData("NC", "FS", "unset", true, true, true)]
    [InlineData("NC", "fs", "a4", false, false, false)]
    [InlineData("NC", "FT", "ticket", false, false, false)]
    [InlineData("NC", "FT", "a4", true, false, true)]
    [InlineData("NC", "FT", "unset", false, false, false)]
    [InlineData("NC", null, "unset", false, false, false)]
    public void Paper_follows_type_and_the_source_issue(
        string documentType,
        string? sourceType,
        string sourcePaper,
        bool alreadyPrinted,
        bool ticket,
        bool secondCopy)
    {
        var paper = PosDocumentRules.ChoosePrintPaper(
            documentType,
            sourceType,
            IssuedOnTicket(sourcePaper),
            alreadyPrinted,
            backOfficeOnly: false);

        Assert.Equal(ticket, paper.Ticket);
        Assert.Equal(secondCopy, paper.SecondCopy);
    }

    [Theory]
    [InlineData("FT", false, true)]
    [InlineData("FS", false, false)]
    [InlineData("FR", true, false)]
    [InlineData("NC", false, true)]
    [InlineData("NC", true, false)]
    [InlineData("TRV", false, false)]
    public void Sale_payment_uses_a4_for_an_ft_and_for_an_a4_credit_note(string type, bool ticketPaper, bool a4)
    {
        Assert.Equal(a4, PosDocumentRules.IssuedDocumentUsesA4(type, ticketPaper));
    }

    [Theory]
    [InlineData(false, false, "unset")]
    [InlineData(true, true, "ticket")]
    [InlineData(true, false, "a4")]
    public void Source_paper_stays_unset_until_a_print_exists(bool hasPrint, bool anyThermal, string expected)
    {
        Assert.Equal(IssuedOnTicket(expected), PosDocumentRules.SourceIssuedOnTicket(hasPrint, anyThermal));
    }

    [Fact]
    public void Back_office_keeps_every_document_on_a4_and_still_marks_a_reprint()
    {
        var paper = PosDocumentRules.ChoosePrintPaper("FS", null, true, alreadyPrinted: true, backOfficeOnly: true);
        Assert.False(paper.Ticket);
        Assert.True(paper.SecondCopy);
    }

    [Fact]
    public void Thermal_reprint_keeps_the_second_copy_mark()
    {
        var paper = PosDocumentRules.ChoosePrintPaper("FS", null, null, alreadyPrinted: true, backOfficeOnly: false);
        Assert.True(paper.Ticket);
        Assert.True(paper.SecondCopy);

        var text = Encoding.UTF8.GetString(ThermalInvoiceRenderer.Render(TicketJob(), isSecondCopy: paper.SecondCopy));
        Assert.Contains("2.ª Via", text, StringComparison.Ordinal);
    }

    private static bool? IssuedOnTicket(string sourcePaper) => sourcePaper switch
    {
        "ticket" => true,
        "a4" => false,
        _ => null
    };

    private static ThermalInvoiceJob TicketJob() => new()
    {
        Printer = new ThermalPrinterSettings(),
        PrintQrCode = false,
        Company = new ThermalCompany { Name = "Test Co", FiscalNumber = "123456789" },
        Document = new ThermalDocument
        {
            Type = "FS",
            Number = "FS 2026A1/1",
            Date = new DateTime(2026, 10, 15),
            Currency = "EUR",
            CustomerName = "Consumidor final",
            Lines = [new ThermalDocumentLine { Designation = "Artigo", Quantity = 1, UnitPrice = 1, TotalFinal = 1 }],
            TotalFinal = 1
        }
    };
}
