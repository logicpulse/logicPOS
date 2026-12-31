using LogicPOS.Core.FrontOffice;

namespace LogicPOS.Core.Tests.FrontOffice;

public sealed class PosArticleSearchTests
{
    private static readonly PosCatalog Catalog = new([], [], [
        Article("CAFE", "Café expresso", "5601234567890"),
        Article("CAFEL", "Café com leite", null),
        Article("AGUA", "Água das Pedras", null),
        Article("PAO", "Pão de forma", null),
        Article("123", "Bola de Berlim", null)]);

    [Fact]
    public void Exact_code_wins_over_a_name_that_also_matches()
    {
        var result = PosArticleSearch.Find(Catalog, "cafe");

        Assert.Equal(PosArticleSearchKind.Single, result.Kind);
        Assert.Equal("CAFE", result.Articles.Single().Code);
    }

    [Fact]
    public void Exact_barcode_wins_over_names()
    {
        var result = PosArticleSearch.Find(Catalog, "5601234567890");

        Assert.Equal("CAFE", result.Articles.Single().Code);
    }

    [Fact]
    public void A_single_name_match_is_one_result()
    {
        var result = PosArticleSearch.Find(Catalog, "pedras");

        Assert.Equal(PosArticleSearchKind.Single, result.Kind);
        Assert.Equal("AGUA", result.Articles.Single().Code);
    }

    [Fact]
    public void Several_name_matches_are_listed()
    {
        var result = PosArticleSearch.Find(Catalog, "café");

        Assert.Equal(PosArticleSearchKind.Many, result.Kind);
        Assert.Equal(["CAFE", "CAFEL"], result.Articles.Select(item => item.Code));
    }

    [Theory]
    [InlineData("AGUA DAS")]
    [InlineData("agua")]
    [InlineData("água")]
    [InlineData("  ÁGUA  ")]
    public void Case_and_accents_are_ignored(string text)
    {
        Assert.Equal("AGUA", PosArticleSearch.Find(Catalog, text).Articles.Single().Code);
    }

    [Fact]
    public void Every_word_must_match_in_any_order()
    {
        var result = PosArticleSearch.Find(Catalog, "leite cafe");

        Assert.Equal("CAFEL", result.Articles.Single().Code);
    }

    [Fact]
    public void Names_starting_with_the_text_come_first()
    {
        var catalog = new PosCatalog([], [], [Article("A1", "Queijo de cabra", null), Article("A2", "Cabra assada", null)]);

        var result = PosArticleSearch.Find(catalog, "cabra");

        Assert.Equal(["A2", "A1"], result.Articles.Select(item => item.Code));
    }

    [Theory]
    [InlineData("chocolate")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void No_match_is_none(string? text)
    {
        var result = PosArticleSearch.Find(Catalog, text);

        Assert.Equal(PosArticleSearchKind.None, result.Kind);
        Assert.Empty(result.Articles);
    }

    [Theory]
    [InlineData("caf", "CAFE,CAFEL")]
    [InlineData("12", "123")]
    [InlineData("56012", "CAFE")]
    [InlineData("leite cafe", "CAFEL")]
    [InlineData("agua", "AGUA")]
    [InlineData("chocolate", "")]
    [InlineData("  ", "")]
    public void Part_of_a_code_barcode_or_name_is_suggested(string text, string expected)
    {
        Assert.Equal(expected, string.Join(',', PosArticleSearch.Suggest(Catalog, text, 50).Select(item => item.Code)));
    }

    [Fact]
    public void Suggestions_put_the_closest_first_and_stop_at_the_limit()
    {
        var catalog = new PosCatalog([], [], [
            Article("X1", "Caixa 10 un", null), Article("X2", "10 pregos", null), Article("100", "Broca", null), Article("10", "Martelo", null)]);

        Assert.Equal(["10", "100", "X2", "X1"], PosArticleSearch.Suggest(catalog, "10", 50).Select(item => item.Code));
        Assert.Equal(["10", "100"], PosArticleSearch.Suggest(catalog, "10", 2).Select(item => item.Code));
    }

    private static PosArticle Article(string code, string designation, string? barcode) => new(
        Guid.NewGuid(),
        Guid.NewGuid(),
        designation,
        designation,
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
