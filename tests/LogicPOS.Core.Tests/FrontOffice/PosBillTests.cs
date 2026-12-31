using LogicPOS.Core.FrontOffice;

namespace LogicPOS.Core.Tests.FrontOffice;

public sealed class PosBillTests
{
    private static readonly Guid CoffeeId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    [Fact]
    public void New_line_has_the_article_code()
    {
        var line = new PosTicketLine(Article(CoffeeId, "CAFE", 1.00m));

        Assert.Equal("CAFE", line.Code);
    }

    [Fact]
    public void Saved_line_has_the_catalog_article_code()
    {
        var stored = new PosStoredLine(CoffeeId, quantity: 3m, netUnitPrice: 0.80m, discount: 10m, code: "OLD");

        var line = PosTicketLine.FromStored(stored, Article(CoffeeId, "CAFE", 1.00m));

        Assert.Equal("CAFE", line.Code);
        Assert.Equal(3m, line.Quantity);
        Assert.Equal(0.80m, line.NetUnitPrice);
        Assert.Equal(10m, line.Discount);
    }

    [Theory]
    [InlineData("12.35")] // catalog price, untouched
    [InlineData("2.00")]
    [InlineData("13.99")]
    public void Saved_line_keeps_the_price_with_VAT_it_was_sold_at(string sold)
    {
        var article = new PosArticle(
            CoffeeId, Guid.NewGuid(), "Café", "Café", "CAFE", null, false, 12.35m,
            priceIncludesVat: true, vatPercentage: 23m, defaultQuantity: 1, discount: 0m, vatRateId: Guid.NewGuid());
        var price = decimal.Parse(sold, System.Globalization.CultureInfo.InvariantCulture);
        // The order keeps the net price with six decimals
        var net = decimal.Round(price / 1.23m, 6);

        var line = PosTicketLine.FromStored(new PosStoredLine(CoffeeId, quantity: 1m, netUnitPrice: net), article);

        Assert.Equal(price, line.DisplayUnitPrice);
        Assert.Equal(price, line.Total);
        Assert.Equal(net, line.NetUnitPrice);
    }

    [Fact]
    public void Saved_line_keeps_the_order_code_when_the_article_left_the_catalog()
    {
        var stored = new PosStoredLine(
            CoffeeId, quantity: 2m, netUnitPrice: 1.00m, designation: "Café", vatPercentage: 23m, code: "CAFE");

        var line = PosTicketLine.FromStored(stored, article: null);

        Assert.Equal("CAFE", line.Code);
        Assert.Equal("Café", line.Designation);
        Assert.Equal(23m, line.VatPercentage);
        Assert.Equal(2.46m, line.Total);
    }

    [Fact]
    public void A_saved_line_is_found_again_after_the_order_is_read_again()
    {
        var target = new PosBillLine(Stored(quantity: 2m, price: 1.00m, discount: 0m), IsSaved: true);
        var reread = new List<PosTicketLine>
        {
            Stored(quantity: 2m, price: 1.00m, discount: 10m),
            Stored(quantity: 5m, price: 1.00m, discount: 0m),
            Stored(quantity: 2m, price: 1.00m, discount: 0m)
        };

        Assert.Equal(2, new PosBill(reread, new PosTicket()).IndexOf(target));
        Assert.Equal(1, new PosBill(reread.Take(2).ToList(), new PosTicket()).IndexOf(target));
        Assert.Equal(-1, new PosBill(reread.Take(1).ToList(), new PosTicket()).IndexOf(target));
    }

    [Fact]
    public void A_new_line_is_found_after_the_saved_lines_and_only_by_itself()
    {
        var ticket = new PosTicket();
        ticket.Add(Article(CoffeeId, "CAFE", 1.00m));
        var bill = new PosBill([Stored(quantity: 1m, price: 1.00m, discount: 0m)], ticket);

        Assert.Equal(1, bill.IndexOf(bill.Lines[1]));
        Assert.Equal(-1, bill.IndexOf(new PosBillLine(new PosTicketLine(Article(CoffeeId, "CAFE", 1.00m)), IsSaved: false)));
    }

