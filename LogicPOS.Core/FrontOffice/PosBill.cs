using LogicPOS.Domain.Entities.Finance.Calculations;

namespace LogicPOS.Core.FrontOffice;

/// <summary>A line of the bill and whether it is already saved in the open order.</summary>
public sealed record PosBillLine(PosTicketLine Line, bool IsSaved);

/// <summary>Net value and VAT of the lines of one rate.</summary>
public sealed record PosBillVat(decimal Percentage, decimal Net, decimal Vat);

/// <summary>The whole bill: the lines saved in the open order followed by the ticket lines not saved yet.</summary>
public sealed class PosBill
{
    private readonly IReadOnlyList<PosTicketLine> _savedLines;
    private readonly PosTicket _ticket;

    /// <param name="customerDiscount">Taken from the totals, as the document does. The lines keep their own value.</param>
    public PosBill(IReadOnlyList<PosTicketLine> savedLines, PosTicket ticket, decimal customerDiscount = 0m)
    {
        _savedLines = savedLines;
        _ticket = ticket;
        CustomerDiscount = customerDiscount;
    }

    public decimal CustomerDiscount { get; }

    public IReadOnlyList<PosBillLine> Lines =>
        _savedLines.Select(line => new PosBillLine(line, IsSaved: true))
            .Concat(_ticket.Lines.Select(line => new PosBillLine(line, IsSaved: false)))
            .ToList();

    public decimal Total => PosBillTotal.Of(_savedLines.Concat(_ticket.Lines), CustomerDiscount);

    /// <summary>One entry for each rate, from the lowest.</summary>
    public IReadOnlyList<PosBillVat> VatSummary =>
        _savedLines.Concat(_ticket.Lines)
            .GroupBy(line => line.VatPercentage, line => line.Totals(CustomerDiscount))
            .OrderBy(rate => rate.Key)
            .Select(rate => new PosBillVat(rate.Key, rate.Sum(line => line.TotalNet).Round(), rate.Sum(line => line.TotalTax).Round()))
            .ToList();

    public decimal Quantity => _savedLines.Sum(line => line.Quantity) + _ticket.Lines.Sum(line => line.Quantity);

    /// <summary>
    /// Where the line is now, or -1. Saved lines are read again after each change of the order, so without the
    /// same object the line is the one with the same id. A line that was replaced in the order has another id and
    /// is the last one with the same values, or at least the same article, price and discount.
    /// </summary>
    public int IndexOf(PosBillLine target)
    {
        var lines = Lines;
        var index = Find(line => ReferenceEquals(line, target.Line));
        if (index < 0 && target.IsSaved)
        {
            var id = target.Line.OrderLineId;
            index = id is null ? -1 : Find(line => line.OrderLineId == id);
            index = index < 0 ? Find(line => IsSame(line) && line.Quantity == target.Line.Quantity, last: id is not null) : index;
            index = index < 0 ? Find(IsSame, last: id is not null) : index;
        }

        return index;

        int Find(Func<PosTicketLine, bool> matches, bool last = false)
        {
            for (var step = 0; step < lines.Count; step++)
            {
                var position = last ? lines.Count - 1 - step : step;
                if (lines[position].IsSaved == target.IsSaved && matches(lines[position].Line))
                {
                    return position;
                }
            }

            return -1;
        }

        bool IsSame(PosTicketLine line)
            => line.ArticleId == target.Line.ArticleId
                && decimal.Round(line.NetUnitPrice, 4) == decimal.Round(target.Line.NetUnitPrice, 4)
                && line.Discount == target.Line.Discount;
    }

    /// <summary>Adds to the unsaved line with the same article and price, or creates one. Saved lines never change.</summary>
    public void Add(PosArticle article, decimal? displayUnitPrice = null) => _ticket.Add(article, displayUnitPrice);
}
