using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using LogicPOS.App.Hardware;
using LogicPOS.Core.FrontOffice;
using LogicPOS.Domain.Enums;
using LogicPOS.Globalization;

namespace LogicPOS.App.Views;

/// <summary>
/// Lines screen: places <see cref="PosLinesView"/> instead of the tiles and reuses the ticket actions.
/// The selected line decides between saved (<c>_orderListMode</c>) and new, so every action keeps its path.
/// </summary>
public partial class PosWindow
{
    private const int LinesPadColumns = 2;
    private const int LinesPadButtonMinWidth = 90;
    private const int LinesGap = 12;

    private IReadOnlyList<PosArticle>? _articleChoices;
    private int _articleChoiceIndex;
    private readonly ReaderBurst _readerBurst = new();
    private FrontOfficeScreen _screen = FrontOfficeScreen.Tiles;
    private PosLinesView? _linesView;

    private bool UsesLinesScreen => _screen == FrontOfficeScreen.Lines;

    private bool IsLinesEntryFocused => UsesLinesScreen && _linesView is { Entry.IsFocused: true };

    /// <summary>Splitting needs a saved order on screen with nothing left to save.</summary>
    private bool ShowsSavedOrderOnly => UsesLinesScreen ? _ticket.HasLines == false : _orderListMode;

    private int LinesSelectedIndex
        => _orderListMode
            ? _orderSelectedIndex
            : _ticket.HasLines ? _orderLines.Count + _ticket.SelectedIndex : -1;

    /// <summary>The phone chrome fits the lines only when the screen is really tall.</summary>
    private bool UsesPortraitChrome(UiViewport viewport)
        => OperatingSystem.IsAndroid()
            && viewport.PreferFrontOfficePortrait
            && (UsesLinesScreen == false || viewport.IsPortrait);

    /// <summary>The lines view stays in place, so a new layout keeps the cursor and what is being typed.</summary>
    private void ClearSurface()
    {
        if (UsesLinesScreen && _linesView is not null && Surface.Children.Contains(_linesView))
        {
            Surface.Children.RemoveAll(Surface.Children.Where(child => ReferenceEquals(child, _linesView) == false).ToList());
            return;
        }

        Surface.Children.Clear();
    }

    private void PlaceLinesScreen(PosLayout layout)
    {
        EnsureLinesView(desk: false);
        _linesView!.SetFontSize(layout.TicketFontSize);
        if (layout.ScreenHeight > layout.ScreenWidth)
        {
            PlaceLinesAbovePad(_linesView, layout);
        }
        else
        {
            PlaceLinesBesidePad(_linesView, layout);
        }

        RefreshTicket();
    }

    private void EnsureLinesView(bool desk)
    {
        if (_linesView is null)
        {
            _linesView = new PosLinesView(desk);
            _linesView.LineSelected += line => ConfirmCellThenRun(() => SelectBillLine(IndexOfBillLine(line)));
            _linesView.CellPressed += (line, field, touch) => ConfirmCellThenRun(() => BeginCellEdit(line, field, touch));
            _linesView.CustomerPressed += () => ConfirmCellThenRun(ShowCustomerChoices);
            AddHandler(PointerPressedEvent, OnPressOutsideCell, RoutingStrategies.Tunnel);
            AddHandler(PointerReleasedEvent, OnReleaseOutsideCell, RoutingStrategies.Bubble, handledEventsToo: true);
            WatchDialogsForLinesEntry();
        }
    }

    private void PlaceLinesBesidePad(PosLinesView view, PosLayout layout)
    {
        var top = layout.StatusBar1Y + layout.StatusBar1Height + LinesGap;
        Place(view, layout.StatusBar1X, top, layout.StatusBar1Width, Math.Max(0, layout.ToolbarY - top));

        var buttons = LinesPadButtons();
        var padTop = layout.LogoY + layout.LogoHeight + LinesGap;
        var rows = buttons.Length / LinesPadColumns;
        PlaceLinesPad(
            buttons,
            LinesPadColumns,
            layout.TicketPadX + PosLayout.Margin,
            padTop,
            layout.TicketButtonWidth * PosLayout.TicketColumns / LinesPadColumns,
            Math.Max(0, layout.ScreenHeight - PosLayout.Margin - padTop) / rows);
    }

