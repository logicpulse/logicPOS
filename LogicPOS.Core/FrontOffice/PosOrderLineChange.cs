using LogicPOS.Domain.Entities.Finance.Calculations;

namespace LogicPOS.Core.FrontOffice;

/// <summary>Changes one line of a saved order through the order service.</summary>
public static class PosOrderLineChange
{
    private const string Failure = "Não foi possível alterar a ordem.";

    /// <summary>
    /// Returns the error to show, or null when the order has the new values. A bigger quantity goes to the order as
    /// another line with the difference, unless <paramref name="keepOneLine"/> asks for the line to be replaced.
    /// </summary>
    public static async Task<string?> ApplyAsync(
        IPosOrderService orders,
        Guid orderId,
        Guid? tableId,
        PosTicketLine line,
        decimal quantity,
        decimal netUnitPrice,
        decimal discount,
        bool keepOneLine = false)
    {
        // The order cannot change the price, the discount nor add to a line, so those replace the whole line
        var replaceLine = netUnitPrice != line.NetUnitPrice
            || discount != line.Discount
            || (keepOneLine && quantity > line.Quantity);
        var reduce = replaceLine ? line.Quantity : Math.Max(0m, line.Quantity - quantity);
        var add = replaceLine ? quantity : Math.Max(0m, quantity - line.Quantity);
        if (reduce > 0m)
        {
            var reduced = await orders.ReduceLineAsync(orderId, line.ArticleId, line.OrderNetUnitPrice, reduce, line.OrderLineId);
            if (reduced.Succeeded == false)
            {
                return reduced.Error ?? Failure;
            }
        }

        if (add <= 0m)
        {
            return null;
        }

        var unitPrice = netUnitPrice == line.NetUnitPrice
            ? line.DisplayUnitPrice
            : DocumentReopenedLinePrice.FromStoredNet(netUnitPrice, line.VatPercentage, line.PriceIncludesVat).UnitPrice;
        string? error;
        try
        {
            var saved = await orders.SaveAsync(orderId, [Stored(line, add, netUnitPrice, unitPrice, discount)], tableId);
            if (saved.Succeeded)
            {
                return null;
            }

            error = saved.Error;
        }
        catch (Exception exception)
        {
            error = exception.Message;
        }

        // The line already left the order: without this a refused change would lose it
        if (reduce > 0m)
        {
            await orders.SaveAsync(orderId, [Stored(line, reduce, line.NetUnitPrice, line.DisplayUnitPrice, line.Discount)], tableId);
        }

        return error ?? Failure;
    }

    private static PosStoredLine Stored(PosTicketLine line, decimal quantity, decimal netUnitPrice, decimal unitPrice, decimal discount)
        => new(
            line.ArticleId,
            quantity,
            netUnitPrice,
            unitPrice: unitPrice,
            priceWithVat: line.PriceIncludesVat,
            discount: discount);
}
