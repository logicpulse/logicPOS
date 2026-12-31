using LogicPOS.Core.FrontOffice;

namespace LogicPOS.Core.Tests.Finance;

public sealed class SettledSaleDocumentTypeTests
{
    private static PosDocumentRules.SettledSaleContext Ctx(
        string? module,
        decimal total,
        bool artigo53 = false,
        bool ambulante = false,
        bool allProducts = true,
        string? buyerNif = null)
        => new(module, total, false, artigo53, ambulante, allProducts, buyerNif);

    [Theory]
    [InlineData("restaurant", 80, false, "FS")]
    [InlineData("restaurant", 100, false, "FS")]
    [InlineData("restaurant", 100.01, false, "FR")]
    [InlineData("cafe", 50, false, "FS")]
    [InlineData("cafe", 150, false, "FR")]
    [InlineData("parking", 80, false, "FS")]
    [InlineData("parking", 150, false, "FR")]
    [InlineData("restaurant", 200, true, "FR")]
    public void Resolve_settled_sale_type_from_mode_and_total(string? module, decimal total, bool angola, string expected)
    {
        if (angola)
        {
            Assert.Equal(expected, PosDocumentRules.ResolveSettledSaleDocumentType(
                new PosDocumentRules.SettledSaleContext(module, total, true, false, false, true, null)));
            return;
        }

        Assert.Equal(expected, PosDocumentRules.ResolveSettledSaleDocumentType(Ctx(module, total)));
    }

    [Theory]
    [InlineData("bakery", 900, true, null, "FS")]
    [InlineData("bakery", 1000, true, null, "FS")]
    [InlineData("bakery", 1000.01, true, null, "FR")]
    [InlineData("retail", 500, true, null, "FS")]
    [InlineData("butchery", 80, false, "S", "FS")]
    [InlineData("butchery", 150, false, "S", "FR")]
    [InlineData("butchery", 1000.01, false, null, "FR")]
    public void Retail_cap_goods_only(string module, decimal total, bool allProducts, string? mixedClass, string expected)
    {
        var classes = allProducts
            ? new[] { "P" }
            : new[] { "P", mixedClass ?? "S" };
        Assert.Equal(expected, PosDocumentRules.ResolveSettledSaleDocumentType(new PosDocumentRules.SettledSaleContext(
            module, total, false, false, false, PosDocumentRules.AllLinesAreProducts(classes), null)));
    }

    [Theory]
    [InlineData("bakery", 1500, "512345678")]
    [InlineData("restaurant", 1500, "512345678")]
  public void Sujeito_passivo_caps_at_one_hundred(string module, decimal total, string nif)
    {
        Assert.Equal("FS", PosDocumentRules.ResolveSettledSaleDocumentType(Ctx(module, 80, buyerNif: nif)));
        Assert.Equal("FR", PosDocumentRules.ResolveSettledSaleDocumentType(Ctx(module, 150, buyerNif: nif)));
        Assert.Equal(PosDocumentRules.ServiceSimplifiedInvoiceCap, PosDocumentRules.ResolveSimplifiedInvoiceCap(Ctx(module, total, buyerNif: nif)));
    }

    [Fact]
    public void Artigo53_removes_cap()
    {
        var context = Ctx("restaurant", 5000, artigo53: true);
        Assert.Null(PosDocumentRules.ResolveSimplifiedInvoiceCap(context));
        Assert.Equal("FS", PosDocumentRules.ResolveSettledSaleDocumentType(context));
    }

    [Fact]
    public void Ambulante_opens_thousand_outside_service_modes()
    {
        var context = Ctx("default", 900, ambulante: true);
        Assert.Equal(PosDocumentRules.RetailSimplifiedInvoiceCap, PosDocumentRules.ResolveSimplifiedInvoiceCap(context));
        Assert.Equal("FS", PosDocumentRules.ResolveSettledSaleDocumentType(Ctx("default", 900, ambulante: true)));
    }

    [Fact]
    public void Ambulante_does_not_raise_restaurant_cap()
    {
        Assert.Equal(PosDocumentRules.ServiceSimplifiedInvoiceCap, PosDocumentRules.ResolveSimplifiedInvoiceCap(Ctx("restaurant", 50, ambulante: true)));
    }

    [Theory]
    [InlineData("restaurant", true)]
    [InlineData("cafe", true)]
    [InlineData("parking", true)]
    [InlineData("Café", true)]
    [InlineData("bakery", false)]
    public void Service_hundred_cap_applies_to_service_modes(string module, bool capped)
    {
        Assert.Equal(capped, PosDocumentRules.UsesServiceHundredCap(module));
    }

    [Theory]
    [InlineData("FR", false)]
    [InlineData("FT", true)]
    [InlineData("FS", false)]
    public void Fatura_recibo_does_not_require_named_customer(string acronym, bool required)
    {
        Assert.Equal(required, PosDocumentRules.RequiresNamedCustomer(acronym));
    }

    [Theory]
    [InlineData("FS", true)]
    [InlineData("FR", true)]
    [InlineData("FT", false)]
    [InlineData("ND", false)]
    public void Only_simplified_and_invoice_receipt_default_to_final_consumer(string acronym, bool defaults)
    {
        Assert.Equal(defaults, PosDocumentRules.DefaultsToFinalConsumer(acronym));
    }

    [Theory]
    [InlineData("FS", true)]
    [InlineData("fr", true)]
    [InlineData("FS A001/1", true)]
    [InlineData("FT A001/1", false)]
    [InlineData("NC", false)]
    public void Only_simplified_and_invoice_receipt_use_the_thermal_printer(string acronym, bool thermal)
    {
        Assert.Equal(thermal, PosDocumentRules.UsesThermalPrinter(acronym));
    }

