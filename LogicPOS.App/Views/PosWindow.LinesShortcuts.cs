using System.Diagnostics;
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
    private bool _savingLines;
    private readonly List<PosArticle> _heldArticles = [];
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

    private Button? ShortcutButton(PosShortcutAction action)
    {
        var caption = PosShortcutCaptions.Of(action, UsesRetailOrderVocabulary()).Button;
        return action == PosShortcutAction.Customer && UsesLinesWindow == false
            ? _linesView?.CustomerButton
            : _padButtons.GetValueOrDefault(caption) ?? _toolbarButtons.GetValueOrDefault(caption);
    }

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

    /// <summary>
    /// On the lines screen the numbers of the keyboard work the keypad dialogs that the shortcuts open.
    /// A reading made there neither changes the value nor confirms it.
    /// </summary>
    private void HandleKeypadKey(KeyEventArgs e)
    {
        var pricing = PricePad.IsVisible;
        if (UsesLinesScreen == false
            || (pricing == false && (TicketKeypad.IsVisible && _quantityPad is { IsVisible: true }) == false))
        {
            return;
        }

        // The steps of TickCount64 are as long as the time between two keys of a reader
        var now = Stopwatch.GetElapsedTime(0);
        if (e.Key is Key.Enter or Key.Return or Key.Tab)
        {
            var ends = _keypadTyping.EndsReading(now);
            if (ends)
            {
                ShowKeypadText(pricing, _keypadTyping.TextBeforeReading);
            }

            if (ends || e.Key != Key.Tab)
            {
                e.Handled = ends;
            }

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

        // A space typed by a person presses the button that has the focus
        if (e.KeyModifiers is not (KeyModifiers.None or KeyModifiers.Shift)
            || e.KeySymbol is not { Length: 1 } symbol
            || char.IsControl(symbol[0])
            || (e.Key == Key.Space && _keypadTyping.IsTyping(now) == false))
        {
            return;
        }

        e.Handled = true;
        var caption = KeypadTyping.CaptionOf(symbol);
        var shown = (pricing ? PriceEntry.Text : _keypadValue?.Text) ?? string.Empty;
        if (_keypadTyping.IsReading(now, shown, isNumber: caption is not null))
        {
            ShowKeypadText(pricing, _keypadTyping.TextBeforeReading);
        }
        else if (caption is null)
        {
            return;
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

    /// <summary>Saves the new lines. An article that arrives meanwhile waits: it would leave with the lines already sent.</summary>
    private async Task<bool> SaveLinesAsync()
    {
        _savingLines = UsesLinesScreen;
        try
        {
            return await FinishTicketAsync();
        }
        finally
        {
            _savingLines = false;
            AddHeldArticles();
        }
    }

    /// <summary>One that asks for its price waits for the open dialog to close.</summary>
    private void AddHeldArticles()
    {
        while (_savingLines == false
            && _heldArticles.Count > 0
            && (_heldArticles[0].RequiresPriceEntry == false || IsLinesDialogOpen() == false))
        {
            var article = _heldArticles[0];
            _heldArticles.RemoveAt(0);
            AddArticle(article);
        }
    }

    /// <summary>
    /// An article that arrives while the bill is saved on the way to the payment is of this customer, so it is
    /// saved as well before the payment opens. False when the payment must not open.
    /// </summary>
    private async Task<bool> SaveBeforePaymentAsync()
    {
        do
        {
            if (await SaveLinesAsync() == false)
            {
                return false;
            }

            // A code is still arriving: the rest of its keys would go to the payment
            while (UsesLinesScreen && _scanner.IsReading && (_readerBurst.IsReader || IsLinesEntryFocused == false))
            {
                await Task.Delay(20);
            }

            if (_heldArticles.Count > 0 || (UsesLinesScreen && _pendingPriceArticle is not null))
            {
                return false;
            }
        }
        while (UsesLinesScreen && _ticket.HasLines);

        return true;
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