    [Theory]
    [InlineData(23, 6)]
    [InlineData(6, 23)]
    [InlineData(0, 23)]
    [InlineData(23, 0)]
    public void Saved_line_keeps_the_price_with_VAT_when_the_rate_of_the_article_changes(int soldRate, int currentRate)
    {
        var vatRateId = Guid.NewGuid();
        var article = new PosArticle(
            CoffeeId, Guid.NewGuid(), "Café", "Café", "CAFE", null, false, 1.00m,
            priceIncludesVat: true, vatPercentage: currentRate, defaultQuantity: 1, discount: 0m, vatRateId: vatRateId);
        var soldNet = decimal.Round(1.00m / (1 + soldRate / 100m), 6);

        var line = PosTicketLine.FromStored(new PosStoredLine(CoffeeId, 1m, soldNet, vatPercentage: soldRate), article);

        Assert.Equal(1.00m, line.DisplayUnitPrice);
        Assert.Equal(1.00m, line.Total);
        // The document takes the price with VAT and the current rate, so the net price shown follows that rate
        Assert.Equal(vatRateId, line.VatRateId);
        Assert.Equal((decimal)currentRate, line.VatPercentage);
        Assert.Equal(1.00m, decimal.Round(line.NetUnitPrice * (1 + currentRate / 100m), 4));
        // The order is still asked for the price it has
        Assert.Equal(soldNet, line.OrderNetUnitPrice);
    }

    [Fact]
    public void Price_left_in_the_order_is_written_at_the_rate_the_order_has()
    {
        var article = new PosArticle(
            CoffeeId, Guid.NewGuid(), "Café", "Café", "CAFE", null, false, 1.23m,
            priceIncludesVat: true, vatPercentage: 6m, defaultQuantity: 1, discount: 0m, vatRateId: Guid.NewGuid());
        var line = PosTicketLine.FromStored(new PosStoredLine(CoffeeId, 1m, 1.00m, vatPercentage: 23m), article);

        Assert.Equal(1.00m, line.ToOrderNetUnitPrice(line.NetUnitPrice));
        Assert.Equal(0.50m, line.ToOrderNetUnitPrice(line.NetUnitPrice / 2m));
    }

    [Fact]
    public void Saved_line_is_found_by_its_own_id_among_equal_ones()
    {
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var target = new PosBillLine(Stored(2m, 1.00m, 0m, second), IsSaved: true);

        Assert.Equal(1, new PosBill([Stored(2m, 1.00m, 0m, first), Stored(2m, 1.00m, 0m, second)], new PosTicket()).IndexOf(target));
        Assert.Equal(1, new PosBill([Stored(2m, 1.00m, 0m, first), Stored(7m, 9.00m, 5m, second)], new PosTicket()).IndexOf(target));
    }

    [Fact]
    public void A_replaced_line_is_the_last_of_the_equal_ones()
    {
        var replaced = new PosBillLine(Stored(5m, 1.00m, 0m, Guid.NewGuid()), IsSaved: true);
        var bill = new PosBill([Stored(5m, 1.00m, 0m, Guid.NewGuid()), Stored(5m, 1.00m, 0m, Guid.NewGuid())], new PosTicket());

        Assert.Equal(1, bill.IndexOf(replaced));
    }

    private static PosTicketLine Stored(decimal quantity, decimal price, decimal discount, Guid? orderLineId = null)
        => PosTicketLine.FromStored(new PosStoredLine(CoffeeId, quantity, price, discount: discount, orderLineId: orderLineId), article: null);

    [Fact]
    public void Bill_lists_saved_lines_first_and_marks_each_line()
    {
        var saved = new List<PosTicketLine> { Saved("CAFE"), Saved("BOLO") };
        var ticket = new PosTicket();
        ticket.Add(Article(Guid.NewGuid(), "AGUA", 1.00m));

        var bill = new PosBill(saved, ticket);

        Assert.Equal(
            [("CAFE", true), ("BOLO", true), ("AGUA", false)],
            bill.Lines.Select(item => (item.Line.Code, item.IsSaved)));
    }

    [Fact]
    public void Bill_total_is_saved_plus_new_lines()
    {
        var saved = new List<PosTicketLine> { Saved("CAFE", price: 1.00m, quantity: 2m) };
        var ticket = new PosTicket();
        ticket.Add(Article(Guid.NewGuid(), "AGUA", 1.50m, priceIncludesVat: true, vat: 23m));

        var bill = new PosBill(saved, ticket);

        Assert.Equal([2.46m, 1.50m], bill.Lines.Select(item => item.Line.Total));
        Assert.Equal(3.96m, bill.Total);
    }

