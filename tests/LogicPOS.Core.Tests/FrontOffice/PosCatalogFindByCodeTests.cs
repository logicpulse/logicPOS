using LogicPOS.Core.FrontOffice;

namespace LogicPOS.Core.Tests.FrontOffice;

public sealed class PosCatalogFindByCodeTests
{
    private static readonly PosCatalog Catalog = new([], [], [Article("CAFE", "5601234567890"), Article("AGUA", null)]);

    [Theory]
    [InlineData("CAFE")]
    [InlineData(" cafe ")]
    [InlineData("5601234567890")]
    public void Exact_code_or_barcode_finds_the_article(string text)
    {
        Assert.Equal("CAFE", Catalog.FindByCode(text)?.Code);
    }

    [Theory]
    [InlineData("CAF")]
    [InlineData("560123456789")]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData(null)]
    public void Anything_else_finds_nothing(string? text)
    {
        Assert.Null(Catalog.FindByCode(text));
    }

    private static PosArticle Article(string code, string? barcode) => new(
        Guid.NewGuid(),
        Guid.NewGuid(),
        code,
        code,
        code,
        barcode,
        favorite: false,
        catalogPrice: 1m,
        priceIncludesVat: false,
        vatPercentage: 23m,
        defaultQuantity: 1m,
        discount: 0m,
        vatRateId: Guid.NewGuid());
}
