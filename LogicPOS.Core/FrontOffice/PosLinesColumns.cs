namespace LogicPOS.Core.FrontOffice;

public enum PosLineColumn
{
    Code,
    Designation,
    Quantity,
    Price,
    Discount,
    Vat,
    Total
}

/// <summary>Columns of the lines grid: their share of the width and which ones fit in it.</summary>
public static class PosLinesColumns
{
    /// <summary>Width, in text heights, of one unit of weight: below it a quantity or a price is cut.</summary>
    private const double MinimumUnit = 3.9;

    public static IReadOnlyList<PosLineColumn> All { get; } = Enum.GetValues<PosLineColumn>();

    public static double Weight(PosLineColumn column) => column switch
    {
        PosLineColumn.Code => 1.5,
        PosLineColumn.Designation => 4.2,
        PosLineColumn.Price => 1.1,
        PosLineColumn.Discount or PosLineColumn.Vat => 0.9,
        PosLineColumn.Total => 1.3,
        _ => 1.0
    };

    /// <summary>
    /// VAT is the first to go and the discount the second; the others never go. A discount being changed
    /// keeps its column, so the operator does not lose it when the window gets narrower.
    /// </summary>
    public static IReadOnlyList<PosLineColumn> Visible(double width, double fontSize, bool editingDiscount = false)
    {
        var columns = All.ToList();
        foreach (var column in new[] { PosLineColumn.Vat, PosLineColumn.Discount })
        {
            if (width >= columns.Sum(Weight) * MinimumUnit * fontSize)
            {
                break;
            }

            if (column != PosLineColumn.Discount || editingDiscount == false)
            {
                columns.Remove(column);
            }
        }

        return columns;
    }
}