    [Fact]
    public void Company_nif_above_cap_requires_named_customer()
    {
        var context = Ctx("restaurant", 150, buyerNif: "512345678");
        Assert.NotNull(PosDocumentRules.ValidateCompanyBuyerForSettledSale(context, null, null, null, true));
        Assert.Null(PosDocumentRules.ValidateCompanyBuyerForSettledSale(
            context,
            "Empresa",
            "Rua A",
            "512345678",
            false));
    }

    [Theory]
    [InlineData("999999990", true, null)]
    [InlineData("123456789", true, "123456789")]
    [InlineData("512345678", false, "512345678")]
    public void Invoice_face_nif_rules(string nif, bool finalConsumer, string? expected)
    {
        Assert.Equal(expected, PosDocumentRules.ResolveInvoiceFaceFiscalNumber(nif, finalConsumer, nif));
    }

    [Theory]
    [InlineData("999999990", null)]
    [InlineData("123456789", "123456789")]
    public void Thermal_hides_final_consumer_generic_nif(string stored, string? face)
    {
        Assert.Equal(face, PosDocumentRules.ThermalCustomerFiscalNumber(stored));
    }

    [Fact]
    public void Can_issue_simplified_refused_outside_cap()
    {
        var context = Ctx("bakery", 1500);
        Assert.False(PosDocumentRules.CanIssueSimplifiedInvoice(context));
    }

    [Theory]
    [InlineData("default", 100, true, false, null, "FS")]
    [InlineData("default", 100.01, true, false, null, "FR")]
    [InlineData("default", 1000, true, true, null, "FS")]
    [InlineData("default", 1000.01, true, true, null, "FR")]
    [InlineData("default", 150, false, true, null, "FR")]
    [InlineData("default", 150, true, true, "512345678", "FR")]
    [InlineData("restaurant", 100, true, false, null, "FS")]
    [InlineData("restaurant", 100.01, true, true, null, "FR")]
    [InlineData("cafe", 150, true, true, null, "FR")]
    [InlineData("parking", 150, true, true, null, "FR")]
    [InlineData("retail", 1000, true, false, null, "FS")]
    [InlineData("retail", 1000.01, true, false, null, "FR")]
    [InlineData("bakery", 1000, true, false, "123456789", "FS")]
    [InlineData("butchery", 150, true, false, "512345678", "FR")]
    [InlineData("butchery", 80, true, false, "612345678", "FS")]
    [InlineData("clothingstore", 1000, true, false, null, "FS")]
    [InlineData("hardwarestore", 1000.01, true, false, null, "FR")]
    [InlineData("seafoodstore", 100, false, false, null, "FS")]
    [InlineData("seafoodstore", 100.01, false, false, null, "FR")]
    [InlineData("shoestore", 1000, true, false, null, "FS")]
    [InlineData("unknown-mode", 150, true, false, null, "FR")]
    public void Settled_sale_type_matches_artigo_40(
        string module,
        decimal total,
        bool allProducts,
        bool ambulante,
        string? buyerNif,
        string expected)
    {
        var context = Ctx(module, total, ambulante: ambulante, allProducts: allProducts, buyerNif: buyerNif);
        Assert.Equal(expected, PosDocumentRules.ResolveSettledSaleDocumentType(context));
        Assert.Equal(expected == "FS", PosDocumentRules.CanIssueSimplifiedInvoice(context));
    }

    [Theory]
    [InlineData(80, false, null, "FS")]
    [InlineData(80, false, "FS", "FS")]
    [InlineData(80, false, "FR", "FR")]
    [InlineData(150, false, null, "FR")]
    [InlineData(150, false, "FS", "FR")]
    [InlineData(80, true, null, "FR")]
    [InlineData(80, true, "FS", "FR")]
    public void Payment_choice_never_puts_an_fs_over_the_cap(decimal total, bool angola, string? chosen, string expected)
    {
        var context = Ctx("restaurant", total) with { IsAngola = angola };
        Assert.Equal(expected, PosDocumentRules.ResolveChosenDocumentType(context, chosen));
        Assert.Equal(angola == false && total <= 100, PosDocumentRules.CanChooseSimplifiedInvoice(context));
    }

    [Theory]
    [InlineData("FS", true, true)]
    [InlineData("FR", true, true)]
    [InlineData("FT", false, true)]
    [InlineData("OR", false, false)]
    [InlineData("PF", false, false)]
    [InlineData("PP", false, false)]
    [InlineData("FP", false, false)]
    [InlineData("GT", false, false)]
    [InlineData("GR", false, false)]
    [InlineData("GC", false, false)]
    public void Only_fs_and_fr_are_paid_on_issue(string type, bool paid, bool invoicesTheBill)
    {
        Assert.Contains(type, PosDocumentRules.BillDocumentTypes);
        Assert.Equal(paid, PosDocumentRules.IsPaidOnIssue(type));
        Assert.Equal(invoicesTheBill, PosDocumentRules.InvoicesTheBill(type));
    }

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(10, 0, 10)]
    [InlineData(0, 5, 5)]
    [InlineData(10, 10, 19)]
    [InlineData(100, 10, 100)]
    public void Line_and_customer_discounts_combine(decimal line, decimal customer, decimal expected)
        => Assert.Equal(expected, PosDocumentRules.CombineDiscounts(line, customer));

    [Fact]
    public void Unmarked_exemption_restores_the_cap()
    {
        Assert.Equal("FR", PosDocumentRules.ResolveSettledSaleDocumentType(Ctx("restaurant", 5000)));
        Assert.Equal("FS", PosDocumentRules.ResolveSettledSaleDocumentType(Ctx("restaurant", 5000, artigo53: true)));
    }
}