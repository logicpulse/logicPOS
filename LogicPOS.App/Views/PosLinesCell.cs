using System.Globalization;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input.TextInput;
using LogicPOS.Core.FrontOffice;

namespace LogicPOS.App.Views;

/// <summary>
/// The cell being edited. Its text box is the same from opening to closing, so a refresh of the grid
/// does not lose what was typed.
/// </summary>
internal sealed class PosLinesCell
{
    private readonly string _original;

    public PosLinesCell(PosBillLine line, PosLineField field)
    {
        Line = line;
        Field = field;
        _original = TextOf(line.Line, field);
        Box = new TextBox { Classes = { "pos_lines_cell_box" }, Text = _original };
        TextInputOptions.SetContentType(Box, TextInputContentType.Number);
        Box.TextChanged += (_, _) => Box.Classes.Set("invalid", false);
    }

    public PosBillLine Line { get; set; }

    public PosLineField Field { get; }

    public TextBox Box { get; }

    /// <summary>The cell shows rounded values: without typing nothing is written back.</summary>
    public bool IsChanged => string.Equals(Box.Text?.Trim(), _original, StringComparison.Ordinal) == false;

    public static string TextOf(PosTicketLine line, PosLineField field)
        => field switch
        {
            PosLineField.Quantity => PosWindow.FormatQuantity(line.Quantity),
            PosLineField.Price => line.DisplayUnitPrice.ToString("0.00", CultureInfo.CurrentCulture),
            _ => line.Discount.ToString("0.##", CultureInfo.CurrentCulture)
        };
}
