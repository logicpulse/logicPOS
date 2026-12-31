using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using LogicPOS.Core;
using LogicPOS.Core.Fiscal;
using LogicPOS.Core.FrontOffice;
using LogicPOS.Globalization;
using Microsoft.Extensions.DependencyInjection;

namespace LogicPOS.App.Views;

/// <summary>
/// Lines screen on a computer: an ordinary window for keyboard and mouse, with menus, the bill and a bar of keys.
/// Android keeps the lines beside the large buttons, because it has no windows.
/// Every action still has its button, which keeps the rules of when it can be used; the menus press it.
/// </summary>
public partial class PosWindow
{
    private const int LinesDeskFontSize = 14;
    private const string DeleteCaption = "Eliminar";
    private const string PaymentsCaption = "Pagamentos";
    private const string IssueCaption = "Emitir";
    private const string CreditNoteCaption = "Nota de crédito";
    private const string IssueReceiptCaption = "Emitir recibo";
    private const string ReceiptsCaption = "Recibos";

    private DockPanel? _linesDesk;
    private Menu? _linesMenu;
    private CompanyFiscalMarkState _companyMarks = CompanyFiscalMarkState.None;

    private bool UsesLinesWindow => UsesLinesScreen && OperatingSystem.IsAndroid() == false;

    internal void RequestQuit() => ShowQuit();

    private async Task PrepareLinesWindowAsync(IServiceProvider services)
    {
        if (UsesLinesWindow == false)
        {
            return;
        }

        (FrontOfficeShell as PosShellWindow)?.ShowAsLinesWindow(
            $"logicpos – {PreferenceLabels.Text(ResourceNames.POS_LINES_MENU_SALE, "Venda")} – {_terminalName}");
        try
        {
            _companyMarks = await Task.Run(() => services.GetRequiredService<ICompanyFiscalMarkService>().LoadAsync());
        }
        catch (Exception exception)
        {
            AppLogging.Warning(exception, "[PosWindow] Failed to load the company marks, the document type is the default one");
        }
    }

    private void RestoreFrontOfficeState(Window shell)
    {
        if (UsesLinesWindow && shell is PosShellWindow lines)
        {
            lines.RestoreLinesWindow();
            return;
        }

        shell.WindowState = WindowState.FullScreen;
    }

    /// <summary>Built once: it stretches with the window, so a new size keeps the cursor and what is being typed.</summary>
    private void PlaceLinesDesk()
    {
        if (_linesDesk is null)
        {
            Surface.Children.Clear();
            FloatingToolbarHost.IsVisible = false;
            _linesDesk = BuildLinesDesk();
            var root = (Panel)Surface.Parent!;
            root.Children.Insert(root.Children.IndexOf(Surface) + 1, _linesDesk);
        }

        UpdateClock();
        RefreshTicket();
    }