    /// <summary>Tall screen: the grid takes the whole width and the buttons go between it and the toolbar.</summary>
    private void PlaceLinesAbovePad(PosLinesView view, PosLayout layout)
    {
        var buttons = LinesPadButtons();
        var width = layout.ScreenWidth - (PosLayout.Margin * 2);
        var columns = width / (buttons.Length / 2) >= LinesPadButtonMinWidth ? buttons.Length / 2 : buttons.Length / 4;
        // Room for the icon and a caption of two lines
        var rowHeight = Math.Max(layout.TicketButtonHeight, layout.TicketIconSize + 40);
        // The phone chrome has a floating toolbar, and no logo nor status bar
        var padBottom = layout.IsPortrait ? layout.ToolbarY - PosLayout.Margin : layout.ToolbarY;
        var padTop = padBottom - (rowHeight * (buttons.Length / columns));
        var top = layout.IsPortrait
            ? PosLayout.Margin
            : Math.Max(layout.StatusBar1Y + layout.StatusBar1Height, layout.LogoY + layout.LogoHeight) + LinesGap;
        Place(view, PosLayout.Margin, top, width, Math.Max(0, padTop - LinesGap - top));
        PlaceLinesPad(buttons, columns, PosLayout.Margin, padTop, width / columns, rowHeight);
    }

    private (string Text, string Icon, string Style, Action Click)[] LinesPadButtons()
        =>
        [
            ("Anterior", "icon_pos_ticketpad_prev.png", "pos_pad_button_grey", SelectPreviousLine),
            ("Próximo", "icon_pos_ticketpad_next.png", "pos_pad_button_grey", SelectNextLine),
            ("Aumentar", "icon_pos_ticketpad_increase.png", "pos_pad_button_grey", IncreaseSelected),
            ("Diminuir", "icon_pos_ticketpad_decrease.png", "pos_pad_button_grey", DecreaseSelected),
            ("Quantidade", "icon_pos_ticketpad_change_quantity.png", "pos_pad_button_grey", RequestQuantity),
            ("Preço", "icon_pos_ticketpad_change_price.png", "pos_pad_button_grey", RequestPrice),
            ("Desconto", "icon_pos_ticketpad_decrease.png", "pos_pad_button_grey", RequestDiscount),
            ("Peso", "icon_pos_ticketpad_weight.png", "pos_pad_button_grey", RequestWeight),
            ("Eliminar", "icon_pos_ticketpad_delete.png", "pos_pad_button_grey", RequestDeleteFromLines),
            ("Código de barras/Artigo", "icon_pos_ticketpad_barcode.png", "pos_pad_button_grey", RequestBarcode),
            ("Cartão", "icon_pos_ticketpad_card_entry.png", "pos_pad_button_grey", RequestCard),
            ("Reembolso de depósito", "icon_pos_ticketpad_payments.png", "pos_pad_button_grey", ShowVoltaRefund),
            ("Dividir", "icon_pos_ticketpad_split_payments.png", "pos_pad_button_grey", RequestSplit),
            (TablesPadLabel, "icon_pos_retail_view_orders.png", "pos_pad_button_green", ShowOrders),
            ("Finalizar pedido", "icon_pos_retail_ticketpad_finish_order.png", "pos_pad_button_green", () => FinishLinesOnce(SaveLinesAsync)),
            ("Pagamentos", "icon_pos_ticketpad_payments.png", "pos_pad_button_green", () => FinishLinesOnce(RequestPaymentsAsync))
        ];

    private void PlaceLinesPad(
        (string Text, string Icon, string Style, Action Click)[] buttons,
        int columns,
        int left,
        int top,
        int width,
        int height)
    {
        for (var index = 0; index < buttons.Length; index++)
        {
            var item = buttons[index];
            var button = CreatePadButton(item.Text, item.Icon, item.Style, () => ConfirmCellThenRun(item.Click), iconOnly: false, compact: false);
            Place(
                button,
                left + (index % columns * width),
                top + (index / columns * height),
                width,
                height,
                inset: 2);
        }
    }

    private void RefreshLines()
    {
        KeepCellLineSelected();

        // Loading the order turns the list mode on with nothing selected: unsaved lines stay in charge
        if (_orderListMode && _orderSelectedIndex < 0 && _ticket.HasLines)
        {
            _orderListMode = false;
        }

        var bill = new PosBill(_orderLines, _ticket);
        var selected = LinesSelectedIndex;
        ApplyFrontOfficeRules();
        _linesView?.Show(bill, selected, CurrentTableCaption(), _saleCustomer?.Name, CanEditCell, _cellEdit);
        _linesView?.SetCanChooseCustomer(_terminalOpen);
        RefreshLinesDesk();
        var shown = selected >= 0 && selected < bill.Lines.Count ? bill.Lines[selected].Line : null;
        CustomerDisplay.Show(shown, bill.Total, shown is null);
        FocusLinesEntry();
    }

