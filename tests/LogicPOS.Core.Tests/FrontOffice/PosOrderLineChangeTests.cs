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

    private static Task<string?> ChangeAsync(IPosOrderService orders, decimal quantity, decimal price, decimal discount)
    {
        var line = PosTicketLine.FromStored(new PosStoredLine(CoffeeId, 2m, 1.00m, discount: 0m), article: null);
        return PosOrderLineChange.ApplyAsync(orders, OrderId, tableId: null, line, quantity, price, discount);
    }

    private static (IPosOrderService Orders, List<string> Calls) Orders(bool failFirstSave = false)
    {
        var orders = DispatchProxy.Create<IPosOrderService, OrdersProxy>();
        var proxy = (OrdersProxy)(object)orders;
        proxy.FailNextSave = failFirstSave;
        return (orders, proxy.Calls);
    }

    public class OrdersProxy : DispatchProxy
    {
        public List<string> Calls { get; } = [];

        public bool FailNextSave { get; set; }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            switch (targetMethod?.Name)
            {
                case nameof(IPosOrderService.ReduceLineAsync):
                    Calls.Add(FormattableString.Invariant($"reduce {args![3]:0.##} x {args[2]:0.00}"));
                    return Task.FromResult(PosDocumentResult.Ok(string.Empty));
                case nameof(IPosOrderService.SaveAsync):
                    var line = ((IReadOnlyList<PosStoredLine>)args![1]!).Single();
                    Calls.Add(FormattableString.Invariant($"save {line.Quantity:0.##} x {line.NetUnitPrice:0.00} -{line.Discount:0.##}%"));
                    var failed = FailNextSave;
                    FailNextSave = false;
                    return Task.FromResult(failed ? PosDocumentResult.Fail("recusado") : PosDocumentResult.Ok(string.Empty));
                default:
                    throw new NotSupportedException(targetMethod?.Name);
            }
        }
    }
}
