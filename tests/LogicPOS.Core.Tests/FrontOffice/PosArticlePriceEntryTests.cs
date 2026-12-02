using LogicPOS.Core.FrontOffice;

namespace LogicPOS.Core.Tests.FrontOffice;

public sealed class PosArticlePriceEntryTests
{
    [Fact]
    public void Catalog_price_without_variable_flag_enters_the_ticket()
    {
        var article = Create(catalogPrice: 2.40m, pvpVariable: false);

        Assert.False(article.RequiresPriceEntry);
    }

    [Fact]
    public void Variable_price_flag_still_asks_when_a_catalog_price_exists()
    {
        var article = Create(catalogPrice: 2.40m, pvpVariable: true);

        Assert.True(article.RequiresPriceEntry);
    }

    [Fact]
    public void Zero_catalog_price_stays_the_unset_sentinel()
    {
        // GTK TicketList: empty price asks; PVPVariable is the explicit ask-price flag.
        var unset = Create(catalogPrice: 0m, pvpVariable: false);
        var openPrice = Create(catalogPrice: 0m, pvpVariable: true);

        Assert.True(unset.RequiresPriceEntry);
        Assert.True(openPrice.RequiresPriceEntry);
    }

    private static PosArticle Create(decimal catalogPrice, bool pvpVariable) =>
        new(
            Guid.NewGuid(),
            Guid.NewGuid(),
            "Item",
            "Item",
            "1",
            barcode: null,
            favorite: false,
            catalogPrice,
            priceIncludesVat: false,
            vatPercentage: 23m,
            defaultQuantity: 1m,
            discount: 0m,
            vatRateId: Guid.NewGuid(),
            pvpVariable: pvpVariable);
}