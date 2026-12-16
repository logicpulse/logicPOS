using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using LogicPOS.App.Hardware;
using LogicPOS.Core.FrontOffice;
using LogicPOS.Globalization;

namespace LogicPOS.App.Views;

/// <summary>
/// Editing in the cells of the lines screen. Leaving the cell in any way confirms it once, and whatever
/// the operator pressed waits for the result. Only Escape gives the edit up.
/// </summary>
public partial class PosWindow
{
    private readonly TextBeforeReading _cellBeforeReading = new();
    private PosLinesCell? _cellEdit;
    private Task<bool>? _cellCommit;
    private Task<bool>? _pressCommit;
    private bool _orderReloading;
    private bool _buttonHeld;

    private int IndexOfBillLine(PosBillLine line) => new PosBill(_orderLines, _ticket).IndexOf(line);

    /// <summary>A cell opens exactly when the button that does the same is available.</summary>
    private bool CanEditCell(PosLineField field)
        => _padButtons.TryGetValue(
            field switch
            {
                PosLineField.Quantity => "Quantidade",
                PosLineField.Price => "Preço",
                _ => "Desconto"
            },
            out var button) && button.IsEnabled;

    private void BeginCellEdit(PosBillLine line, PosLineField field, bool touch)
    {
        if (line.IsSaved && (_orderEditBusy || _orderReloading))
        {
            return;
        }

        var index = IndexOfBillLine(line);
        if (index < 0 && line.IsSaved && SelectedOrderLine?.ArticleId == line.Line.ArticleId)
        {
            // The press confirmed another cell of this line, which the order has now with other values
            index = LinesSelectedIndex;
        }

        SelectBillLine(index);
        if (index < 0 || CanEditCell(field) == false)
        {
            return;
        }

        _scanner.Reset();
        _readerBurst.Reset();
        _cellBeforeReading.Reset();
        _cellEdit = new PosLinesCell(new PosBill(_orderLines, _ticket).Lines[index], field);
        RefreshTicket();
        _cellEdit?.Box.SelectAll();
        if (touch && OperatingSystem.IsWindows())
        {
            TouchKeyboard.Show(numeric: true);
        }
    }

    /// <summary>A refresh with a cell open, such as after a reading, keeps its line selected.</summary>
    private void KeepCellLineSelected()
    {
        if (_cellEdit is null)
        {
            return;
        }

        var index = IndexOfBillLine(_cellEdit.Line);
        if (index < 0)
        {
            _cellEdit = null;
            return;
        }

        _orderListMode = _cellEdit.Line.IsSaved;
        if (_orderListMode)
        {
            _orderSelectedIndex = index;
            _cellEdit.Line = new PosBillLine(_orderLines[index], IsSaved: true);
        }
        else
        {
            _ticket.Select(index - _orderLines.Count);
        }
    }

    private bool HandleCellKey(KeyEventArgs e)
    {
        _pressCommit = null;
        _buttonHeld = false;
        if (UsesLinesScreen == false || _cellEdit is not { Box.IsFocused: true } cell || IsLinesDialogOpen())
        {
            return false;
        }

        switch (e.Key)
        {
            case Key.Enter or Key.Return:
                e.Handled = true;
                if (_readerBurst.IsReader == false || _scanner.TryHandleKey(e.Key, e.KeyModifiers, out _) == false)
                {
                    _ = CommitCellAsync();
                }

                break;
            case Key.Tab:
                // A reader may end with Tab: its timer delivers the code
                e.Handled = true;
                if (_readerBurst.IsReader == false)
                {
                    _ = CommitCellAsync();
                }

                break;
            case Key.Escape:
                e.Handled = true;
                _scanner.Reset();
                _readerBurst.Reset();
                _cellEdit = null;
                RefreshTicket();
                break;
            case Key.Back or Key.Delete or Key.Left or Key.Right or Key.Home or Key.End:
                _scanner.Reset();
                _readerBurst.Reset();
                _cellBeforeReading.Reset();
                break;
            default:
                var now = TimeSpan.FromMilliseconds(Environment.TickCount64);
                if (_cellBeforeReading.Press(now, cell.Box.Text ?? string.Empty, _readerBurst.IsReader))
                {
                    _scanner.Reset();
                }

                if (_scanner.TryHandleKey(e.Key, e.KeyModifiers, out var handled) && handled)
                {
                    _readerBurst.Press(now);
                }

                break;
        }

        return true;
    }

