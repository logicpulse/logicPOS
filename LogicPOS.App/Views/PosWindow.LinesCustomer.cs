using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using LogicPOS.Core;
using LogicPOS.Core.FrontOffice;
using LogicPOS.Globalization;
using Microsoft.Extensions.DependencyInjection;

namespace LogicPOS.App.Views;

/// <summary>Choice of the sale customer from the footer of the lines screen, in the existing list dialog.</summary>
public partial class PosWindow
{
    private const int CustomerChoiceLimit = 20;

    private StackPanel? _customerChoiceRows;
    private TextBox? _customerChoiceSearch;
    /// <summary>Null while the dialog is closed. A null customer is the final consumer.</summary>
    private List<PosCustomer?>? _customerChoices;
    private int _customerChoiceIndex;
    private string? _customerChoiceTerm;
    private int _customerChoiceVersion;

    private void RefreshLinesCustomer()
    {
        if (UsesLinesScreen)
        {
            RefreshTicket();
        }
    }

    private void ShowCustomerChoices()
    {
        var hint = PreferenceLabels.Text(ResourceNames.POS_LINES_CUSTOMER_HINT, "Nome, NIF ou cartão");
        var search = new TextBox { Watermark = hint, MinHeight = 44, FontSize = 16, VerticalContentAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(search, hint);
        search.TextChanged += (_, _) => _ = LoadCustomerChoicesAsync(delay: true);
        _customerChoiceSearch = search;
        _customerChoiceRows = new StackPanel();

        RestoreListChrome();
        ListTitle.Text = PreferenceLabels.Text(ResourceNames.WINDOW_TITLE_SELECT_CUSTOMER, "Selecionar cliente");
        ListTitleIcon.IsVisible = false;
        ListDismissText.Text = "Fechar";
        var host = new StackPanel { Spacing = 8, Children = { search, _customerChoiceRows } };
        ListHost.Children.Clear();
        ListHost.Children.Add(host);
        TouchFields.Attach(host);
        host.Children[0].Margin = new Avalonia.Thickness(4, 8, 4, 0);
        _articleChoices = null;
        _customerChoices = [];
        _customerChoiceTerm = null;
        ListOverlay.IsVisible = true;
        FitHostedOverlays();
        search.Focus();
        _ = LoadCustomerChoicesAsync(delay: false);
    }

    /// <summary>True when the rows on screen are the ones of the text in the box.</summary>
    private async Task<bool> LoadCustomerChoicesAsync(bool delay)
    {
        var version = ++_customerChoiceVersion;
        if (delay)
        {
            await Task.Delay(300);
        }

        if (version != _customerChoiceVersion || _customerChoices is null || AppComposition.Services is not { } services)
        {
            return false;
        }

        var term = CustomerChoiceText();
        var choices = new List<PosCustomer?>();
        string? notice = null;
        try
        {
            var found = await services.GetRequiredService<IPosCustomerService>().SearchAsync(term);
            if (term.Length == 0)
            {
                choices.Add(null);
                found = found.Where(customer => customer.IsFinalConsumer == false).ToList();
            }

            choices.AddRange(found.Take(CustomerChoiceLimit));
            if (choices.Count == 0)
            {
                notice = PreferenceLabels.Text(ResourceNames.POS_LINES_CUSTOMER_NONE, "Não foi encontrado nenhum cliente.");
            }
        }
        catch (Exception)
        {
            choices.Clear();
            notice = PreferenceLabels.Text(ResourceNames.POS_LINES_CUSTOMER_ERROR, "Não foi possível pesquisar os clientes.");
        }

        if (version != _customerChoiceVersion || _customerChoices is null)
        {
            return false;
        }

        _customerChoices = choices;
        _customerChoiceTerm = term;
        _customerChoiceIndex = 0;
        RenderCustomerChoices(notice);
        return true;
    }

    private string CustomerChoiceText() => (_customerChoiceSearch?.Text ?? string.Empty).Trim();

    private void RenderCustomerChoices(string? notice = null)
    {
        if (_customerChoiceRows is null || _customerChoices is null)
        {
            return;
        }

        _customerChoiceRows.Children.Clear();
        if (notice is not null)
        {
            _customerChoiceRows.Children.Add(new TextBlock { Text = notice, Margin = new Avalonia.Thickness(4, 8), TextWrapping = TextWrapping.Wrap });
        }

        for (var index = 0; index < _customerChoices.Count; index++)
        {
            var customer = _customerChoices[index];
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,140") };
            row.Children.Add(new TextBlock
            {
                Text = customer?.Name ?? PreferenceLabels.Text(ResourceNames.GLOBAL_FINAL_CONSUMER, "Consumidor Final"),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            var fiscalNumber = new TextBlock
            {
                Text = customer?.FiscalNumber,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(fiscalNumber, 1);
            row.Children.Add(fiscalNumber);
            var button = CreateChoiceRow(row, index == _customerChoiceIndex);
            button.Click += (_, _) => ChooseCustomer(customer);
            _customerChoiceRows.Children.Add(button);
        }
    }

    private void ChooseCustomer(PosCustomer? customer)
    {
        // Without a customer the payment starts with the final consumer
        _saleCustomer = customer is { IsFinalConsumer: true } ? null : customer;
        ListOverlay.IsVisible = false;
        RefreshTicket();
    }

    /// <summary>Arrows, Enter and Escape while the customer list is open; the other keys go to the search box.</summary>
    private bool HandleCustomerChoiceKey(KeyEventArgs e)
    {
        if (_customerChoices is not { } choices || ListOverlay.IsVisible == false)
        {
            return false;
        }

        switch (e.Key)
        {
            case Key.Down or Key.Up when choices.Count > 0:
                _customerChoiceIndex = Math.Clamp(_customerChoiceIndex + (e.Key == Key.Down ? 1 : -1), 0, choices.Count - 1);
                RenderCustomerChoices();
                (_customerChoiceRows?.Children[_customerChoiceIndex] as Control)?.BringIntoView();
                break;
            case Key.Enter or Key.Return when _customerChoiceSearch is { IsFocused: true }:
                _ = ConfirmCustomerChoiceAsync();
                break;
            case Key.Escape:
                ListOverlay.IsVisible = false;
                break;
            default:
                return false;
        }

        e.Handled = true;
        return true;
    }

    private async Task ConfirmCustomerChoiceAsync()
    {
        if (_customerChoiceTerm == CustomerChoiceText())
        {
            if (_customerChoices is { Count: > 0 } shown)
            {
                ChooseCustomer(shown[_customerChoiceIndex]);
            }

            return;
        }

        // Enter before the list caught up with the text: only a single result is chosen unseen
        if (await LoadCustomerChoicesAsync(delay: false) && _customerChoices is { Count: 1 } found)
        {
            ChooseCustomer(found[0]);
        }
    }
}
