namespace LogicPOS.Core.FrontOffice;

/// <summary>A line of the bill and whether it is already saved in the open order.</summary>
public sealed record PosBillLine(PosTicketLine Line, bool IsSaved);

/// <summary>The whole bill: the lines saved in the open order followed by the ticket lines not saved yet.</summary>
public sealed class PosBill
{
    private readonly IReadOnlyList<PosTicketLine> _savedLines;
    private readonly PosTicket _ticket;

    public PosBill(IReadOnlyList<PosTicketLine> savedLines, PosTicket ticket)
    {
        _savedLines = savedLines;
        _ticket = ticket;
    }

    public IReadOnlyList<PosBillLine> Lines =>
        _savedLines.Select(line => new PosBillLine(line, IsSaved: true))
            .Concat(_ticket.Lines.Select(line => new PosBillLine(line, IsSaved: false)))
            .ToList();

    public decimal Total => _savedLines.Sum(line => line.Total) + _ticket.Total;

    public decimal Quantity => _savedLines.Sum(line => line.Quantity) + _ticket.Lines.Sum(line => line.Quantity);

    /// <summary>Adds to the unsaved line with the same article and price, or creates one. Saved lines never change.</summary>
    public void Add(PosArticle article, decimal? displayUnitPrice = null) => _ticket.Add(article, displayUnitPrice);
}