    private void SelectBillLine(int index)
    {
        if (index < 0)
        {
            return;
        }

        _orderListMode = index < _orderLines.Count;
        if (_orderListMode)
        {
            _orderSelectedIndex = index;
        }
        else
        {
            _ticket.Select(index - _orderLines.Count);
        }

        RefreshTicket();
    }

    private void MoveLinesSelection(int step)
    {
        var count = _orderLines.Count + _ticket.Lines.Count;
        if (count > 0)
        {
            SelectBillLine(Math.Clamp(LinesSelectedIndex + step, 0, count - 1));
        }
    }

    private void FocusLinesEntry()
        => Dispatcher.UIThread.Post(
            () =>
            {
                // A window opened on top, such as the payment, keeps the cursor
                var covered = TopLevel.GetTopLevel(this) is Window { OwnedWindows.Count: > 0 };
                // Taking the focus from a button while it is pressed would lose the click
                if (UsesLinesScreen && covered == false && _buttonHeld == false && CanCaptureScanner())
                {
                    (_cellEdit?.Box ?? _linesView?.Entry)?.Focus();
                }
            },
            DispatcherPriority.Input);

    private bool IsLinesDialogOpen() => LinesDialogs().Any(dialog => dialog.IsVisible);

    private Panel[] LinesDialogs()
        =>
        [
            ListOverlay, OrdersOverlay, VoltaOverlay, SessionOverlay, DocumentsMenuOverlay, QuitOverlay,
            DocumentsOverlay, ReceiptOverlay, EntityOverlay, StockOverlay, NewDocumentOverlay, ReportsOverlay,
            TicketOverlay, StartupOverlay, FirstSaleTipOverlay, PdfOverlay
        ];

    private void WatchDialogsForLinesEntry()
    {
        foreach (var dialog in LinesDialogs())
        {
            dialog.PropertyChanged += (_, args) =>
            {
                if (args.Property == IsVisibleProperty && args.NewValue is false)
                {
                    if (ReferenceEquals(dialog, ListOverlay))
                    {
                        _articleChoices = null;
                        _customerChoices = null;
                    }

                    FocusLinesEntry();
                    // After what the dialog still has to do, which may open another one
                    Dispatcher.UIThread.Post(AddHeldArticles, DispatcherPriority.Input);
                }
                else if (args.Property == IsVisibleProperty && ReferenceEquals(dialog, ListOverlay))
                {
                    TakeCursorFromEntry(dialog);
                }
            };
        }
    }

    /// <summary>
    /// With the cursor in the entry line the keys also reach the text box, so a reading is told
    /// from typing by its speed. Readers without an Enter suffix end on the scanner timer.
    /// </summary>
    private void OnLinesEntryKeyDown(KeyEventArgs e)
    {
        if (e.Key is Key.Enter or Key.Return)
        {
            e.Handled = true;
            if (_readerBurst.IsReader && _scanner.TryHandleKey(e.Key, e.KeyModifiers, out _))
            {
                return;
            }

            var text = _linesView?.Entry.Text?.Trim();
            ClearLinesEntry();
            if (string.IsNullOrEmpty(text) == false)
            {
                SubmitLinesEntry(text);
            }

            return;
        }

        if (_scanner.TryHandleKey(e.Key, e.KeyModifiers, out var handled) && handled)
        {
            _readerBurst.Press(TimeSpan.FromMilliseconds(Environment.TickCount64));
        }
        else if (e.Key == Key.Delete && UsesLinesWindow && string.IsNullOrEmpty(_linesView?.Entry.Text))
        {
            e.Handled = true;
            PressButton(_padButtons["Eliminar"]);
        }
        else if (e.Key is Key.Back or Key.Delete)
        {
            _scanner.Reset();
            _readerBurst.Reset();
        }
        else if (e.Key is Key.Up or Key.Down)
        {
            e.Handled = true;
            MoveLinesSelection(e.Key == Key.Up ? -1 : 1);
        }
    }

