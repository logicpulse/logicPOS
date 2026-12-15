using System.Globalization;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Threading;
using LogicPOS.Core;
using LogicPOS.Core.FrontOffice;
using LogicPOS.Globalization;

namespace LogicPOS.App.Views;

/// <summary>
/// Lines screen of the front office: entry line, grid with the whole bill, total and footer.
/// It only shows the bill; <see cref="PosWindow"/> keeps the actions.
/// </summary>
public partial class PosLinesView : UserControl
{
    // Code, designation, quantity, price, discount, VAT, total
    private static readonly double[] ColumnWeights = [1.5, 4.2, 1.0, 1.1, 0.9, 0.9, 1.3];

    private readonly string _newLabel = PreferenceLabels.Text(ResourceNames.POS_LINES_LABEL_NEW, "Por gravar");
    private int _fontSize = 16;

    public PosLinesView()
    {
        InitializeComponent();
        var hint = PreferenceLabels.Text(ResourceNames.POS_LINES_ENTRY_HINT, "Código ou código de barras");
        EntryBox.Watermark = hint;
        AutomationProperties.SetName(EntryBox, hint);
        TotalLabel.Text = PreferenceLabels.Text(ResourceNames.GLOBAL_TOTAL_PRICE_TO_PAY, "Total a pagar");
        EmptyText.Text = PreferenceLabels.Text(ResourceNames.POS_LINES_EMPTY, "A conta não tem linhas. Leia ou escreva um código.");
        TouchFields.Attach(this);
    }

    /// <summary>Raised with the row index when the operator touches a line.</summary>
    public event Action<int>? LineSelected;

    public TextBox Entry => EntryBox;

    public void SetFontSize(int fontSize)
    {
        _fontSize = fontSize;
        HeaderGrid.Children.Clear();
        SetColumns(HeaderGrid);
        AddHeader(0, ResourceNames.GLOBAL_ARTICLE_CODE, "Código");
        AddHeader(1, ResourceNames.POS_TICKETLIST_LABEL_DESIGNATION, "Designação");
        AddHeader(2, ResourceNames.POS_TICKETLIST_LABEL_QUANTITY, "Qtd.");
        AddHeader(3, ResourceNames.POS_TICKETLIST_LABEL_PRICE, "Preço");
        AddHeader(4, ResourceNames.POS_LINES_LABEL_DISCOUNT, "Desc.");
        AddHeader(5, ResourceNames.POS_LINES_LABEL_VAT, "IVA");
        AddHeader(6, ResourceNames.POS_TICKETLIST_LABEL_TOTAL, "Total");
    }

    public void Show(PosBill bill, int selectedIndex, string table, string? customer)
    {
        var lines = bill.Lines;
        Rows.Children.Clear();
        Control? selectedRow = null;
        for (var index = 0; index < lines.Count; index++)
        {
            var row = CreateRow(lines[index], index, index == selectedIndex);
            Rows.Children.Add(row);
            if (index == selectedIndex)
            {
                selectedRow = row;
            }
        }

        EmptyText.IsVisible = lines.Count == 0;
        TableText.Text = table;
        TotalText.Text = MoneyFormat.Format(bill.Total);
        CustomerText.Text = Caption(
            ResourceNames.GLOBAL_CUSTOMER,
            "Cliente",
            customer ?? PreferenceLabels.Text(ResourceNames.GLOBAL_FINAL_CONSUMER, "Consumidor Final"));
        CountText.Text = Caption(ResourceNames.POS_LINES_LABEL_COUNT, "Linhas", lines.Count.ToString(CultureInfo.CurrentCulture));
        QuantityText.Text = Caption(ResourceNames.GLOBAL_QUANTITY, "Quantidade", PosWindow.FormatQuantity(bill.Quantity));

        // The new row only has a position after the next layout pass
        Dispatcher.UIThread.Post(() => selectedRow?.BringIntoView(), DispatcherPriority.Background);
    }

    private static string Caption(string key, string fallback, string value)
        => $"{PreferenceLabels.Text(key, fallback)}: {value}";

    private Border CreateRow(PosBillLine item, int index, bool selected)
    {
        var line = item.Line;
        var row = new Border { Classes = { "pos_ticket_row" } };
        row.Classes.Set("saved", item.IsSaved);
        row.Classes.Set("selected", selected);

        var columns = new Grid();
        SetColumns(columns);
        AddCell(columns, 0, line.Code);
        AddDesignation(columns, line.Designation, item.IsSaved);
        AddCell(columns, 2, PosWindow.FormatQuantity(line.Quantity));
        AddCell(columns, 3, line.DisplayUnitPrice.ToString("0.00", CultureInfo.CurrentCulture));
        AddCell(columns, 4, Percentage(line.Discount));
        AddCell(columns, 5, Percentage(line.VatPercentage));
        AddCell(columns, 6, line.Total.ToString("0.00", CultureInfo.CurrentCulture));
        row.Child = columns;
        row.PointerPressed += (_, args) =>
        {
            args.Handled = true;
            LineSelected?.Invoke(index);
        };
        return row;
    }

    private static string Percentage(decimal value) => value.ToString("0.##", CultureInfo.CurrentCulture) + "%";

    private static void SetColumns(Grid grid)
    {
        grid.ColumnDefinitions.Clear();
        foreach (var weight in ColumnWeights)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition(weight, GridUnitType.Star));
        }
    }

    private void AddHeader(int column, string key, string fallback)
    {
        var block = new TextBlock
        {
            Classes = { column > 1 ? "pos_ticket_header_right" : "pos_ticket_header" },
            Text = PreferenceLabels.Text(key, fallback),
            FontSize = _fontSize
        };
        Grid.SetColumn(block, column);
        HeaderGrid.Children.Add(block);
    }

    private void AddCell(Grid grid, int column, string text)
    {
        var block = new TextBlock
        {
            Classes = { column > 1 ? "pos_ticket_cell_right" : "pos_ticket_cell" },
            Text = text,
            FontSize = _fontSize
        };
        Grid.SetColumn(block, column);
        grid.Children.Add(block);
    }

    /// <summary>Lines not saved yet carry a label, so the difference does not depend on colour.</summary>
    private void AddDesignation(Grid grid, string designation, bool isSaved)
    {
        if (isSaved)
        {
            AddCell(grid, 1, designation);
            return;
        }

        var cell = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        AddCell(cell, 0, designation);
        var label = new Border
        {
            Classes = { "pos_lines_new" },
            Child = new TextBlock { Text = _newLabel }
        };
        Grid.SetColumn(label, 1);
        cell.Children.Add(label);
        Grid.SetColumn(cell, 1);
        grid.Children.Add(cell);
    }
}