    private DockPanel BuildLinesDesk()
    {
        EnsureLinesView(desk: true);
        _linesView!.SetFontSize(LinesDeskFontSize);

        _padButtons.Clear();
        _toolbarButtons.Clear();
        foreach (var item in LinesPadButtons())
        {
            _padButtons[item.Text] = CreateDeskButton(item.Click);
        }

        // With a keyboard the value is written in its cell, without the keypad dialog
        _padButtons["Quantidade"] = CreateDeskButton(() => EditSelectedCell(PosLineField.Quantity));
        _padButtons["Preço"] = CreateDeskButton(() => EditSelectedCell(PosLineField.Price));
        _padButtons["Desconto"] = CreateDeskButton(() => EditSelectedCell(PosLineField.Discount));

        _padButtons["Cliente"] = CreateDeskButton(ShowCustomerChoices);
        foreach (var item in ToolbarItems())
        {
            _toolbarButtons[item.Text] = CreateDeskButton(item.Click!);
        }

        // Only in the menu: the large buttons reach them through Documentos
        _toolbarButtons[CreditNoteCaption] = CreateDeskButton(() => _ = ShowNewDocumentAsync(originTargetType: "NC"));
        _toolbarButtons[IssueReceiptCaption] = CreateDeskButton(() => _ = ShowReceiptEmissionAsync());
        _toolbarButtons[ReceiptsCaption] = CreateDeskButton(() => _ = ShowEntityListingAsync(ReceiptsCaption));

        _terminalLabel = new TextBlock { Classes = { "pos_desk_status" }, Text = SessionCaption.Format(_terminalName, _userName) };
        _sessionStateLabel = new TextBlock { Classes = { "pos_desk_status" } };
        _clockDateLabel = null;
        _clockTimeLabel = new TextBlock { Classes = { "pos_desk_status" } };

        _linesMenu = CreateLinesMenu();
        var status = new StackPanel { Orientation = Orientation.Horizontal, Children = { _sessionStateLabel, _terminalLabel, _clockTimeLabel } };
        DockPanel.SetDock(status, Dock.Right);
        var bar = new Border { Classes = { "pos_desk_menu" }, Child = new DockPanel { Children = { status, _linesMenu } } };
        DockPanel.SetDock(bar, Dock.Top);
        var keys = CreateLinesKeyBar();
        DockPanel.SetDock(keys, Dock.Bottom);
        return new DockPanel { Classes = { "pos_desk" }, Children = { bar, keys, _linesView } };
    }

    private void EditSelectedCell(PosLineField field)
    {
        var lines = new PosBill(_orderLines, _ticket).Lines;
        var index = LinesSelectedIndex;
        if (index >= 0 && index < lines.Count)
        {
            BeginCellEdit(lines[index], field, touch: false);
        }
    }

    private Button CreateDeskButton(Action click)
    {
        var button = new Button { Focusable = false };
        button.Click += (_, _) => ConfirmCellThenRun(click);
        return button;
    }

    private Menu CreateLinesMenu()
    {
        var menu = new Menu
        {
            ItemsSource = new[]
            {
                LinesMenu(
                    PreferenceLabels.Text(ResourceNames.POS_LINES_MENU_SALE, "Venda"),
                    "Cliente", TablesPadLabel, "Cartão", null, "Finalizar pedido", "Dividir", PaymentsCaption, "Reembolso de depósito", null, "Fechar"),
                LinesMenu(
                    PreferenceLabels.Text(ResourceNames.POS_LINES_MENU_LINE, "Linha"),
                    "Quantidade", "Preço", "Desconto", "Peso", null, "Aumentar", "Diminuir", null, "Anterior", "Próximo", null,
                    "Código de barras/Artigo", DeleteCaption),
                LinesMenu(
                    PreferenceLabels.Text(ResourceNames.WINDOW_TITLE_DIALOG_DOCUMENT_FINANCE, "Documentos"),
                    "Novo Doc.", CreditNoteCaption, null, IssueReceiptCaption, ReceiptsCaption, null, "Documentos", "Relatórios"),
                LinesMenu(
                    PreferenceLabels.Text(ResourceNames.POS_LINES_MENU_CASH, "Caixa"),
                    "Sessão", "Gaveta", null, "Utilizador", "Sair da Sessão"),
                LinesMenu(PreferenceLabels.Text(ResourceNames.POS_LINES_MENU_VIEW, "Ver"), "BackOffice")
            }
        };
        menu.Closed += (_, _) => FocusLinesEntry();
        return menu;
    }

    /// <summary>A null caption is a separator. The underscore gives the menu its Alt key.</summary>
    private MenuItem LinesMenu(string header, params string?[] captions)
        => new()
        {
            Header = "_" + header,
            ItemsSource = captions
                .Select(caption => caption is null ? new Separator() : (Control)CreateLinesMenuItem(caption))
                .ToList()
        };

