using System.Globalization;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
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
    /// <summary>Below this width the customer takes its own row in the footer.</summary>
    private const double NarrowFooterWidth = 500;

    private readonly string _newLabel = PreferenceLabels.Text(ResourceNames.POS_LINES_LABEL_NEW, "Por gravar");
    private int _fontSize = 16;
    private IReadOnlyList<PosLineColumn> _columns = PosLinesColumns.All;
    private bool _editingDiscount;
    private readonly bool _desk;
    private readonly ArticleThumbs _thumbs = new();
    private bool _showingDocumentType;

    public PosLinesView()
        : this(desk: false)
    {
    }

    /// <param name="desk">For a window worked with keyboard and mouse, instead of a touch screen.</param>
    public PosLinesView(bool desk)
    {
        _desk = desk;
        InitializeComponent();
        var hint = PreferenceLabels.Text(ResourceNames.POS_LINES_ENTRY_HINT, "Código ou código de barras");
        EntryBox.Watermark = hint;
        AutomationProperties.SetName(EntryBox, hint);
        TotalLabel.Text = PreferenceLabels.Text(ResourceNames.GLOBAL_TOTAL_PRICE_TO_PAY, "Total a pagar");
        EmptyText.Text = PreferenceLabels.Text(ResourceNames.POS_LINES_EMPTY, "A conta não tem linhas. Leia ou escreva um código.");
        TouchFields.Attach(this);
        CustomerButton.Click += (_, _) => CustomerPressed?.Invoke();
        HeaderGrid.SizeChanged += (_, _) =>
        {
            FitColumns();
            Footer.Classes.Set("narrow", HeaderGrid.Bounds.Width < NarrowFooterWidth);
        };
        if (desk)
        {
            UseDeskLayout();
        }
    }

    /// <summary>Raised when the operator presses the customer in the footer.</summary>
    public event Action? CustomerPressed;

    /// <summary>Raised when the operator touches a line.</summary>
    public event Action<PosBillLine>? LineSelected;

    /// <summary>Raised when the operator opens a cell that can be changed; the last value tells a touch.</summary>
    public event Action<PosBillLine, PosLineField, bool>? CellPressed;

    /// <summary>Raised when the operator presses an article offered below the entry line.</summary>
    public event Action<PosArticle>? SuggestionPressed;

    public TextBox Entry => EntryBox;

    /// <summary>Articles offered below the entry line while the operator types. An empty list hides them.</summary>
    public void ShowSuggestions(IReadOnlyList<PosArticle> articles, int selectedIndex)
    {
        SuggestionRows.Children.Clear();
        foreach (var article in articles)
        {
            SuggestionRows.Children.Add(CreateSuggestion(article));
        }

        Suggestions.IsVisible = articles.Count > 0;
        SelectSuggestion(selectedIndex);
        if (_desk && articles.Count > 0)
        {
            // The list only has a height after the next layout pass
            Dispatcher.UIThread.Post(() => DeskEntry.BringIntoView(), DispatcherPriority.Background);
        }
    }

    public void SelectSuggestion(int index)
    {
        for (var position = 0; position < SuggestionRows.Children.Count; position++)
        {
            SuggestionRows.Children[position].Classes.Set("selected", position == index);
        }

        if (index >= 0 && index < SuggestionRows.Children.Count)
        {
            SuggestionRows.Children[index].BringIntoView();
        }
    }

    /// <summary>Same row as in the new document: image, code over designation, and here the price too.</summary>
    private Button CreateSuggestion(PosArticle article)
    {
        var text = new StackPanel
        {
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            Children =
            {
                new TextBlock { Classes = { "bo_suggest_code" }, Text = article.Code },
                new TextBlock { Classes = { "bo_suggest_meta" }, Text = article.Designation, TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis }
            }
        };
        Grid.SetColumn(text, 1);
        var price = new TextBlock
        {
            Classes = { "bo_suggest_code" },
            Text = article.RequiresPriceEntry ? "-" : article.CatalogPrice.ToString("0.00", CultureInfo.CurrentCulture),
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
        };
        Grid.SetColumn(price, 2);
        var row = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
            ColumnSpacing = 10,
            Children = { _thumbs.Create(article.Id), text, price }
        };

        var button = new Button { Classes = { "bo_suggest_row" }, Content = row, Focusable = false };
        AutomationProperties.SetName(button, $"{article.Code}, {article.Designation}");
        button.Click += (_, _) => SuggestionPressed?.Invoke(article);
        return button;
    }

    public void SetCanChooseCustomer(bool allowed) => CustomerButton.IsEnabled = allowed;

    public void SetCustomerKey(string? key)
    {
        CustomerKey.Text = key;
        CustomerKey.IsVisible = key is not null;
    }

    public void SetFontSize(int fontSize)
    {
        _fontSize = fontSize;
        HeaderGrid.Children.Clear();
        AddHeader(0, ResourceNames.GLOBAL_ARTICLE_CODE, "Código");
        AddHeader(1, ResourceNames.POS_TICKETLIST_LABEL_DESIGNATION, "Designação");
        AddHeader(2, ResourceNames.POS_TICKETLIST_LABEL_QUANTITY, "Qtd.");
        AddHeader(3, ResourceNames.POS_TICKETLIST_LABEL_PRICE, "Preço");
        AddHeader(4, ResourceNames.POS_LINES_LABEL_DISCOUNT, "Desc.", _desk ? " %" : string.Empty);
        AddHeader(5, ResourceNames.POS_LINES_LABEL_VAT, "IVA", _desk ? " %" : string.Empty);
        AddHeader(6, ResourceNames.POS_TICKETLIST_LABEL_TOTAL, "Total");
        SetColumns(HeaderGrid);
    }

    internal void Show(
        PosBill bill,
        int selectedIndex,
        string table,
        string? customer,
        Func<PosLineField, bool> canEdit,
        PosLinesCell? editing)
    {
        var lines = bill.Lines;
        var selectionStart = editing?.Box.SelectionStart ?? 0;
        var selectionEnd = editing?.Box.SelectionEnd ?? 0;
        if (editing?.Box.Parent is Panel previous)
        {
            previous.Children.Remove(editing.Box);
        }

        Rows.Children.Clear();
        _editingDiscount = editing?.Field == PosLineField.Discount;
        FitColumns();
        Control? selectedRow = null;
        for (var index = 0; index < lines.Count; index++)
        {
            var selected = index == selectedIndex;
            var row = CreateRow(lines[index], index + 1, selected, canEdit, selected ? editing : null);
            Rows.Children.Add(row);
            if (index == selectedIndex)
            {
                selectedRow = row;
            }
        }

        if (editing is not null)
        {
            editing.Box.Focus();
            editing.Box.SelectionStart = selectionStart;
            editing.Box.SelectionEnd = selectionEnd;
        }

        EmptyText.IsVisible = lines.Count == 0 && _desk == false;
        TableText.Text = table;
        TotalText.Text = MoneyFormat.Format(bill.Total);
        CustomerText.Text = Caption(
            ResourceNames.GLOBAL_CUSTOMER,
            "Cliente",
            customer ?? PreferenceLabels.Text(ResourceNames.GLOBAL_FINAL_CONSUMER, "Consumidor Final"));
        // Without it the total would not match the lines above and nothing would say why
        var discount = bill.CustomerDiscount > 0m
            ? Caption(ResourceNames.GLOBAL_DOCUMENTFINANCE_DISCOUNT_CUSTOMER, "Desconto Cliente", Percentage(bill.CustomerDiscount))
            : null;
        DeskDiscountText.Text = discount;
        DeskDiscountText.IsVisible = discount is not null;
        if (_desk == false && discount is not null)
        {
            CustomerText.Text += "  |  " + discount;
        }

        CountText.Text = Caption(ResourceNames.POS_LINES_LABEL_COUNT, "Linhas", lines.Count.ToString(CultureInfo.CurrentCulture));
        QuantityText.Text = Caption(ResourceNames.GLOBAL_QUANTITY, "Quantidade", PosWindow.FormatQuantity(bill.Quantity));
        if (_desk)
        {
            ShowDeskSummary(bill);
        }

        // With the last line selected the operator goes on writing in the entry line below it
        var target = _desk && (selectedRow is null || selectedIndex == lines.Count - 1) ? DeskEntry : selectedRow;
        // The new row only has a position after the next layout pass
        Dispatcher.UIThread.Post(() => target?.BringIntoView(), DispatcherPriority.Background);
    }

    /// <summary>The document type was picked in the header.</summary>
    public event Action<string>? DocumentTypePicked;

    public event Action? DocumentTypesClosed;

    public void ShowHeader(string fiscalNumber, IReadOnlyList<PosDocumentTypeOption> documentTypes, string documentType, string tableLabel)
    {
        DeskFiscalNumberText.Text = fiscalNumber;
        _showingDocumentType = true;
        if (DeskDocumentBox.ItemsSource is not IReadOnlyList<PosDocumentTypeOption> shown || shown.SequenceEqual(documentTypes) == false)
        {
            DeskDocumentBox.ItemsSource = documentTypes;
        }

        DeskDocumentBox.SelectedItem = documentTypes.FirstOrDefault(item => item.Acronym == documentType);
        DeskDocumentBox.IsEnabled = documentTypes.Count > 1;
        _showingDocumentType = false;
        DeskTableLabel.Text = tableLabel;
        DeskDateText.Text = UiDateTimeFormat.FormatShortDate(DateTime.Now);
    }

    /// <summary>The entry line goes inside the grid, below the last line, and the total to the bottom.</summary>
    private void UseDeskLayout()
    {
        Frame.Classes.Add("desk");
        GridCard.Classes.Add("pos_desk_grid");
        TotalBar.IsVisible = EntryBar.IsVisible = Footer.IsVisible = false;
        DeskHeader.IsVisible = DeskFooter.IsVisible = DeskEntry.IsVisible = true;
        EntryBar.Child = null;
        EntryStack.Margin = new Avalonia.Thickness(32, 0, 0, 0);
        DeskEntry.Child = EntryStack;
        HeaderGrid.Margin = new Avalonia.Thickness(36, 0, 8, 0);
        DeskCustomerLabel.Text = PreferenceLabels.Text(ResourceNames.GLOBAL_CUSTOMER, "Cliente");
        DeskFiscalNumberLabel.Text = PreferenceLabels.Text(ResourceNames.GLOBAL_FISCAL_NUMBER, "NIF");
        DeskDocumentLabel.Text = PreferenceLabels.Text(ResourceNames.WINDOW_TITLE_DIALOG_DOCUMENT_FINANCE_PAGE1, "Documento");
        DeskDateLabel.Text = PreferenceLabels.Text(ResourceNames.GLOBAL_DATE, "Data");
        DeskTotalLabel.Text = PreferenceLabels.Text(ResourceNames.POS_LINES_LABEL_TOTAL_WITH_VAT, "Total com IVA");
        AutomationProperties.SetName(DeskDocumentBox, DeskDocumentLabel.Text);
        DeskDocumentBox.DisplayMemberBinding = new Avalonia.Data.Binding(nameof(PosDocumentTypeOption.Designation));
        DeskDocumentBox.SelectionChanged += (_, _) =>
        {
            if (_showingDocumentType == false && DeskDocumentBox.SelectedItem is PosDocumentTypeOption picked)
            {
                DocumentTypePicked?.Invoke(picked.Acronym);
            }
        };
        DeskDocumentBox.DropDownClosed += (_, _) => DocumentTypesClosed?.Invoke();
        DeskCustomerField.PointerReleased += (_, _) =>
        {
            if (CustomerButton.IsEnabled)
            {
                CustomerPressed?.Invoke();
            }
        };
    }

    private void ShowDeskSummary(PosBill bill)
    {
        DeskTableText.Text = TableText.Text;
        DeskCustomerText.Text = CustomerText.Text?[(CustomerText.Text.IndexOf(':') + 2)..];
        DeskCountText.Text = CountText.Text;
        DeskQuantityText.Text = QuantityText.Text;
        DeskTotalText.Text = TotalText.Text;

        DeskVat.Children.Clear();
        DeskVat.RowDefinitions.Clear();
        AddVatRow(
            "head",
            PreferenceLabels.Text(ResourceNames.GLOBAL_VAT_RATE, "Taxa"),
            PreferenceLabels.Text(ResourceNames.POS_LINES_LABEL_TAX_BASE, "Base"),
            PreferenceLabels.Text(ResourceNames.POS_LINES_LABEL_VAT, "IVA"));
        foreach (var rate in bill.VatSummary)
        {
            AddVatRow(string.Empty, Percentage(rate.Percentage), MoneyFormat.Format(rate.Net), MoneyFormat.Format(rate.Vat));
        }
    }

    private void AddVatRow(string style, params string[] texts)
    {
        DeskVat.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        for (var column = 0; column < texts.Length; column++)
        {
            var block = new TextBlock
            {
                Text = texts[column],
                Margin = new Avalonia.Thickness(0, 0, 0, 3),
                HorizontalAlignment = column == 0 ? Avalonia.Layout.HorizontalAlignment.Left : Avalonia.Layout.HorizontalAlignment.Right
            };
            block.Classes.Set("head", style.Length > 0);
            Grid.SetRow(block, DeskVat.RowDefinitions.Count - 1);
            Grid.SetColumn(block, column);
            DeskVat.Children.Add(block);
        }
    }

    private static string Caption(string key, string fallback, string value)
        => $"{PreferenceLabels.Text(key, fallback)}: {value}";

    private Border CreateRow(PosBillLine item, int number, bool selected, Func<PosLineField, bool> canEdit, PosLinesCell? editing)
    {
        var line = item.Line;
        var row = new Border { Classes = { "pos_ticket_row" } };
        row.Classes.Set("desk", _desk);
        row.Classes.Set("saved", item.IsSaved);
        row.Classes.Set("selected", selected);

        var columns = new Grid();
        AddCell(columns, 0, line.Code);
        AddDesignation(columns, line, item.IsSaved);
        AddEditableCell(columns, 2, item, PosLineField.Quantity, string.Empty, selected && canEdit(PosLineField.Quantity), editing);
        AddEditableCell(columns, 3, item, PosLineField.Price, string.Empty, selected && canEdit(PosLineField.Price), editing);
        AddEditableCell(columns, 4, item, PosLineField.Discount, _desk ? string.Empty : "%", selected && canEdit(PosLineField.Discount), editing);
        AddCell(columns, 5, _desk ? line.VatPercentage.ToString("0.##", CultureInfo.CurrentCulture) : Percentage(line.VatPercentage));
        AddCell(columns, 6, line.Total.ToString("0.00", CultureInfo.CurrentCulture));
        SetColumns(columns);
        row.Child = _desk
            ? new DockPanel { Margin = new Avalonia.Thickness(0, 0, 8, 0), Children = { new TextBlock { Classes = { "pos_desk_row_number" }, Text = number.ToString(CultureInfo.CurrentCulture) }, columns } }
            : columns;
        row.PointerPressed += (_, args) =>
        {
            args.Handled = true;
            LineSelected?.Invoke(item);
        };
        return row;
    }

    private static string Percentage(decimal value) => value.ToString("0.##", CultureInfo.CurrentCulture) + "%";

    /// <summary>Hides in place the columns that do not fit, so an open cell keeps its box and cursor.</summary>
    private void FitColumns()
    {
        var width = HeaderGrid.Bounds.Width;
        if (width <= 0)
        {
            return;
        }

        var columns = PosLinesColumns.Visible(width, _fontSize, _editingDiscount);
        if (columns.SequenceEqual(_columns))
        {
            return;
        }

        _columns = columns;
        SetColumns(HeaderGrid);
        foreach (var row in Rows.Children.OfType<Border>())
        {
            SetColumns(row.Child as Grid ?? ((DockPanel)row.Child!).Children.OfType<Grid>().Single());
        }
    }

    private void SetColumns(Grid grid)
    {
        grid.ColumnDefinitions.Clear();
        foreach (var column in PosLinesColumns.All)
        {
            var weight = _columns.Contains(column) ? PosLinesColumns.Weight(column) : 0;
            grid.ColumnDefinitions.Add(new ColumnDefinition(weight, GridUnitType.Star));
        }

        foreach (var cell in grid.Children)
        {
            cell.IsVisible = _columns.Contains((PosLineColumn)Grid.GetColumn(cell));
        }
    }

    private void AddHeader(int column, string key, string fallback, string suffix = "")
    {
        var block = new TextBlock
        {
            Classes = { column > 1 ? "pos_ticket_header_right" : "pos_ticket_header" },
            Text = PreferenceLabels.Text(key, fallback) + suffix,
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

    /// <summary>
    /// Any line opens its cell with a press. On the selected line the cells that can be changed show a frame
    /// and take the keyboard focus, and Enter or F2 opens them.
    /// </summary>
    private void AddEditableCell(
        Grid grid,
        int column,
        PosBillLine item,
        PosLineField field,
        string suffix,
        bool available,
        PosLinesCell? editing)
    {
        var cell = new Panel();
        Grid.SetColumn(cell, column);
        grid.Children.Add(cell);
        var name = $"{((TextBlock)HeaderGrid.Children[column]).Text}, {item.Line.Designation}";
        if (editing?.Field == field)
        {
            editing.Box.FontSize = _fontSize;
            AutomationProperties.SetName(editing.Box, name);
            cell.Children.Add(editing.Box);
            return;
        }

        var frame = new Border { Classes = { "pos_lines_cell" }, Focusable = available };
        frame.Classes.Set("available", available);
        AutomationProperties.SetName(frame, name);
        var text = new TextBlock
        {
            Classes = { "pos_ticket_cell_right" },
            Text = PosLinesCell.TextOf(item.Line, field) + suffix,
            FontSize = _fontSize
        };
        frame.Child = text;
        frame.PointerPressed += (_, args) =>
        {
            args.Handled = true;
            CellPressed?.Invoke(item, field, args.Pointer.Type == PointerType.Touch);
        };
        frame.KeyDown += (_, args) =>
        {
            if (args.Key is Key.Enter or Key.Return or Key.F2)
            {
                args.Handled = true;
                CellPressed?.Invoke(item, field, false);
            }
        };
        cell.Children.Add(frame);
    }

    /// <summary>Lines not saved yet carry a label, so the difference does not depend on colour.</summary>
    private void AddDesignation(Grid grid, PosTicketLine line, bool isSaved)
    {
        if (isSaved && _desk == false)
        {
            AddCell(grid, 1, line.Designation);
            return;
        }

        var cell = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        if (_desk)
        {
            var thumb = _thumbs.Create(line.ArticleId);
            thumb.Classes.Add("pos_lines_thumb");
            cell.Children.Add(thumb);
        }

        AddCell(cell, 1, line.Designation);
        if (isSaved == false)
        {
            var label = new Border
            {
                Classes = { "pos_lines_new" },
                Child = new TextBlock { Text = _newLabel }
            };
            Grid.SetColumn(label, 2);
            cell.Children.Add(label);
        }

        Grid.SetColumn(cell, 1);
        grid.Children.Add(cell);
    }
}