    /// <summary>
    /// Decides whether captured keys are a reading, and takes them out of where the cursor was.
    /// </summary>
    private bool AcceptsReading(bool fromKeys)
    {
        var choosing = _articleChoices is not null && ListOverlay.IsVisible;
        if (choosing == false && _cellEdit is null && IsLinesEntryFocused == false)
        {
            return true;
        }

        // Someone typing paused: the text stays where it is until Enter
        if (fromKeys && _readerBurst.IsReader == false)
        {
            return false;
        }

        if (choosing)
        {
            ListOverlay.IsVisible = false;
        }

        if (_cellEdit is null)
        {
            ClearLinesEntry();
        }
        else if (fromKeys)
        {
            UndoReadingInCell(_cellEdit);
        }

        return true;
    }

    private void OnScannerDiscarded(object? sender, EventArgs e)
    {
        if (_cellEdit is not null && _readerBurst.IsReader)
        {
            UndoReadingInCell(_cellEdit);
        }

        _readerBurst.Reset();
    }

    private void UndoReadingInCell(PosLinesCell cell)
    {
        _readerBurst.Reset();
        cell.Box.Text = _cellBeforeReading.Text;
        _cellBeforeReading.Reset();
        if (cell.IsChanged)
        {
            cell.Box.CaretIndex = cell.Box.Text?.Length ?? 0;
        }
        else
        {
            cell.Box.SelectAll();
        }
    }

    private void OnPressOutsideCell(object? sender, PointerPressedEventArgs e)
    {
        _pressCommit = null;
        _buttonHeld = false;
        if (UsesLinesScreen == false
            || IsLinesDialogOpen()
            || e.Source is not Visual source
            || this.IsVisualAncestorOf(source) == false
            || (_cellEdit is { } cell && (ReferenceEquals(cell.Box, source) || cell.Box.IsVisualAncestorOf(source))))
        {
            return;
        }

        if (_cellEdit is not null)
        {
            _buttonHeld = source.FindAncestorOfType<Button>(includeSelf: true) is not null;
            _pressCommit = CommitCellAsync();
        }
    }

    private void OnReleaseOutsideCell(object? sender, PointerReleasedEventArgs e)
    {
        if (_buttonHeld)
        {
            _buttonHeld = false;
            FocusLinesEntry();
        }
    }

    /// <summary>Runs what the operator pressed after the open cell is confirmed, and not at all if it was refused.</summary>
    private async void ConfirmCellThenRun(Action action)
    {
        var commit = _pressCommit;
        _pressCommit = null;
        if (UsesLinesScreen && (commit is not null || _cellEdit is not null || _cellCommit is { IsCompleted: false }))
        {
            if (await (commit ?? CommitCellAsync()) == false)
            {
                return;
            }
        }

        action();
    }

    /// <summary>True when the bill has what the cell showed. A second call while it saves waits for the same result.</summary>
    private Task<bool> CommitCellAsync()
    {
        if (_cellCommit is { IsCompleted: false })
        {
            return _cellCommit;
        }

        return _cellCommit = ConfirmCellAsync();
    }

