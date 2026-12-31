using LogicPOS.Domain.Entities.Finance.Calculations;

namespace LogicPOS.Core.FrontOffice;

/// <summary>
/// The amount to pay for some lines. It adds them as the document does, rounding only the total, so the screen,
/// the payment and the document never differ by a cent.
/// </summary>
public static class PosBillTotal
{
    public static decimal Of(IEnumerable<PosTicketLine> lines, decimal documentDiscount = 0m)
        => lines.Sum(line => line.Totals(documentDiscount).TotalFinal).Round();
}