    /// <summary>
    /// Text typed in the entry line: an exact code or barcode first, then the name.
    /// A reading never comes here, so a code that is not found never opens a list.
    /// </summary>
    private void SubmitLinesEntry(string text)
    {
        if (ClosedDayCommandGate.Allows(ClosedDayCommand.NewSale, _dayOpen) == false || _terminalOpen == false)
        {
            ShowQuestion(TicketPrompt.Notice, "Sessão", "Abra o dia e a sessão antes de registar artigos.", question: false, confirmText: "Ok", showCancel: false);
            return;
        }

        var result = PosArticleSearch.Find(_catalog, text);
        switch (result.Kind)
        {
            case PosArticleSearchKind.Single:
                AddArticle(result.Articles[0]);
                break;
            case PosArticleSearchKind.Many:
                ShowArticleChoices(result.Articles);
                break;
            default:
                ShowQuestion(TicketPrompt.Notice, "Aviso", "Artigo não encontrado", question: false, confirmText: "Ok", showCancel: false);
                break;
        }
    }

    private void ShowArticleChoices(IReadOnlyList<PosArticle> articles)
    {
        RestoreListChrome();
        ListTitle.Text = PreferenceLabels.Text(ResourceNames.GLOBAL_ARTICLES, "Artigos");
        ListTitleIcon.IsVisible = false;
        ListDismissText.Text = "Fechar";
        _articleChoices = articles;
        _articleChoiceIndex = 0;
        RenderArticleChoices();
        ListOverlay.IsVisible = true;
        FitHostedOverlays();
    }

    private void RenderArticleChoices()
    {
        ListHost.Children.Clear();
        if (_articleChoices is null)
        {
            return;
        }

        for (var index = 0; index < _articleChoices.Count; index++)
        {
            var article = _articleChoices[index];
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("110,*,90") };
            row.Children.Add(new TextBlock { Text = article.Code, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center, TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis });
            var designation = new TextBlock { Text = article.Designation, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center, TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis };
            Grid.SetColumn(designation, 1);
            row.Children.Add(designation);
            var price = new TextBlock
            {
                Text = article.RequiresPriceEntry ? "-" : article.CatalogPrice.ToString("0.00"),
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
            };
            Grid.SetColumn(price, 2);
            row.Children.Add(price);

            var button = CreateChoiceRow(row, index == _articleChoiceIndex);
            var chosen = article;
            button.Click += (_, _) => ChooseArticle(chosen);
            ListHost.Children.Add(button);
        }
    }

    private static Button CreateChoiceRow(Grid row, bool selected)
    {
        var button = new Button { Classes = { "pos_list_item" }, Content = row, Focusable = false, HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Stretch };
        if (selected)
        {
            button.Classes.Add("pos_list_on");
            // Same green as the existing .pos_list_on style, set directly because the button template ignores it
            button.Background = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse("#9bbe1d"));
            button.FontWeight = Avalonia.Media.FontWeight.SemiBold;
        }

        return button;
    }

    private void ChooseArticle(PosArticle article)
    {
        _articleChoices = null;
        ListOverlay.IsVisible = false;
        AddArticle(article);
    }

    /// <summary>Arrows, Enter and Escape while the result list is open.</summary>
    private bool HandleArticleChoiceKey(KeyEventArgs e)
    {
        if (_articleChoices is not { Count: > 0 } choices || ListOverlay.IsVisible == false)
        {
            return false;
        }

        switch (e.Key)
        {
            case Key.Down or Key.Up:
                _articleChoiceIndex = Math.Clamp(_articleChoiceIndex + (e.Key == Key.Down ? 1 : -1), 0, choices.Count - 1);
                RenderArticleChoices();
                (ListHost.Children[_articleChoiceIndex] as Control)?.BringIntoView();
                break;
            case Key.Enter or Key.Return when _readerBurst.IsReader && _scanner.TryHandleKey(e.Key, e.KeyModifiers, out _):
                // A reading made with the list open is not a choice: AcceptsReading closed the list
                break;
            case Key.Enter or Key.Return:
                ChooseArticle(choices[_articleChoiceIndex]);
                break;
            case Key.Escape:
                ListOverlay.IsVisible = false;
                break;
            default:
                if (_scanner.TryHandleKey(e.Key, e.KeyModifiers, out var handled) == false || handled == false)
                {
                    return false;
                }

                _readerBurst.Press(TimeSpan.FromMilliseconds(Environment.TickCount64));
                break;
        }

        e.Handled = true;
        return true;
    }

    private void ClearLinesEntry()
    {
        _scanner.Reset();
        _readerBurst.Reset();
        _linesView?.Entry.Clear();
    }
}
