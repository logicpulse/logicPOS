namespace LogicPOS.Core.FrontOffice;

/// <summary>What the operator can change in a line of the bill.</summary>
public enum PosLineField
{
    Quantity,
    Price,
    Discount
}

/// <summary>Reading and limits of a line value, shared by the ticket dialogs and the cells of the lines screen.</summary>
public static class PosLineEdit
{
    /// <summary>True when the value takes the line out of the saved order, which is what the delete action does.</summary>
    public static bool DeletesLine(PosLineField field, decimal value, bool isSaved)
        => isSaved && field == PosLineField.Quantity && value <= 0m;

    /// <summary>Zero removes a saved line; a line not saved yet needs a quantity.</summary>
    public static bool TryRead(PosLineField field, string? text, bool isSaved, out decimal value)
    {
        switch (field)
        {
            case PosLineField.Quantity:
                return QuantityFormat.TryParse(text, out value) && (isSaved ? value >= 0m : value > 0m);
            case PosLineField.Price:
                return MoneyFormat.TryParse(text, out value) && value > 0m;
            default:
                return QuantityFormat.TryParse(text, out value) && value is >= 0m and <= 100m;
        }
    }
}
