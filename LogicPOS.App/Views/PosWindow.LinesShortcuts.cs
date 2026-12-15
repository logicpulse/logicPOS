using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Threading;
using LogicPOS.App.Hardware;
using LogicPOS.Core;
using LogicPOS.Core.BackOffice;
using LogicPOS.Core.FrontOffice;
using Microsoft.Extensions.DependencyInjection;

namespace LogicPOS.App.Views;

/// <summary>Shortcut keys of the lines screen. Each one presses its button, so it does what the button would do.</summary>
public partial class PosWindow
{
    /// <summary>Longer than the keyboard waits before it starts to repeat a key held down.</summary>
    private static readonly TimeSpan ShortcutRepeatWithin = TimeSpan.FromSeconds(1.1);

    private PosShortcuts _shortcuts = PosShortcuts.Parse(null);
    private Key _shortcutKey;
    private TimeSpan _shortcutAt;
    private bool _finishingLines;
    private readonly KeypadTyping _keypadTyping = new();

    /// <summary>Read once, like the screen: a change in the settings applies the next time the front office opens.</summary>
    private async Task LoadShortcutsAsync(IServiceProvider services)
    {
        _shortcuts = PosShortcuts.Parse(null);
        if (UsesLinesScreen == false)
        {
            return;
        }

        try
        {
            _shortcuts = PosShortcuts.Parse(await Task.Run(() =>
                services.GetRequiredService<IBackOfficeListingService>().GetPreferenceValueAsync(PosShortcuts.PreferenceToken)));
        }
        catch (Exception exception)
        {
            AppLogging.Warning(exception, "[PosWindow] Failed to load the shortcuts, using the default keys");
        }
    }

    private Button? ShortcutButton(PosShortcutAction action) => action switch
    {
        PosShortcutAction.Quantity => _padButtons.GetValueOrDefault("Quantidade"),
        PosShortcutAction.Price => _padButtons.GetValueOrDefault("Preço"),
        PosShortcutAction.Discount => _padButtons.GetValueOrDefault("Desconto"),
        PosShortcutAction.Customer => _linesView?.CustomerButton,
        PosShortcutAction.Orders => _padButtons.GetValueOrDefault(TablesPadLabel),
        PosShortcutAction.Drawer => _toolbarButtons.GetValueOrDefault("Gaveta"),
        _ => _padButtons.GetValueOrDefault("Pagamentos")
    };

    private void ShowShortcutKeys()
    {
        foreach (var action in Enum.GetValues<PosShortcutAction>())
        {
            var key = _shortcuts.KeyOf(action);
            if (ShortcutButton(action) is not { } button)
            {
                continue;
            }

            if (action == PosShortcutAction.Customer)
            {
                _linesView?.SetCustomerKey(key);
            }
            else if (key is not null && button.Content is Control content)
            {
                button.Content = null;
                button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                button.VerticalContentAlignment = VerticalAlignment.Stretch;
                content.HorizontalAlignment = HorizontalAlignment.Center;
                content.VerticalAlignment = VerticalAlignment.Center;
                button.Content = new Panel
                {
                    Children = { content, new TextBlock { Classes = { "pos_button_key" }, Text = key } }
                };
            }

            AutomationProperties.SetAcceleratorKey(button, key ?? string.Empty);
        }
    }

    private bool HandleShortcutKey(KeyEventArgs e)
    {
        if (UsesLinesScreen == false
            || e.KeyModifiers != KeyModifiers.None
            || _shortcuts.ActionOf(e.Key.ToString()) is not { } action
            || IsVisible == false
            || _backOffice is { IsVisible: true }
            || IsLinesDialogOpen()
            || TopLevel.GetTopLevel(this) is Window { OwnedWindows.Count: > 0 })
        {
            return false;
        }

        e.Handled = true;
        var now = TimeSpan.FromMilliseconds(Environment.TickCount64);
        var held = _shortcutKey == e.Key && now - _shortcutAt < ShortcutRepeatWithin;
        _shortcutKey = e.Key;
        _shortcutAt = now;
        // In the middle of a reading the key comes from the reader, and while saving the bill is about to change
        if (held
            || (_scanner.IsReading && _readerBurst.IsReader)
            || _finishingLines
            || _cellCommit is { IsCompleted: false }
            || ShortcutButton(action) is not { IsEffectivelyEnabled: true, IsEffectivelyVisible: true } button)
        {
            return true;
        }

        _pressCommit = null;
        _buttonHeld = false;
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        return true;
    }

    /// <summary>On the lines screen the numbers of the keyboard work the keypad dialogs that the shortcuts open.</summary>
    private void HandleKeypadKey(KeyEventArgs e)
    {
        var pricing = PricePad.IsVisible;
        if (UsesLinesScreen == false
            || (pricing == false && (TicketKeypad.IsVisible && _quantityPad is { IsVisible: true }) == false))
        {
            return;
        }

        var now = TimeSpan.FromMilliseconds(Environment.TickCount64);
        if (e.Key is Key.Enter or Key.Return)
        {
            e.Handled = _keypadTyping.EndsReading(now);
            return;
        }

        if (e.Key == Key.Back)
        {
            e.Handled = true;
            _keypadTyping.Reset();
            if (pricing)
            {
                OnPriceClearClick(null, new RoutedEventArgs());
            }
            else
            {
                RemoveKeypadDigit();
            }

            return;
        }

        if (e.KeyModifiers is not (KeyModifiers.None or KeyModifiers.Shift) || KeypadTyping.CaptionOf(e.KeySymbol) is not { } caption)
        {
            return;
        }

        e.Handled = true;
        var shown = (pricing ? PriceEntry.Text : _keypadValue?.Text) ?? string.Empty;
        if (_keypadTyping.IsReading(now, shown))
        {
            ShowKeypadText(pricing, _keypadTyping.TextBeforeReading);
        }
        else if (pricing)
        {
            AppendPriceKey(caption);
        }
        else
        {
            AppendKey(caption);
        }
    }

    private void ShowKeypadText(bool pricing, string text)
    {
        if (pricing)
        {
            PriceEntry.Text = text;
            _priceTyping = false;
        }
        else if (_keypadValue is not null)
        {
            _keypadValue.Text = text;
            _replaceKeypad = true;
        }
    }

    /// <summary>Escape closes the orders list, as its Cancelar button does.</summary>
    private bool HandleOrdersListKey(KeyEventArgs e)
    {
        if (e.Key != Key.Escape || UsesLinesScreen == false || ListOverlay.IsVisible == false)
        {
            return false;
        }

        ListOverlay.IsVisible = false;
        e.Handled = true;
        return true;
    }

    /// <summary>A list opened by its key gets the cursor, so typing does not reach the entry line behind it.</summary>
    private void TakeCursorFromEntry(Panel dialog)
        => Dispatcher.UIThread.Post(
            () =>
            {
                if (dialog.IsVisible && IsLinesEntryFocused && _articleChoices is null && _customerChoices is null)
                {
                    dialog.Focusable = true;
                    dialog.Focus();
                }
            },
            DispatcherPriority.Input);

    private void OnShortcutKeyUp(object? sender, KeyEventArgs e)
    {
        if (e.Key == _shortcutKey)
        {
            _shortcutKey = Key.None;
        }
    }

    /// <summary>A second press while the bill is being saved would save the new lines twice.</summary>
    private async void FinishLinesOnce(Func<Task> finish)
    {
        if (_finishingLines)
        {
            return;
        }

        _finishingLines = true;
        try
        {
            await finish();
        }
        finally
        {
            _finishingLines = false;
        }
    }
}