    private async Task<bool> ConfirmCellAsync()
    {
        if (_cellEdit is not { } cell)
        {
            return true;
        }

        if (_readerBurst.IsReader)
        {
            // Left in the middle of a reading: the scanner still delivers the code
            cell.Box.Text = _cellBeforeReading.Text;
        }
        else
        {
            _scanner.Reset();
            _readerBurst.Reset();
        }

        if (cell.IsChanged == false)
        {
            _cellEdit = null;
            RefreshTicket();
            return true;
        }

        if (PosLineEdit.TryRead(cell.Field, cell.Box.Text, cell.Line.IsSaved, out var value) == false)
        {
            cell.Box.Classes.Set("invalid", true);
            cell.Box.SelectAll();
            FocusLinesEntry();
            return false;
        }

        // Closed before saving, so nothing can confirm the same edit again
        _cellEdit = null;
        try
        {
            SelectBillLine(IndexOfBillLine(cell.Line));
            return await ApplyLineEditAsync(cell.Line.IsSaved ? cell.Line.Line : null, cell.Field, value);
        }
        catch (Exception exception)
        {
            RefreshTicket();
            ShowQuestion(TicketPrompt.Notice, "Ordens", exception.Message, question: false, confirmText: "Ok", showCancel: false);
            return false;
        }
    }

    /// <summary>The delete action with the cursor in the reason, so it can be written right away.</summary>
    private void RequestDeleteFromLines()
    {
        RequestDeleteTicket();

        // After the focus that the dialog gives to its default button
        Dispatcher.UIThread.Post(
            () =>
            {
                if (_prompt == TicketPrompt.DeleteOrderLine)
                {
                    TicketBarcode.Focus();
                }
            },
            DispatcherPriority.Input);
    }

    private void RequestDeleteNewLine()
        => ShowQuestion(
            TicketPrompt.DeleteNewLine,
            PreferenceLabels.Text(ResourceNames.WINDOW_TITLE_DIALOG_DELETE_RECORD, "Eliminar Registo"),
            PreferenceLabels.Text(ResourceNames.DIALOG_MESSAGE_DELETE_RECORD, "Confirma que deseja eliminar o registo selecionado?"),
            question: true,
            confirmText: "Sim",
            showCancel: true);

    /// <summary>Only the selected line leaves the bill. The other new lines stay, with the next one selected.</summary>
    private void DeleteNewLine()
    {
        _ticket.RemoveIndexes([_ticket.SelectedIndex]);
        _orderListMode = _ticket.HasLines == false;
        RefreshTicket();
    }

    /// <summary>Used by the ticket dialogs and by the cells. Without a saved line it changes the selected new one.</summary>
    private async Task<bool> ApplyLineEditAsync(PosTicketLine? saved, PosLineField field, decimal value)
    {
        if (saved is not null)
        {
            if (UsesLinesScreen && PosLineEdit.DeletesLine(field, value, isSaved: true))
            {
                // Same permission and reason as the delete button; the line stays until the operator confirms
                if (ReferenceEquals(SelectedOrderLine, saved))
                {
                    RequestDeleteFromLines();
                }

                return false;
            }

            return field switch
            {
                PosLineField.Quantity => await ChangeOrderLineAsync(saved, value, saved.NetUnitPrice),
                PosLineField.Price => await ChangeOrderLineAsync(
                    saved,
                    saved.Quantity,
                    PosTicketLine.ToNetUnitPrice(value, saved.VatPercentage, saved.PriceIncludesVat)),
                _ => await ChangeOrderLineAsync(saved, saved.Quantity, saved.NetUnitPrice, value)
            };
        }

        switch (field)
        {
            case PosLineField.Quantity:
                _ticket.SetSelectedQuantity(value);
                break;
            case PosLineField.Price:
                _ticket.SetSelectedDisplayPrice(value);
                break;
            default:
                _ticket.SetSelectedDiscount(value);
                break;
        }

        RefreshTicket();
        return true;
    }

    /// <summary>A changed price or discount moves the line inside the order: the selection goes with it.</summary>
    private void SelectChangedOrderLine(PosTicketLine line, decimal quantity, decimal netUnitPrice, decimal discount, bool changed)
    {
        if (UsesLinesScreen == false)
        {
            return;
        }

        var expected = line;
        if (changed)
        {
            expected = line.WithQuantity(quantity);
            expected.NetUnitPrice = netUnitPrice;
            expected.Discount = discount;
        }

        SelectBillLine(IndexOfBillLine(new PosBillLine(expected, IsSaved: true)));
    }
}