    private MenuItem CreateLinesMenuItem(string caption)
    {
        var button = _padButtons.GetValueOrDefault(caption) ?? _toolbarButtons[caption];
        var item = new MenuItem { Header = caption == PaymentsCaption ? IssueCaption : caption };
        if (LinesKeyOf(caption) is { } key)
        {
            item.InputGesture = new KeyGesture(Enum.Parse<Key>(key));
        }

        item[!IsEnabledProperty] = button[!IsEnabledProperty];
        item[!IsVisibleProperty] = button[!IsVisibleProperty];
        // After the menu closes, so what opens keeps the cursor
        item.Click += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(() => PressButton(button));
        return item;
    }

    private static void PressButton(Button button)
    {
        if (button.IsEnabled)
        {
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
    }

    private string? LinesKeyOf(string caption)
    {
        if (caption == DeleteCaption)
        {
            return nameof(Key.Delete);
        }

        foreach (var action in Enum.GetValues<PosShortcutAction>())
        {
            if (PosShortcutCaptions.Of(action, UsesRetailOrderVocabulary()).Button == caption)
            {
                return _shortcuts.KeyOf(action);
            }
        }

        return null;
    }

    private Border CreateLinesKeyBar()
    {
        string[] captions = ["Quantidade", "Preço", "Desconto", "Cliente", TablesPadLabel, "Gaveta", DeleteCaption, PaymentsCaption];
        var bar = new UniformGrid { Rows = 1 };
        foreach (var caption in captions)
        {
            var button = _padButtons.GetValueOrDefault(caption) ?? _toolbarButtons[caption];
            button.Classes.Add("pos_desk_key");
            button.Classes.Set("primary", caption == PaymentsCaption);
            var text = caption == PaymentsCaption ? IssueCaption : caption;
            var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            if (caption == PaymentsCaption)
            {
                content.Children.Add(new Image
                {
                    Source = LoadBitmap("avares://LogicPOS.App/Assets/Images/Dialogs/icon_pos_dialog_action_ok.png"),
                    Width = 20,
                    Height = 20
                });
            }

            if (LinesKeyOf(caption) is { } key)
            {
                content.Children.Add(new TextBlock { Classes = { "pos_desk_key_name" }, Text = key == nameof(Key.Delete) ? "Del" : key });
                AutomationProperties.SetAcceleratorKey(button, key);
            }

            content.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
            button.Content = content;
            AutomationProperties.SetName(button, text);
            bar.Children.Add(button);
        }

        return new Border { Classes = { "pos_desk_keys" }, Child = bar };
    }

    private void RefreshLinesDesk()
    {
        if (UsesLinesWindow == false)
        {
            return;
        }

        if (_padButtons.TryGetValue("Cliente", out var customer))
        {
            customer.IsEnabled = _terminalOpen;
        }

        _linesView?.ShowHeader(
            _saleCustomer?.FiscalNumber ?? string.Empty,
            LinesDocumentType(),
            TableSingularLabel);
    }

    /// <summary>What the payment will issue, decided by the same rule.</summary>
    private string LinesDocumentType()
    {
        var module = PaymentWindow.CurrentModule();
        if (PosDocumentRules.ClosesWithPaymentTicketOnly(module))
        {
            return "Talão";
        }

        var lines = _orderLines.Concat(_ticket.Lines).ToList();
        return PosDocumentRules.ResolveSettledSaleDocumentType(new PosDocumentRules.SettledSaleContext(
            module,
            PosBillTotal.Of(lines, _saleCustomer?.Discount ?? 0m),
            PaymentWindow.IsAngolaSystem(),
            _companyMarks.RegimeArtigo53,
            _companyMarks.VendedorAmbulante,
            PosDocumentRules.AllLinesAreProducts(lines.Select(line => line.ClassAcronym)),
            PosDocumentRules.ResolveBuyerFiscalNumberForCap(
                _saleCustomer?.FiscalNumber,
                _saleCustomer is null,
                _saleCustomer?.FiscalNumber)));
    }
}
