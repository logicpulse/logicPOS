using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using LogicPOS.App.Hardware;
using LogicPOS.Core.FrontOffice;
using LogicPOS.Domain.Enums;

namespace LogicPOS.App.Views;

/// <summary>
/// Lines screen: places <see cref="PosLinesView"/> instead of the tiles and reuses the ticket actions.
/// The selected line decides between saved (<c>_orderListMode</c>) and new, so every action keeps its path.
/// </summary>
public partial class PosWindow
{
    private const int LinesPadColumns = 2;
    private const int LinesPadRows = 8;
    private const int LinesGap = 12;

    private readonly ReaderBurst _readerBurst = new();
    private FrontOfficeScreen _screen = FrontOfficeScreen.Tiles;
    private PosLinesView? _linesView;

    /// <summary>The phone portrait layout has no lines version yet and keeps the tiles.</summary>
    private bool UsesLinesScreen => _screen == FrontOfficeScreen.Lines && _layout.IsPortrait == false;

    private bool IsLinesEntryFocused => UsesLinesScreen && _linesView is { Entry.IsFocused: true };

    /// <summary>Splitting needs a saved order on screen with nothing left to save.</summary>
    private bool ShowsSavedOrderOnly => UsesLinesScreen ? _ticket.HasLines == false : _orderListMode;

    private int LinesSelectedIndex
        => _orderListMode
            ? _orderSelectedIndex
            : _ticket.HasLines ? _orderLines.Count + _ticket.SelectedIndex : -1;

    private void PlaceLinesScreen(PosLayout layout)
    {
        if (_linesView is null)
        {
            _linesView = new PosLinesView();
            _linesView.LineSelected += SelectBillLine;
            WatchDialogsForLinesEntry();
        }

        var top = layout.StatusBar1Y + layout.StatusBar1Height + LinesGap;
        _linesView.SetFontSize(layout.TicketFontSize);
        Place(_linesView, layout.StatusBar1X, top, layout.StatusBar1Width, Math.Max(0, layout.ToolbarY - top));
        PlaceLinesPad(layout);
        RefreshTicket();
    }

    private void PlaceLinesPad(PosLayout layout)
    {
        var buttons = new (string Text, string Icon, string Style, Action Click)[]
        {
            ("Anterior", "icon_pos_ticketpad_prev.png", "pos_pad_button_grey", SelectPreviousLine),
            ("Próximo", "icon_pos_ticketpad_next.png", "pos_pad_button_grey", SelectNextLine),
            ("Aumentar", "icon_pos_ticketpad_increase.png", "pos_pad_button_grey", IncreaseSelected),
            ("Diminuir", "icon_pos_ticketpad_decrease.png", "pos_pad_button_grey", DecreaseSelected),
            ("Quantidade", "icon_pos_ticketpad_change_quantity.png", "pos_pad_button_grey", RequestQuantity),
            ("Preço", "icon_pos_ticketpad_change_price.png", "pos_pad_button_grey", RequestPrice),
            ("Desconto", "icon_pos_ticketpad_decrease.png", "pos_pad_button_grey", RequestDiscount),
            ("Peso", "icon_pos_ticketpad_weight.png", "pos_pad_button_grey", RequestWeight),
            ("Eliminar", "icon_pos_ticketpad_delete.png", "pos_pad_button_grey", RequestDeleteTicket),
            ("Código de barras/Artigo", "icon_pos_ticketpad_barcode.png", "pos_pad_button_grey", RequestBarcode),
            ("Cartão", "icon_pos_ticketpad_card_entry.png", "pos_pad_button_grey", RequestCard),
            ("Reembolso de depósito", "icon_pos_ticketpad_payments.png", "pos_pad_button_grey", ShowVoltaRefund),
            ("Dividir", "icon_pos_ticketpad_split_payments.png", "pos_pad_button_grey", RequestSplit),
            (TablesPadLabel, "icon_pos_retail_view_orders.png", "pos_pad_button_green", ShowOrders),
            ("Finalizar pedido", "icon_pos_retail_ticketpad_finish_order.png", "pos_pad_button_green", FinishTicket),
            ("Pagamentos", "icon_pos_ticketpad_payments.png", "pos_pad_button_green", RequestPayments)
        };

        // On a tall window the toolbar runs under this column; otherwise the column goes down to the edge
        var left = layout.TicketPadX + PosLayout.Margin;
        var top = layout.LogoY + layout.LogoHeight + LinesGap;
        var toolbarRight = layout.ToolbarX + layout.ToolbarWidth;
        var bottom = toolbarRight > left ? layout.ToolbarY : layout.ScreenHeight - PosLayout.Margin;
        var width = layout.TicketButtonWidth * PosLayout.TicketColumns / LinesPadColumns;
        var height = Math.Max(0, bottom - top) / LinesPadRows;
        for (var index = 0; index < buttons.Length; index++)
        {
            var item = buttons[index];
            var button = CreatePadButton(item.Text, item.Icon, item.Style, item.Click, iconOnly: false, compact: false);
            Place(
                button,
                left + (index % LinesPadColumns * width),
                top + (index / LinesPadColumns * height),
                width,
                height,
                inset: 2);
        }
    }

    private void RefreshLines()
    {
        // Loading the order turns the list mode on with nothing selected: unsaved lines stay in charge
        if (_orderListMode && _orderSelectedIndex < 0 && _ticket.HasLines)
        {
            _orderListMode = false;
        }

        var bill = new PosBill(_orderLines, _ticket);
        var selected = LinesSelectedIndex;
        _linesView?.Show(bill, selected, CurrentTableCaption(), _saleCustomer?.Name);
        ApplyFrontOfficeRules();
        var shown = selected >= 0 && selected < bill.Lines.Count ? bill.Lines[selected].Line : null;
        CustomerDisplay.Show(shown, bill.Total, shown is null);
        FocusLinesEntry();
    }

    private void SelectBillLine(int index)
    {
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
                if (UsesLinesScreen && covered == false && CanCaptureScanner())
                {
                    _linesView?.Entry.Focus();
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
                    FocusLinesEntry();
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
                OnScannerCaptured(this, new ScannerCapturedEventArgs { Code = text, Device = ScannerDevice.BarCodeReader });
            }

            return;
        }

        if (_scanner.TryHandleKey(e.Key, e.KeyModifiers, out var handled) && handled)
        {
            _readerBurst.Press(TimeSpan.FromMilliseconds(Environment.TickCount64));
        }
        else if (e.Key is Key.Back or Key.Delete)
        {
            _scanner.Reset();
            _readerBurst.Reset();
        }
    }

    private void ClearLinesEntry()
    {
        _scanner.Reset();
        _readerBurst.Reset();
        _linesView?.Entry.Clear();
    }
}
