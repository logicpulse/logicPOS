using System.Reflection;
using LogicPOS.Core.FrontOffice;

namespace LogicPOS.Core.Tests.FrontOffice;

public sealed class PosOrderLineChangeTests
{
    private static readonly Guid CoffeeId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid OrderId = Guid.Parse("22222222-2222-2222-2222-222222222222");

    [Fact]
    public async Task A_bigger_quantity_only_adds_the_difference()
    {
        var (orders, calls) = Orders();

        Assert.Null(await ChangeAsync(orders, quantity: 5m, price: 1.00m, discount: 0m));

        Assert.Equal(["save 3 x 1.00 -0%"], calls);
    }

    [Fact]
    public async Task A_bigger_quantity_kept_in_one_line_replaces_it()
    {
        var (orders, calls) = Orders();

        Assert.Null(await ChangeAsync(orders, quantity: 5m, price: 1.00m, discount: 0m, keepOneLine: true));

        Assert.Equal(["reduce 2 x 1.00", "save 5 x 1.00 -0%"], calls);
    }

    [Fact]
    public async Task A_bigger_quantity_refused_gives_the_previous_line_back()
    {
        var (orders, calls) = Orders(failFirstSave: true);

        Assert.Equal("recusado", await ChangeAsync(orders, quantity: 5m, price: 1.00m, discount: 0m, keepOneLine: true));

        Assert.Equal(["reduce 2 x 1.00", "save 5 x 1.00 -0%", "save 2 x 1.00 -0%"], calls);
    }

    [Fact]
    public async Task A_save_that_breaks_gives_the_previous_line_back()
    {
        var (orders, calls) = Orders(failFirstSave: true, throws: true);

        Assert.Equal("partiu", await ChangeAsync(orders, quantity: 5m, price: 1.00m, discount: 0m, keepOneLine: true));

        Assert.Equal(["reduce 2 x 1.00", "save 5 x 1.00 -0%", "save 2 x 1.00 -0%"], calls);
    }

    [Fact]
    public async Task Only_the_chosen_line_is_reduced_at_the_price_the_order_has()
    {
        var (orders, calls) = Orders();
        var lineId = Guid.NewGuid();
        var article = new PosArticle(
            CoffeeId, Guid.NewGuid(), "Café", "Café", "CAFE", null, false, 1.23m,
            priceIncludesVat: true, vatPercentage: 6m, defaultQuantity: 1, discount: 0m, vatRateId: Guid.NewGuid());
        var line = PosTicketLine.FromStored(new PosStoredLine(CoffeeId, 2m, 1.00m, vatPercentage: 23m, orderLineId: lineId), article);

        Assert.Null(await PosOrderLineChange.ApplyAsync(orders, OrderId, tableId: null, line, 1m, line.NetUnitPrice, 0m));

        Assert.Equal(["reduce 1 x 1.00"], calls);
        Assert.Equal(lineId, ((OrdersProxy)(object)orders).ReducedLine);
    }

    [Fact]
    public async Task A_new_discount_replaces_the_line_once()
    {
        var (orders, calls) = Orders();

        Assert.Null(await ChangeAsync(orders, quantity: 2m, price: 1.00m, discount: 10m));

        Assert.Equal(["reduce 2 x 1.00", "save 2 x 1.00 -10%"], calls);
    }

    [Fact]
    public async Task When_the_new_line_is_refused_the_order_gets_the_previous_line_back()
    {
        var (orders, calls) = Orders(failFirstSave: true);

        var error = await ChangeAsync(orders, quantity: 2m, price: 3.00m, discount: 0m);

        Assert.Equal("recusado", error);
        Assert.Equal(["reduce 2 x 1.00", "save 2 x 3.00 -0%", "save 2 x 1.00 -0%"], calls);
    }

    private static Task<string?> ChangeAsync(IPosOrderService orders, decimal quantity, decimal price, decimal discount, bool keepOneLine = false)
    {
        var line = PosTicketLine.FromStored(new PosStoredLine(CoffeeId, 2m, 1.00m, discount: 0m), article: null);
        return PosOrderLineChange.ApplyAsync(orders, OrderId, tableId: null, line, quantity, price, discount, keepOneLine);
    }

    private static (IPosOrderService Orders, List<string> Calls) Orders(bool failFirstSave = false, bool throws = false)
    {
        var orders = DispatchProxy.Create<IPosOrderService, OrdersProxy>();
        var proxy = (OrdersProxy)(object)orders;
        proxy.FailNextSave = failFirstSave;
        proxy.Throws = throws;
        return (orders, proxy.Calls);
    }

    public class OrdersProxy : DispatchProxy
    {
        public List<string> Calls { get; } = [];

        public bool FailNextSave { get; set; }

        public bool Throws { get; set; }

        public Guid? ReducedLine { get; private set; }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            switch (targetMethod?.Name)
            {
                case nameof(IPosOrderService.ReduceLineAsync):
                    ReducedLine = (Guid?)args![4];
                    Calls.Add(FormattableString.Invariant($"reduce {args[3]:0.##} x {args[2]:0.00}"));
                    return Task.FromResult(PosDocumentResult.Ok(string.Empty));
                case nameof(IPosOrderService.SaveAsync):
                    var line = ((IReadOnlyList<PosStoredLine>)args![1]!).Single();
                    Calls.Add(FormattableString.Invariant($"save {line.Quantity:0.##} x {line.NetUnitPrice:0.00} -{line.Discount:0.##}%"));
                    var failed = FailNextSave;
                    FailNextSave = false;
                    if (failed && Throws)
                    {
                        throw new InvalidOperationException("partiu");
                    }

                    return Task.FromResult(failed ? PosDocumentResult.Fail("recusado") : PosDocumentResult.Ok(string.Empty));
                default:
                    throw new NotSupportedException(targetMethod?.Name);
            }
        }
    }
}