    [Fact]
    public void Bill_quantity_counts_saved_and_new_lines()
    {
        var saved = new List<PosTicketLine> { Saved("CAFE", quantity: 2m) };
        var ticket = new PosTicket();
        ticket.Add(Article(Guid.NewGuid(), "AGUA", 1.50m));

        Assert.Equal(3m, new PosBill(saved, ticket).Quantity);
    }

    [Fact]
    public void Same_article_at_the_same_price_adds_to_the_new_line()
    {
        var bill = new PosBill([], new PosTicket());

        bill.Add(Article(CoffeeId, "CAFE", 1.00m));
        bill.Add(Article(CoffeeId, "CAFE", 1.00m));

        Assert.Equal(2m, Assert.Single(bill.Lines).Line.Quantity);
    }

    [Fact]
    public void Same_article_at_another_price_creates_a_new_line()
    {
        var bill = new PosBill([], new PosTicket());

        bill.Add(Article(CoffeeId, "CAFE", 1.00m));
        bill.Add(Article(CoffeeId, "CAFE", 1.00m), displayUnitPrice: 0.50m);

        Assert.Equal([1.00m, 0.50m], bill.Lines.Select(item => item.Line.DisplayUnitPrice));
    }

    [Fact]
    public void Article_already_saved_creates_a_new_line_and_keeps_the_saved_one()
    {
        var saved = new List<PosTicketLine> { Saved("CAFE", CoffeeId, price: 1.00m, quantity: 3m) };
        var ticket = new PosTicket();
        var bill = new PosBill(saved, ticket);

        bill.Add(Article(CoffeeId, "CAFE", 1.00m));
        bill.Add(Article(CoffeeId, "CAFE", 1.00m));

        Assert.Equal(
            [(3m, true), (2m, false)],
            bill.Lines.Select(item => (item.Line.Quantity, item.IsSaved)));

        // «Finalizar pedido» saves and prints the ticket lines: only what is new
        Assert.Equal(2m, Assert.Single(ticket.Lines).Quantity);
    }

    [Fact]
    public void Vat_summary_has_one_entry_for_each_rate()
    {
        var bill = new PosBill([Saved("CAFE", price: 1.00m, quantity: 2m)], new PosTicket());
        bill.Add(Article(CoffeeId, "PAO", 1.06m, priceIncludesVat: true, vat: 6m));
        bill.Add(Article(Guid.NewGuid(), "AGUA", 1.23m, priceIncludesVat: true, vat: 23m));

        Assert.Equal([new PosBillVat(6m, 1.00m, 0.06m), new PosBillVat(23m, 3.00m, 0.69m)], bill.VatSummary);
        Assert.Equal(bill.Total, bill.VatSummary.Sum(rate => rate.Net + rate.Vat));
    }

    [Fact]
    public void Customer_discount_is_in_the_totals_and_not_in_the_lines()
    {
        var bill = new PosBill([Saved("CAFE", price: 10.00m, quantity: 2m)], new PosTicket(), customerDiscount: 10m);
        bill.Add(Article(CoffeeId, "PAO", 1.06m, priceIncludesVat: true, vat: 6m));

        Assert.Equal(1.06m, bill.Lines[1].Line.Total);
        Assert.Equal(PosBillTotal.Of(bill.Lines.Select(item => item.Line), 10m), bill.Total);
        Assert.Equal(new PosBillVat(6m, 0.90m, 0.05m), bill.VatSummary[0]);
        Assert.Equal(18.00m, bill.VatSummary[1].Net);
    }

    private static PosTicketLine Saved(string code, Guid? articleId = null, decimal price = 1.00m, decimal quantity = 1m)
        => PosTicketLine.FromStored(
            new PosStoredLine(articleId ?? Guid.NewGuid(), quantity, price, vatPercentage: 23m, code: code),
            article: null);

    private static PosArticle Article(Guid id, string code, decimal price, bool priceIncludesVat = false, decimal vat = 0m)
        => new(
            id,
            Guid.NewGuid(),
            code,
            code,
            code,
            null,
            favorite: false,
            catalogPrice: price,
            priceIncludesVat: priceIncludesVat,
            vatPercentage: vat,
            defaultQuantity: 1m,
            discount: 0m,
            vatRateId: Guid.NewGuid());
}
