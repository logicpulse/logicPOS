using Avalonia.Data;
using LogicPOS.Core;

namespace LogicPOS.App.Views;

/// <summary>
/// Read-only stock grid columns. TwoWay DateTime formats re-parse with the active culture:
/// <c>dd/MM/yyyy</c> vs en-US swaps day and month (02/12 &lt;-&gt; 12/02) and the binding
/// writes the new value back until the stack overflows. OneWay keeps the display format
/// and does not touch the stored instant or the default period.
/// </summary>
public static class StockGridColumnBinding
{
    public static Binding Create(string path)
        => new(path)
        {
            Mode = BindingMode.OneWay,
            StringFormat = Format(path)
        };

    public static string? Format(string path)
        => path is "Quantity" or "Price" or "TotalStock" or "MinimumStock" or "PurchasePrice"
            ? "{0:N3}"
            : path is "Date" or "PurchaseDate"
                ? "{0:" + UiDateTimeFormat.ShortDatePattern() + "}"
                : path == "UpdatedAt"
                    ? "{0:" + UiDateTimeFormat.ShortDatePattern() + " HH:mm}"
                    : null;
}
