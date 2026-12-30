using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using LogicPOS.App;
using LogicPOS.App.Hardware;
using LogicPOS.Application.Features.System;
using LogicPOS.Core;
using LogicPOS.Core.BackOffice;
using LogicPOS.Core.Fiscal;
using LogicPOS.Core.FrontOffice;
using Microsoft.Extensions.DependencyInjection;

namespace LogicPOS.App.Views;

public partial class DocumentsListing : UserControl
{
    private readonly List<PosDocumentRow> _rows = new();
    private readonly HashSet<Guid> _picked = new();
    private readonly List<Guid> _pendingPrintIds = new();
    private string? _pendingReprintPrinter;
    private readonly List<Guid> _pendingEmailIds = new();
    private readonly List<(DataGridColumn Column, bool Visible)> _columnSnapshot = new();
    private int _page = 1;
    private int _totalPages = 1;
    private int _loadGeneration;
    private string _loadedSearch = string.Empty;
    private CancellationTokenSource? _searchDelay;
    private string? _promptKind;
    private Guid? _pendingOriginDocumentId;
    private TaskCompletionSource<bool>? _deleteConfirm;
    private bool _sendingEmail;
    private bool _datesReady;
    private bool _fillingFilters;
    private bool _filtersRequested;
    private Guid? _appliedCustomer;
    private bool _updatingColumnChecks;
    private bool _updatingPick;
    private bool _syncingSelection;
    private bool _portrait;
    private bool _loadFailed;
    private Avalonia.Controls.Primitives.ScrollBar? _documentScroll;
    private bool _documentScrollHold;
    private bool _documentScrollPointer;
    private bool _documentScrollEdge;
    private int _documentScrollRestore;
    private int _documentScrollEdgeLayouts;
    private UiViewport _viewport;
    private Panel? _filtersHome;
    private ListingLoad _load = null!;

    public DocumentsListing()
    {
        InitializeComponent();
        EnglishUi.Apply(this);
        // Closed ComboBox must show Label (Todos/All); without this the selection box stays blank.
        TypeBox.DisplayMemberBinding = new Avalonia.Data.Binding(nameof(ListingFilterChoice.Label));
        SendToAtButton.IsVisible = FiscalFeatures.ShowsAtCommunication(FiscalFeatures.Current);
        ListingFilters.EnableCustomerSearch(CustomerBox);
        _load = new ListingLoad(Busy);
        DocumentListingRefresh.Attach(this, ReloadAsync,
            () => _datesReady && _load.IsRunning == false,
            () => LoadCoreAsync(background: true));
        ListingNotice.BindToast(ActionNotice, this, skipProgress: true);
        ListingNotice.BindToast(EmailNotice, this);
        TouchFields.Attach(this);
        // No recycling: cards bake title/Tag from the row; recycled cells would show the wrong item.
        CardList.ItemTemplate = new FuncDataTemplate<CheckedDocument>((item, _) =>
            PortraitChrome.Card(
                item.Number,
                $"{item.DocumentDateText} · {item.Status}",
                $"{item.EntityName} · {item.FinalTotalText}",
                item), false);
        AttachedToVisualTree += (_, _) =>
        {
            RelayoutForViewport();
            LayoutUpdated += OnDocsLayoutUpdated;
        };
        DetachedFromVisualTree += (_, _) => LayoutUpdated -= OnDocsLayoutUpdated;
        Period.PeriodChanged += (_, _) => ReloadFromFilter();
        // Tunnel: DataGrid handles Enter itself (moves to the next row) before a bubbling handler runs.
        DocumentGrid.AddHandler(KeyDownEvent, OnGridKeyDown, RoutingStrategies.Tunnel);
        DocumentGrid.TemplateApplied += (_, _) => HookDocumentScroll();
        ApplyCulture();
    }

    /// <summary>Rebinds chrome labels after <see cref="UiCulture.Apply"/> (page keys stay Portuguese).</summary>
    public void ApplyCulture()
    {
        Period.ApplyCulture();
        SetActionLabel(0, Pref("global_button_label_new_financial_document", "Novo"));
        SetActionLabel(1, Pref("global_button_label_clone_document", "Copiar"));
        SetActionLabel(2, Pref("widget_generictreeviewnavigator_update", "Editar"));
        SetActionLabel(3, Pref("global_button_label_cancel_document", "Anular"));
        SetActionLabel(4, Pref("global_button_label_print", "Imprimir"));
        SetActionLabel(5, Pref("global_button_label_print_as", "Imprimir Como"));
        SetActionLabel(6, "AT");
        SetActionLabel(7, Pref("global_button_label_open_document", "Abrir"));
        // Keep the pre-r3 caption (not part of the Carlos review).
        SetActionLabel(8, "Email");

        if (PageTitleRow.Children.OfType<Avalonia.Controls.TextBlock>().FirstOrDefault() is { } pageTitle)
        {
            pageTitle.Text = SidebarMenuText.Get("Documentos");
        }

        SetFilterLabel(0, Pref("global_customer", "Cliente"));
        SetFilterLabel(1, DocumentsListingText.Type());
        RefreshEveryoneLabels();

        foreach (var button in MobileBar.Children.OfType<Button>())
        {
            if (button.Content is string content)
            {
                if (content is "Mais" or "More" or "Plus" or "Más")
                {
                    button.Content = DocumentsListingText.More();
                }
                else if (content is "Filtros" or "Filters" or "Filtres")
                {
                    button.Content = DocumentsListingText.Filters();
                }
            }
        }

        MobileSearchBox.PlaceholderText = DocumentsListingText.Search();
        SearchBox.PlaceholderText = DocumentsListingText.Search();

        foreach (var button in DesktopTools.GetVisualDescendants().OfType<Button>())
        {
            if (button.Classes.Contains("bo_listing_columns"))
            {
                button.Content = DocumentsListingText.Columns();
                ToolTip.SetTip(button, DocumentsListingText.Columns().TrimEnd(' ', '▾'));
            }
        }

        ApplyTaggedToolTips();
        RefreshRowToolTips();

        SetColumnHeader(1, Pref("global_document_date", "Data do documento"));
        SetColumnHeader(2, Pref("global_document_number", "Número do Doc."));
        SetColumnHeader(3, Pref("global_document_status", "Estado"));
        SetColumnHeader(4, Pref("global_entity", "Entidade"));
        SetColumnHeader(5, Pref("global_fiscal_number", "NIF"));
        SetColumnHeader(6, Pref("global_total_final", "Total Final"));
        // Listing-local captions (EN: Amount Paid / Amount Due — not global Resx Credit/Debit).
        SetColumnHeader(7, DocumentsListingText.AmountPaid());
        SetColumnHeader(8, DocumentsListingText.AmountDue());
        SetColumnHeader(9, Pref("window_title_dialog_document_finance_column_related_doc", "Documentos Associados"));

        // Never replace a load error with the empty-period caption on culture change.
        if (_loadFailed == false
            && (string.IsNullOrWhiteSpace(EmptyLabel.Text)
                || EmptyLabel.Text == DocumentsListingText.EmptyPeriod("pt-PT")
                || EmptyLabel.Text == DocumentsListingText.EmptyPeriod("en-US")
                || EmptyLabel.Text == DocumentsListingText.EmptyPeriod("fr-FR")
                || EmptyLabel.Text == DocumentsListingText.EmptyPeriod("es-ES")))
        {
            EmptyLabel.Text = DocumentsListingText.EmptyPeriod();
        }

        RefreshSelectionLabel();
    }

    private static string Pref(string key, string fallback)
    {
        var text = PreferenceLabels.Text(key, fallback);
        return string.IsNullOrWhiteSpace(text) ? fallback : text.TrimStart('_');
    }

    /// <summary>
    /// Rebinds Tag=docs-tip:* chrome tooltips (action bar, tools, pager, …) plus touch/lookup tips so they follow
    /// <see cref="UiCulture"/> when the language flag changes with the page open.
    /// Row icons use bindings on <see cref="CheckedDocument"/> (see <see cref="RefreshRowToolTips"/>).
    /// </summary>
    private void ApplyTaggedToolTips()
    {
        const string prefix = "docs-tip:";
        foreach (var button in this.GetVisualDescendants().OfType<Button>())
        {
            if (button.Tag is string tag && tag.StartsWith(prefix, StringComparison.Ordinal))
            {
                ToolTip.SetTip(button, DocumentsListingText.Tip(tag[prefix.Length..]));
            }
            else if (button.Classes.Contains("bo_touch_key"))
            {
                var tip = DocumentsListingText.Tip("virtual-keyboard");
                ToolTip.SetTip(button, tip);
                Avalonia.Automation.AutomationProperties.SetName(button, tip);
            }
            else if (button.Classes.Contains("bo_lookup_chevron"))
            {
                ToolTip.SetTip(button, DocumentsListingText.Tip("open-list"));
            }
        }
    }

    /// <summary>Notifies visible/new grid rows so bound row-action tips pick up the active culture.</summary>
    private void RefreshRowToolTips()
    {
        if (DocumentGrid.ItemsSource is not IEnumerable<CheckedDocument> rows)
        {
            return;
        }

        foreach (var row in rows)
        {
            row.NotifyTipsChanged();
        }
    }

    private void SetActionLabel(int index, string text)
    {
        var buttons = ActionBar.Children.OfType<Button>().ToList();
        if (index < 0 || index >= buttons.Count)
        {
            return;
        }

        var button = buttons[index];
        if (button.Tag is string tag && tag.StartsWith("docs-tip:", StringComparison.Ordinal))
        {
            ToolTip.SetTip(button, DocumentsListingText.Tip(tag["docs-tip:".Length..]));
        }

        if (button.Content is StackPanel panel)
        {
            var label = panel.Children.OfType<Avalonia.Controls.TextBlock>()
                .FirstOrDefault(block => block.Classes.Contains("bo_doc_action_text"));
            if (label is not null)
            {
                label.Text = text;
            }
        }
    }

    private void SetFilterLabel(int index, string text)
    {
        var fields = DocFilters.Children.OfType<StackPanel>()
            .Where(panel => panel.Classes.Contains("bo_doc_date_field"))
            .ToList();
        if (index < 0 || index >= fields.Count)
        {
            return;
        }

        if (fields[index].Children.OfType<Avalonia.Controls.TextBlock>().FirstOrDefault() is { } label)
        {
            label.Text = text;
        }
    }

    /// <summary>Keep the empty «Todos»/«All» filter option in the active UI culture.</summary>
    private void RefreshEveryoneLabels()
    {
        var all = DocumentsListingText.All();
        if (CustomerBox.ItemsSource is System.Collections.IEnumerable customers)
        {
            foreach (var item in customers)
            {
                if (item is ListingFilterChoice { Id: var id } choice && id == Guid.Empty)
                {
                    choice.Label = all;
                }
            }
        }

        string? selectedTypeCode = null;
        if (TypeBox.SelectedItem is ListingFilterChoice selectedType && selectedType.Id != Guid.Empty)
        {
            selectedTypeCode = selectedType.Code;
        }

        if (TypeBox.ItemsSource is System.Collections.IEnumerable types)
        {
            foreach (var item in types)
            {
                if (item is ListingFilterChoice { Id: var id } choice && id == Guid.Empty)
                {
                    choice.Label = all;
                }
            }

            TypeBox.ItemsSource = null;
            TypeBox.ItemsSource = types;
            ListingFilters.SelectDocumentType(TypeBox, selectedTypeCode);
        }

        if (CustomerBox.SelectedItem is ListingFilterChoice { Id: var selected } && selected == Guid.Empty)
        {
            ListingFilters.SelectEveryone(CustomerBox);
        }
    }

    private void SetColumnHeader(int index, string text)
    {
        if (index < 0 || index >= DocumentGrid.Columns.Count)
        {
            return;
        }

        if (DocumentGrid.Columns[index] is DataGridTextColumn column)
        {
            column.Header = text;
        }
    }

    public async Task ReloadAsync()
    {
        if (_datesReady == false)
        {
            var year = DefaultPeriods.Year(DateTime.Today);
            Period.SetRange(year.Start, year.End);
            _datesReady = true;
        }

        EnsureFilters();
        ApplyCulture();
        await LoadAsync();
    }

    private void OnCustomerFilterChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_fillingFilters || _datesReady == false)
        {
            return;
        }

        var next = ListingFilters.CustomerId(CustomerBox);
        if (next == _appliedCustomer)
        {
            return;
        }

        _appliedCustomer = next;
        ReloadFromFilter();
    }

    private void OnTypeFilterChanged(object? sender, SelectionChangedEventArgs e) => ReloadFromFilter();

    private void ReloadFromFilter()
    {
        if (_fillingFilters || _datesReady == false)
        {
            return;
        }

        _page = 1;
        _ = LoadAsync();
    }

    private void EnsureFilters()
    {
        if (_filtersRequested)
        {
            return;
        }

        _filtersRequested = true;
        _ = LoadFiltersAsync();
    }

    private async Task LoadFiltersAsync()
    {
        try
        {
            var customers = await ListingFilters.CustomersAsync();
            var types = await ListingFilters.DocumentTypesAsync();
            _fillingFilters = true;
            CustomerBox.ItemsSource = customers;
            TypeBox.ItemsSource = types;
            ListingFilters.SelectEveryone(CustomerBox);
            ListingFilters.SelectDocumentType(TypeBox, typeCode: null);
            _appliedCustomer = null;
        }
        catch (Exception exception)
        {
            ActionNotice.Text = exception.Message;
        }
        finally
        {
            _fillingFilters = false;
        }
    }

    private void ResetFilterBoxes()
    {
        _fillingFilters = true;
        ListingFilters.SelectEveryone(CustomerBox);
        ListingFilters.SelectDocumentType(TypeBox, typeCode: null);

        _appliedCustomer = null;
        _fillingFilters = false;
    }

    private async void OnRefreshClick(object? sender, RoutedEventArgs e) => await ReloadAsync();

    private async void OnFilterClick(object? sender, RoutedEventArgs e)
    {
        _page = 1;
        await LoadAsync();
    }

    private void OnSearchChanged(object? sender, TextChangedEventArgs e) => QueueSearch();

    private void OnSearchKeyUp(object? sender, Avalonia.Input.KeyEventArgs e)
    {
        if (e.Key == Avalonia.Input.Key.Enter)
        {
            _searchDelay?.Cancel();
            _page = 1;
            _ = LoadAsync();
        }
    }

    private void OnSearchClick(object? sender, RoutedEventArgs e)
    {
        _searchDelay?.Cancel();
        _page = 1;
        _ = LoadAsync();
    }

    private async void OnClearFilterClick(object? sender, RoutedEventArgs e) => await ClearAndReloadAsync();

    private async void OnResetClick(object? sender, RoutedEventArgs e)
    {
        foreach (var column in ChoosableColumns())
        {
            column.IsVisible = true;
        }

        await ClearAndReloadAsync();
    }

    private async Task ClearAndReloadAsync()
    {
        SearchBox.Text = string.Empty;
        var year = DefaultPeriods.Year(DateTime.Today);
        Period.SetRange(year.Start, year.End);
        ResetFilterBoxes();
        _page = 1;
        await LoadAsync();
    }

    private async void OnExportExcelClick(object? sender, RoutedEventArgs e) => await ExportAsync(true);

    private async void OnExportPdfClick(object? sender, RoutedEventArgs e) => await ExportAsync(false);

    private void OnPageSizeChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (DocumentGrid is null)
        {
            return;
        }

        _page = 1;
        _ = LoadAsync();
    }

    private void OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_syncingSelection)
        {
            RefreshSelectionLabel();
            return;
        }

        SyncPicksFromGridSelection();
        RefreshSelectionLabel();
        RefreshPickAll();
    }

    private void OnPickAllClick(object? sender, RoutedEventArgs e)
    {
        if (_updatingPick || sender is not CheckBox)
        {
            return;
        }

        var select = PickAll.IsChecked == true;
        foreach (var row in Filtered())
        {
            if (select)
            {
                _picked.Add(row.Id);
            }
            else
            {
                _picked.Remove(row.Id);
            }
        }

        if (DocumentGrid.ItemsSource is IEnumerable<CheckedDocument> visible)
        {
            foreach (var item in visible)
            {
                item.ApplySelected(_picked.Contains(item.Source.Id));
            }
        }

        SyncGridSelectionFromPicks();
        RefreshSelectionLabel();
        RefreshPickAll();
    }

    internal void OnRowPicked(Guid id, bool selected)
    {
        if (_syncingSelection)
        {
            return;
        }

        if (selected)
        {
            _picked.Add(id);
        }
        else
        {
            _picked.Remove(id);
        }

        SyncGridSelectionFromPicks();
        RefreshSelectionLabel();
        RefreshPickAll();
    }

    private void SyncPicksFromGridSelection()
    {
        if (DocumentGrid.ItemsSource is not IEnumerable<CheckedDocument> visible)
        {
            return;
        }

        _syncingSelection = true;
        try
        {
            var list = visible.ToList();
            var selectedIds = DocumentGrid.SelectedItems?
                .OfType<CheckedDocument>()
                .Select(item => item.Source.Id)
                .ToHashSet()
                ?? [];

            foreach (var item in list)
            {
                _picked.Remove(item.Source.Id);
            }

            foreach (var id in selectedIds)
            {
                _picked.Add(id);
            }

            foreach (var item in list)
            {
                item.ApplySelected(selectedIds.Contains(item.Source.Id));
            }
        }
        finally
        {
            _syncingSelection = false;
        }
    }

    private void SyncGridSelectionFromPicks()
    {
        if (DocumentGrid.ItemsSource is not IEnumerable<CheckedDocument> visible)
        {
            return;
        }

        _syncingSelection = true;
        try
        {
            DocumentGrid.SelectedItems.Clear();
            foreach (var item in visible)
            {
                if (_picked.Contains(item.Source.Id))
                {
                    DocumentGrid.SelectedItems.Add(item);
                }
            }
        }
        finally
        {
            _syncingSelection = false;
        }
    }

    private void OnFirstPageClick(object? sender, RoutedEventArgs e) => GoToPage(1);

    private void OnPreviousPageClick(object? sender, RoutedEventArgs e) => GoToPage(_page - 1);

    private void OnNextPageClick(object? sender, RoutedEventArgs e) => GoToPage(_page + 1);

    private void OnLastPageClick(object? sender, RoutedEventArgs e) => GoToPage(_totalPages);

    private async void OnEditDraftClick(object? sender, RoutedEventArgs e)
    {
        if (FocusedRow() is not PosDocumentRow row || row.CanEdit == false)
        {
            ActionNotice.Text = "Selecione um rascunho.";
            return;
        }

        await EditDraftAsync(row);
    }

    private async void OnRowEditClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: CheckedDocument item } || item.Source.CanEdit == false)
        {
            return;
        }

        await EditDraftAsync(item.Source);
    }

    private async Task EditDraftAsync(PosDocumentRow row)
    {
        if (OfficeSurface.Find(this) is not { } office)
        {
            return;
        }

        try
        {
            await office.ShowNewDocumentAsync(row.Id);
        }
        catch (Exception)
        {
            ActionNotice.Text = "Não foi possível abrir o rascunho.";
        }
    }

    private async void OnCancelClick(object? sender, RoutedEventArgs e)
    {
        if (FocusedRow() is not PosDocumentRow row || row.CanCancel == false)
        {
            ActionNotice.Text = "Selecione um documento que possa ser anulado.";
            return;
        }

        if (row.CanEdit)
        {
            if (await ConfirmActionAsync($"Confirma que deseja anular o rascunho «{row.Number}»?") == false)
            {
                return;
            }

            var documents = AppComposition.Services?.GetService<IPosDocumentService>();
            if (documents is null)
            {
                return;
            }

            await documents.DeleteDraftAsync(row.Id);
            DocumentListingRefresh.NotifyChanged(this);
            Toast.Success(this, "Rascunho eliminado com sucesso.");
            await ReloadAsync();
            return;
        }

        OpenPrompt("cancel", "Anular documento", "Motivo da anulação");
    }

    private Task<bool> ConfirmActionAsync(string message)
    {
        ConfirmMessage.Text = message;
        _deleteConfirm = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        ConfirmOverlay.IsVisible = true;
        return _deleteConfirm.Task;
    }

    private void OnDeleteConfirmYesClick(object? sender, RoutedEventArgs e) => CompleteDeleteConfirm(true);

    private void OnDeleteConfirmNoClick(object? sender, RoutedEventArgs e) => CompleteDeleteConfirm(false);

    private void CompleteDeleteConfirm(bool confirmed)
    {
        ConfirmOverlay.IsVisible = false;
        _deleteConfirm?.TrySetResult(confirmed);
        _deleteConfirm = null;
    }

    private async void OnEmailClick(object? sender, RoutedEventArgs e)
    {
        var rows = ChosenRows();
        if (rows.Count == 0)
        {
            Toast.Warning(this, "Selecione um ou mais documentos.");
            return;
        }

        var documents = AppComposition.Services?.GetService<IPosDocumentService>();
        if (documents is null)
        {
            return;
        }

        var fiscalNumbers = rows.Select(row => row.TaxId).Where(value => string.IsNullOrWhiteSpace(value) == false).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var fiscalNumber = fiscalNumbers.Count == 1 ? fiscalNumbers[0] : null;
        EmailNotice.Text = string.Empty;
        PosEmailDraft draft;
        try
        {
            draft = await documents.PrepareDocumentEmailAsync(rows.Select(row => row.Number).ToList(), fiscalNumber);
        }
        catch (Exception exception)
        {
            draft = new PosEmailDraft
            {
                Subject = "Documentos",
                Body = string.Join(";\n", rows.Select(row => row.Number))
            };
            EmailNotice.Text = exception.Message;
        }

        EmailSubject.Text = draft.Subject;
        EmailTo.Text = draft.To;
        EmailCc.Text = string.Empty;
        EmailBcc.Text = string.Empty;
        EmailBody.Text = draft.Body;
        _pendingEmailIds.Clear();
        _pendingEmailIds.AddRange(rows.Select(row => row.Id));
        EmailOverlay.IsVisible = true;
        TouchFields.Attach(EmailOverlay);
    }

    private async void OnEmailConfirmClick(object? sender, RoutedEventArgs e)
    {
        if (_sendingEmail)
        {
            return;
        }

        var subject = EmailSubject.Text?.Trim() ?? string.Empty;
        var notice = string.IsNullOrWhiteSpace(subject) ? "Indique o assunto." : null;
        notice ??= InvalidEmails(EmailTo.Text, required: true);
        notice ??= InvalidEmails(EmailCc.Text, required: false);
        notice ??= InvalidEmails(EmailBcc.Text, required: false);
        if (notice is not null)
        {
            EmailNotice.Text = notice;
            return;
        }

        var documents = AppComposition.Services?.GetService<IPosDocumentService>();
        if (documents is null)
        {
            return;
        }

        if (_pendingEmailIds.Count == 0)
        {
            EmailNotice.Text = "Selecione um documento para enviar.";
            return;
        }

        _sendingEmail = true;
        try
        {
            EmailNotice.Text = string.Empty;
            var error = await documents.SendDocumentsByEmailAsync(
                _pendingEmailIds.ToList(),
                EmailTo.Text!.Trim(),
                subject,
                EmailBody.Text ?? string.Empty,
                BlankToNull(EmailCc.Text),
                BlankToNull(EmailBcc.Text));
            if (error is not null)
            {
                EmailNotice.Text = error;
                return;
            }

            _pendingEmailIds.Clear();
            EmailOverlay.IsVisible = false;
            Toast.Success(this, "O seu email foi enviado com sucesso!");
        }
        finally
        {
            _sendingEmail = false;
        }
    }

    private void OnEmailCancelClick(object? sender, RoutedEventArgs e)
    {
        _pendingEmailIds.Clear();
        EmailOverlay.IsVisible = false;
    }

    private static string? BlankToNull(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string? InvalidEmails(string? value, bool required)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return required ? "Indique o email." : null;
        }

        var emails = value.Split([',', ';'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (emails.Length == 0)
        {
            return required ? "Indique o email." : null;
        }

        foreach (var email in emails)
        {
            if (System.Net.Mail.MailAddress.TryCreate(email, out _) == false)
            {
                return "Email inválido.";
            }
        }

        return null;
    }

    private void OpenPrompt(string kind, string title, string label)
    {
        _promptKind = kind;
        PromptTitle.Text = title;
        PromptLabel.Text = label;
        PromptValue.Text = string.Empty;
        PromptValue.MaxLength = kind == "cancel" ? DocumentStatusReason.MaxLength : 0;
        var reprint = kind == "reprint";
        var printer = kind == "print";
        var origin = kind == "origin";
        PromptLabel.IsVisible = reprint == false && string.IsNullOrWhiteSpace(label) == false;
        SetTouchFieldVisible(PromptValue, reprint == false && printer == false && origin == false);
        PrinterBox.IsVisible = printer;
        OriginTargetBox.IsVisible = origin;
        ReprintPanel.IsVisible = reprint;
        PromptFrame.Classes.Set("bo_reprint_prompt", reprint);
        PromptOverlay.IsVisible = true;
    }

    /// <summary>
    /// TouchFields wraps TextBoxes in a DockPanel with a keyboard button; hide the whole row.
    /// </summary>
    private static void SetTouchFieldVisible(Control field, bool visible)
    {
        field.IsVisible = visible;
        if (field.Parent is DockPanel row && row.Classes.Contains("bo_touch_row"))
        {
            row.IsVisible = visible;
        }
    }

    private async Task OpenReprintPromptAsync(PosDocumentRow row)
    {
        _pendingReprintPrinter = null;
        _pendingPrintIds.Clear();
        _pendingPrintIds.Add(row.Id);
        OpenPrompt("reprint", string.Format(PreferenceLabels.Text("window_title_dialog_document_finance_print", "Doc.Nº: {0}"), row.Number), string.Empty);
        await BuildReprintOptionsAsync(row.Id);
    }

    private async Task BuildReprintOptionsAsync(Guid documentId)
    {
        ReprintCopyChecks.Children.Clear();
        var documents = AppComposition.Services?.GetService<IPosDocumentService>();
        var options = documents is null ? null : await documents.GetPrintDialogOptionsAsync(documentId);
        var copyCount = options?.PrintCopies ?? 1;
        var requestMotive = options?.PrintRequestMotive ?? true;
        var titles = new[]
        {
            PreferenceLabels.Text("global_print_copy_title1", "Original"),
            PreferenceLabels.Text("global_print_copy_title2", "Duplicado"),
            PreferenceLabels.Text("global_print_copy_title3", "Triplicado"),
            PreferenceLabels.Text("global_print_copy_title4", "Quadriplicado")
        };

        for (var index = 0; index < titles.Length; index++)
        {
            var enabled = index < copyCount;
            var box = new CheckBox
            {
                Content = titles[index],
                IsChecked = enabled,
                IsEnabled = enabled,
                Classes = { "bo_entity_input" }
            };
            if (index == 0)
            {
                // GTK: Original stays checked when Segunda via is off.
                box.IsCheckedChanged += (_, _) =>
                {
                    if (ReprintSecondCopy.IsChecked != true && box.IsChecked != true)
                    {
                        box.IsChecked = true;
                    }
                };
            }

            ReprintCopyChecks.Children.Add(box);
        }

        ReprintCopiesLabel.Text = PreferenceLabels.Text("global_print_copies", "Cópias");
        ReprintSecondCopy.Content = PreferenceLabels.Text("global_second_copy", "Segunda via");
        ReprintSecondCopy.IsVisible = requestMotive;
        ReprintSecondCopy.IsChecked = true;
        ReprintMotiveLabel.Text = PreferenceLabels.Text("global_reprint_original_motive", "Motivo da re-impressão do original");
        ReprintMotive.Text = string.Empty;
        ReprintSecondCopy.IsCheckedChanged -= OnReprintSecondCopyChanged;
        ReprintSecondCopy.IsCheckedChanged += OnReprintSecondCopyChanged;
        UpdateReprintMotiveState();
    }

    private void OnReprintSecondCopyChanged(object? sender, RoutedEventArgs e) => UpdateReprintMotiveState();

    private void UpdateReprintMotiveState()
    {
        var secondCopy = ReprintSecondCopy.IsVisible == false || ReprintSecondCopy.IsChecked == true;
        var needMotive = secondCopy == false;
        ReprintMotiveLabel.IsEnabled = needMotive;
        ReprintMotive.IsEnabled = needMotive;
        SetTouchFieldVisible(ReprintMotive, needMotive);
        ReprintMotiveLabel.IsVisible = needMotive;
        if (needMotive == false)
        {
            ReprintMotive.Text = string.Empty;
        }
    }

    private async void OnPromptConfirmClick(object? sender, RoutedEventArgs e)
    {
        var kind = _promptKind;
        var value = PromptValue.Text?.Trim() ?? string.Empty;
        var documents = AppComposition.Services?.GetService<IPosDocumentService>();
        if (documents is null || kind is null)
        {
            PromptOverlay.IsVisible = false;
            return;
        }

        if (kind == "reprint")
        {
            var documentId = _pendingPrintIds.FirstOrDefault();
            if (documentId == Guid.Empty)
            {
                ActionNotice.Text = "Selecione um documento.";
                _pendingReprintPrinter = null;
                PromptOverlay.IsVisible = false;
                return;
            }

            var copies = ReprintCopyChecks.Children.OfType<CheckBox>().Count(box => box.IsChecked == true && box.IsEnabled);
            if (copies < 1)
            {
                ActionNotice.Text = "Selecione pelo menos uma cópia.";
                return;
            }

            var secondCopy = ReprintSecondCopy.IsVisible == false || ReprintSecondCopy.IsChecked == true;
            var reason = ReprintMotive.Text?.Trim() ?? string.Empty;
            if (secondCopy == false && string.IsNullOrWhiteSpace(reason))
            {
                ActionNotice.Text = "Indique o motivo da reimpressão do original.";
                return;
            }

            PromptOverlay.IsVisible = false;
            Busy.Show("A imprimir...");
            try
            {
                var useA4 = await FrontOfficePrinting.ShouldUseA4PrintAsync(documentId);
                string? reprintError;
                if (useA4)
                {
                    var printer = _pendingReprintPrinter ?? PdfPrinterMemory.LastA4Printer();
                    _pendingReprintPrinter = null;
                    var (_, a4Error, cancelled) = await FrontOfficePrinting.TryReprintA4Async(
                        documentId, copies, reason, secondCopy, printer);
                    reprintError = a4Error;
                    if (cancelled)
                    {
                        ActionNotice.Text = string.Empty;
                        return;
                    }
                }
                else
                {
                    (_, reprintError) = await FrontOfficePrinting.TryReprintInvoiceAsync(documentId, copies, reason, secondCopy);
                }

                ActionNotice.Text = string.Empty;
                if (reprintError is null)
                {
                    var destination = useA4 ? "a impressora" : "a impressora térmica";
                    PrintUi.Success(this, $"{copies} cópia(s) enviada(s) para {destination}.");
                }
                else
                {
                    PrintUi.Error(this, reprintError);
                }
            }
            finally
            {
                Busy.Hide();
            }

            return;
        }

        if (kind == "origin")
        {
            if (_pendingOriginDocumentId is not Guid originId
                || OriginTargetBox.SelectedItem is not OriginTargetChoice choice
                || string.IsNullOrWhiteSpace(choice.Acronym))
            {
                ActionNotice.Text = "Selecione o tipo de documento a criar.";
                return;
            }

            PromptOverlay.IsVisible = false;
            _pendingOriginDocumentId = null;
            await OpenOriginNewDocumentAsync(originId, choice.Acronym);
            return;
        }

        PromptOverlay.IsVisible = false;

        if (kind == "print")
        {
            var printer = SelectedPromptPrinter();
            var rows = _rows.Where(row => _pendingPrintIds.Contains(row.Id)).ToList();
            if (string.IsNullOrWhiteSpace(printer) || rows.Count == 0)
            {
                ActionNotice.Text = "Selecione a impressora.";
                return;
            }

            if (rows.Count == 1 && await NeedsReprintDialogAsync(rows[0].Id))
            {
                PromptOverlay.IsVisible = false;
                await OpenReprintPromptAsync(rows[0]);
                _pendingReprintPrinter = printer;
                return;
            }

            await PrintRowsAsync(rows, printer);
            return;
        }

        if (kind != "cancel")
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(value))
        {
            ActionNotice.Text = "Indique o motivo da anulação.";
            return;
        }

        if (FocusedRow() is not PosDocumentRow row)
        {
            return;
        }

        var error = await documents.CancelDocumentAsync(row.Id, value);
        if (error is null)
        {
            DocumentListingRefresh.NotifyChanged(this);
            await ReloadAsync();
        }

        ActionNotice.Text = error ?? "Documento anulado.";
    }

    private void OnPromptCancelClick(object? sender, RoutedEventArgs e)
    {
        if (string.Equals(_promptKind, "reprint", StringComparison.Ordinal))
        {
            _pendingReprintPrinter = null;
        }

        _pendingOriginDocumentId = null;
        PromptOverlay.IsVisible = false;
    }

    private List<Guid> SelectedIds() => ChosenRows().Select(row => row.Id).ToList();

    private PosDocumentRow? FocusedRow()
    {
        if (DocumentGrid.SelectedItem is CheckedDocument item)
        {
            return item.Source;
        }

        return _rows.FirstOrDefault(row => _picked.Contains(row.Id));
    }

    private List<PosDocumentRow> ChosenRows()
    {
        var picked = _rows.Where(row => _picked.Contains(row.Id)).ToList();
        if (picked.Count > 0)
        {
            return picked;
        }

        return DocumentGrid.SelectedItems?.OfType<CheckedDocument>().Select(item => item.Source).ToList() ?? [];
    }

    private async void OnNewClick(object? sender, RoutedEventArgs e)
    {
        if (OfficeSurface.Find(this) is { } office)
        {
            await office.ShowNewDocumentAsync();
        }
    }

    private async void OnCopyClick(object? sender, RoutedEventArgs e)
    {
        if (FocusedRow() is not PosDocumentRow row)
        {
            ActionNotice.IsVisible = true;
            ActionNotice.Text = "Selecione um documento para copiar.";
            return;
        }

        await CopyDocumentAsync(row);
    }

    private async void OnRowCopyClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: CheckedDocument item })
        {
            return;
        }

        await CopyDocumentAsync(item.Source);
    }

    private async void OnRowUseAsOriginClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: CheckedDocument item })
        {
            return;
        }

        await UseAsOriginDocumentAsync(item.Source);
    }

    private async Task CopyDocumentAsync(PosDocumentRow row)
    {
        if (OfficeSurface.Find(this) is { } office)
        {
            await office.ShowNewDocumentAsync(copyFromDocumentId: row.Id);
        }
    }

    private async Task UseAsOriginDocumentAsync(PosDocumentRow row)
    {
        if (row.CanUseAsSource == false)
        {
            ActionNotice.IsVisible = true;
            ActionNotice.Text = "Este documento não pode ser usado como documento de origem.";
            return;
        }

        var targets = PosDocumentRules.ValidTargetTypesForSource(row.ResolvedType);
        if (targets.Count == 0)
        {
            ActionNotice.IsVisible = true;
            ActionNotice.Text = "Não existe um tipo de documento compatível com este documento de origem.";
            return;
        }

        // GTK GetDocumentTypeValidSourceDocuments: FT/FS/FR may parent NC or guias/working docs.
        // When more than one target exists, ask which document type to create.
        if (targets.Count == 1)
        {
            await OpenOriginNewDocumentAsync(row.Id, targets[0]);
            return;
        }

        await OpenOriginTargetPromptAsync(row, targets);
    }

    private async Task OpenOriginTargetPromptAsync(PosDocumentRow row, IReadOnlyList<string> targets)
    {
        _pendingOriginDocumentId = row.Id;
        OpenPrompt("origin", "Documento de origem", "Tipo de documento a criar");

        var documents = AppComposition.Services?.GetService<IPosDocumentService>();
        var allTypes = documents is null
            ? Array.Empty<PosDocumentTypeOption>()
            : await documents.ListDocumentTypesAsync();
        var byAcronym = allTypes
            .GroupBy(item => item.Acronym, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);

        var choices = new List<OriginTargetChoice>();
        foreach (var acronym in targets)
        {
            if (byAcronym.TryGetValue(acronym, out var option))
            {
                choices.Add(new OriginTargetChoice(option.Acronym, $"{option.Acronym} — {option.Designation}"));
            }
            else
            {
                choices.Add(new OriginTargetChoice(acronym, acronym));
            }
        }

        OriginTargetBox.ItemsSource = choices;
        OriginTargetBox.SelectedItem = choices.FirstOrDefault();
    }

    private async Task OpenOriginNewDocumentAsync(Guid documentId, string targetType)
    {
        if (OfficeSurface.Find(this) is { } office)
        {
            await office.ShowNewDocumentAsync(originFromDocumentId: documentId, originTargetType: targetType);
        }
    }

    private sealed record OriginTargetChoice(string Acronym, string Label)
    {
        public override string ToString() => Label;
    }

    private async void OnSendToAtClick(object? sender, RoutedEventArgs e)
    {
        if (FocusedRow() is not PosDocumentRow row)
        {
            ActionNotice.Text = "Selecione uma guia.";
            return;
        }

        var blocked = TransportSendBlock(row);
        if (blocked is not null)
        {
            ActionNotice.Text = blocked;
            return;
        }

        var documents = AppComposition.Services?.GetService<IPosDocumentService>();
        if (documents is null)
        {
            return;
        }

        ActionNotice.Text = "A comunicar a guia à AT…";
        var result = await documents.SendTransportDocumentToAtAsync(row.Id);
        if (result.Succeeded == false)
        {
            ActionNotice.Text = result.Message;
            return;
        }

        DocumentListingRefresh.NotifyChanged(this);
        await ReloadAsync();
        var path = await CreatePdfAsync(row);
        if (path is not null && OfficeSurface.Find(this) is { } office)
        {
            await office.ShowPdfAsync(path, row.Number, row.Id);
        }

        ActionNotice.Text = path is null
            ? $"{result.Message} Não foi possível abrir o PDF."
            : $"{result.Message} O PDF foi aberto com esse código.";
    }

    private static string? TransportSendBlock(PosDocumentRow row)
    {
        if (row.Status == "Rascunho")
        {
            return "Emita a guia antes de a comunicar à AT.";
        }

        if (row.Status == "Anulado")
        {
            return "Não é possível comunicar uma guia anulada.";
        }

        var token = row.Number.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        if (token is { Length: <= 3 } && PosDocumentRules.IsWayBill(token) == false)
        {
            return "Só as guias (GT, GR, GA, GC e GD) são comunicadas à AT.";
        }

        return null;
    }

    private async void OnOpenA4Click(object? sender, RoutedEventArgs e)
    {
        if (FocusedRow() is not PosDocumentRow row)
        {
            ActionNotice.Text = "Selecione um documento.";
            return;
        }

        await OpenPdfAsync(row);
    }

    private async void OnPrintClick(object? sender, RoutedEventArgs e)
    {
        var rows = ChosenRows();
        if (rows.Count == 0)
        {
            ActionNotice.Text = "Selecione um ou mais documentos.";
            return;
        }

        if (rows.Count == 1 && await NeedsReprintDialogAsync(rows[0].Id))
        {
            await OpenReprintPromptAsync(rows[0]);
            return;
        }

        await PrintRowsAsync(rows, null);
    }

    private async void OnPrintAsClick(object? sender, RoutedEventArgs e)
    {
        var rows = ChosenRows();
        if (rows.Count == 0)
        {
            ActionNotice.Text = "Selecione um ou mais documentos.";
            return;
        }

        var printers = InstalledPrinters();
        if (printers.Count == 0)
        {
            ActionNotice.Text = "Não há impressoras instaladas.";
            return;
        }

        _pendingPrintIds.Clear();
        _pendingPrintIds.AddRange(rows.Select(row => row.Id));
        PrinterBox.ItemsSource = printers;
        var thermalDocument = true;
        foreach (var row in rows)
        {
            if (await RowUsesTicketAsync(row) == false)
            {
                thermalDocument = false;
                break;
            }
        }
        var preferred = await FrontOfficePrinting.DefaultWindowsPrinterAsync(thermalDocument);
        var match = string.IsNullOrWhiteSpace(preferred)
            ? -1
            : printers.FindIndex(item => string.Equals(item, preferred, StringComparison.OrdinalIgnoreCase));
        PrinterBox.SelectedIndex = match >= 0 ? match : 0;
        OpenPrompt("print", "Imprimir como", "Impressora");
    }

    private async Task PrintRowsAsync(IReadOnlyList<PosDocumentRow> rows, string? printer)
    {
        Busy.Show("A imprimir...");
        var sent = 0;
        var thermal = 0;
        var cancelled = false;
        string? printError = null;
        try
        {
            var chosenIsThermal = string.IsNullOrWhiteSpace(printer) == false
                && await FrontOfficePrinting.NamesTerminalThermalPrinterAsync(printer);
            var scopes = AppComposition.Services?.GetService<IServiceScopeFactory>();
            var system = AppComposition.Services?.GetService<ISystemInformationService>();
            foreach (var row in rows)
            {
                if (scopes is not null)
                {
                    var circulation = await TransportGuideCirculationGate.TryGetRefusalForPortugalAsync(
                        scopes,
                        system,
                        row.Id);
                    if (circulation is not null)
                    {
                        printError ??= circulation;
                        continue;
                    }
                }

                var rowUsesThermal = await RowUsesTicketAsync(row)
                    && (string.IsNullOrWhiteSpace(printer) || chosenIsThermal);
                if (rowUsesThermal)
                {
                    var attempt = await PrintThermalDocumentAsync(row.Id);
                    if (FrontOfficePrinting.YieldsToPdfPrint(attempt) == false)
                    {
                        if (attempt.Error is null)
                        {
                            sent++;
                            thermal++;
                        }
                        else
                        {
                            printError ??= attempt.Error;
                        }

                        continue;
                    }
                }

                var path = await CreatePdfAsync(row);
                if (path is null)
                {
                    printError ??= "Não foi possível gerar o PDF.";
                    continue;
                }

                try
                {
                    var target = PreviewPrinter(printer);
                    await Task.Run(() =>
                    {
                        if (PdfWindowsPrint.PrintOrOpen(path, target) == false)
                        {
                            throw new InvalidOperationException("Não foi possível enviar o documento para a impressora.");
                        }
                    });

                    sent++;
                    var printSource = AppComposition.Services?.GetService<IThermalPrintSource>();
                    var wasPrinted = printSource is not null && await printSource.WasPrintedAsync(row.Id);
                    await FrontOfficePrinting.TryRegisterA4PrintAsync(row.Id, secondPrint: wasPrinted);
                }
                catch (PrintCancelledException)
                {
                    // The user cancelled the print dialog: stop the batch instead of asking again per document.
                    cancelled = true;
                    break;
                }
                catch (Exception exception)
                {
                    printError ??= exception.Message;
                }
            }

            if (string.IsNullOrWhiteSpace(printer) == false && chosenIsThermal == false)
            {
                PdfPrinterMemory.RememberA4(printer);
            }

            var destination = thermal == sent && sent > 0
                ? "a impressora térmica"
                : string.IsNullOrWhiteSpace(printer) ? (PdfPrinterMemory.LastA4Printer() ?? "a impressora") : printer;
            ActionNotice.Text = string.Empty;
            if (cancelled && sent == 0 && printError is null)
            {
                return;
            }

            if (sent == rows.Count && printError is null)
            {
                PrintUi.Success(this, $"{sent} documento(s) enviado(s) para {destination}.");
            }
            else
            {
                PrintUi.Warning(
                    this,
                    $"Enviados {sent} de {rows.Count} documentos."
                    + (printError is null ? string.Empty : $" {printError}"));
            }
        }
        finally
        {
            Busy.Hide();
        }
    }

    private static async Task<FrontOfficePrinting.ThermalPrintAttempt> PrintThermalDocumentAsync(Guid documentId)
    {
        if (await NeedsReprintDialogAsync(documentId))
        {
            // Already printed: caller must open the reprint dialog (copies + motive).
            return new FrontOfficePrinting.ThermalPrintAttempt(
                true,
                "Documento já impresso. Use Imprimir e indique o motivo da segunda via.",
                false);
        }

        return await FrontOfficePrinting.TryPrintInvoiceAsync(documentId);
    }

    private static async Task<bool> NeedsReprintDialogAsync(Guid documentId)
    {
        var source = AppComposition.Services?.GetService<IThermalPrintSource>();
        return source is not null && await source.WasPrintedAsync(documentId);
    }

    private static async Task<bool> RowUsesTicketAsync(PosDocumentRow row)
    {
        var documents = AppComposition.Services?.GetService<IPosDocumentService>();
        if (documents is not null)
        {
            return await documents.UsesTicketPaperAsync(row.Id);
        }

        return await FrontOfficePrinting.ShouldUseA4PrintAsync(row.ResolvedType) == false;
    }

    private string? SelectedPromptPrinter()
    {
        if (PrinterBox.SelectedItem is string selected && string.IsNullOrWhiteSpace(selected) == false)
        {
            return selected.Trim();
        }

        if (PrinterBox.SelectedIndex >= 0
            && PrinterBox.ItemsSource is System.Collections.IList items
            && PrinterBox.SelectedIndex < items.Count
            && items[PrinterBox.SelectedIndex] is string indexed
            && string.IsNullOrWhiteSpace(indexed) == false)
        {
            return indexed.Trim();
        }

        return null;
    }

    /// <summary>Same printer the PDF preview would send the A4 job to.</summary>
    private static string? PreviewPrinter(string? chosen)
    {
        if (string.IsNullOrWhiteSpace(chosen) == false)
        {
            return chosen.Trim();
        }

        var remembered = PdfPrinterMemory.LastA4Printer();
        if (string.IsNullOrWhiteSpace(remembered) == false)
        {
            return remembered;
        }

        return InstalledPrinters().FirstOrDefault();
    }

    private static List<string> InstalledPrinters()
    {
        try
        {
            return WindowsPrinters.Installed().ToList();
        }
        catch (Exception)
        {
            return [];
        }
    }

    private async void OnGridDoubleTapped(object? sender, RoutedEventArgs e)
    {
        if (e.Source is Visual visual && visual.FindAncestorOfType<Button>() is not null)
        {
            return;
        }

        var item = (e.Source as Visual)?.FindAncestorOfType<DataGridRow>()?.DataContext as CheckedDocument
            ?? DocumentGrid.SelectedItem as CheckedDocument;
        if (item is null)
        {
            return;
        }

        DocumentGrid.SelectedItem = item;
        await OpenRowAsync(item);
    }

    /// <summary>
    /// When true, Enter on the grid opens the single selected row. Off by default: the FrontOffice
    /// stops scanner capture while this listing is open, so a scan's Enter suffix would open a document.
    /// </summary>
    public bool OpenRowOnEnter { get; set; }

    private async void OnGridKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Home)
        {
            // Home is a real request to go to the top. Do not treat that as a stray snap.
            _documentScrollEdge = true;
            Dispatcher.UIThread.Post(() => _documentScrollEdge = false, DispatcherPriority.Background);
        }

        // Enter opens the selected row like a double-tap; buttons and checkboxes keep their own Enter.
        if (OpenRowOnEnter == false
            || e.Key != Key.Enter
            || e.KeyModifiers != KeyModifiers.None
            || e.Source is Button
            || (e.Source as Visual)?.FindAncestorOfType<Button>() is not null
            || DocumentGrid.SelectedItems.Count == 0
            || DocumentGrid.SelectedItem is not CheckedDocument item)
        {
            return;
        }

        e.Handled = true;
        // Several rows picked: swallow Enter so the grid does not move on and drop the multi-selection.
        if (DocumentGrid.SelectedItems.Count > 1)
        {
            return;
        }

        await OpenRowAsync(item);
    }

    private async Task OpenRowAsync(CheckedDocument item)
    {
        if (item.CanEdit)
        {
            await EditDraftAsync(item.Source);
            return;
        }

        await OpenPdfAsync(item.Source);
    }

    /// <summary>Moves keyboard focus into the listing so Tab does not start at the window chrome.</summary>
    public void FocusListing()
    {
        // Only the desktop grid takes focus; portrait cards get none, so no touch keyboard pops up.
        if (DocumentGrid.IsVisible)
        {
            DocumentGrid.Focus();
        }
    }

    private async void OnRowViewClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: CheckedDocument item })
        {
            return;
        }

        await OpenPdfAsync(item.Source);
    }

    private async void OnRowPrintClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: CheckedDocument item })
        {
            return;
        }

        if (await NeedsReprintDialogAsync(item.Source.Id))
        {
            await OpenReprintPromptAsync(item.Source);
            return;
        }

        await PrintRowsAsync(new[] { item.Source }, null);
    }

    private void OnChooseColumnsClick(object? sender, RoutedEventArgs e)
    {
        ColumnSearch.Text = string.Empty;
        _columnSnapshot.Clear();
        ColumnChecks.Children.Clear();
        var columns = ChoosableColumns().ToList();
        var selectAll = new CheckBox
        {
            Content = DocumentsListingText.SelectAll(),
            IsChecked = columns.All(column => column.IsVisible)
        };
        selectAll.IsCheckedChanged += OnSelectAllColumnsChanged;
        ColumnChecks.Children.Add(selectAll);
        foreach (var column in columns)
        {
            _columnSnapshot.Add((column, column.IsVisible));
            var box = new CheckBox
            {
                Content = column.Header?.ToString(),
                IsChecked = column.IsVisible,
                Tag = column,
                Classes = { "bo_doc_column_check" }
            };
            box.IsCheckedChanged += (_, _) => RefreshSelectAll();
            ColumnChecks.Children.Add(box);
        }

        ColumnChooser.IsVisible = true;
    }

    private void OnColumnSearchChanged(object? sender, TextChangedEventArgs e)
    {
        var term = ColumnSearch.Text?.Trim();
        foreach (var box in ColumnChecks.Children.OfType<CheckBox>())
        {
            if (box.Tag is not DataGridColumn)
            {
                continue;
            }

            var text = box.Content?.ToString() ?? string.Empty;
            box.IsVisible = string.IsNullOrEmpty(term) || TextSearch.Contains(text, term);
        }

        RefreshSelectAll();
    }

    private void OnSelectAllColumnsChanged(object? sender, RoutedEventArgs e)
    {
        if (_updatingColumnChecks || sender is not CheckBox selectAll)
        {
            return;
        }

        _updatingColumnChecks = true;
        var check = selectAll.IsChecked == true;
        foreach (var box in ColumnChecks.Children.OfType<CheckBox>())
        {
            if (box.IsVisible && box.Tag is DataGridColumn)
            {
                box.IsChecked = check;
            }
        }

        _updatingColumnChecks = false;
    }

    private void OnColumnsOkClick(object? sender, RoutedEventArgs e)
    {
        foreach (var box in ColumnChecks.Children.OfType<CheckBox>())
        {
            if (box.Tag is DataGridColumn column)
            {
                column.IsVisible = box.IsChecked == true;
            }
        }

        ColumnChooser.IsVisible = false;
    }

    private void OnColumnsCancelClick(object? sender, RoutedEventArgs e)
    {
        foreach (var (column, visible) in _columnSnapshot)
        {
            column.IsVisible = visible;
        }

        ColumnChooser.IsVisible = false;
    }

    private void RefreshSelectAll()
    {
        if (_updatingColumnChecks)
        {
            return;
        }

        var boxes = ColumnChecks.Children.OfType<CheckBox>().Where(box => box.IsVisible && box.Tag is DataGridColumn).ToList();
        if (ColumnChecks.Children.OfType<CheckBox>().FirstOrDefault(box => box.Tag is not DataGridColumn) is not CheckBox selectAll)
        {
            return;
        }

        _updatingColumnChecks = true;
        selectAll.IsChecked = boxes.Count > 0 && boxes.All(box => box.IsChecked == true);
        _updatingColumnChecks = false;
    }

    private IEnumerable<DataGridColumn> ChoosableColumns()
    {
        return DocumentGrid.Columns.Where(column => column.Header is string header && header.Length > 0);
    }

    private async Task<string?> CreatePdfAsync(PosDocumentRow row)
    {
        var service = AppComposition.Services?.GetService<IPosDocumentService>();
        if (service is null)
        {
            return null;
        }

        try
        {
            var path = await service.CreateA4FileAsync(row.Id);
            if (string.IsNullOrWhiteSpace(path))
            {
                ActionNotice.Text = "Não foi possível gerar o PDF.";
                return null;
            }

            return path;
        }
        catch (Exception)
        {
            ActionNotice.Text = "Não foi possível gerar o PDF.";
            return null;
        }
    }

    private async Task OpenPdfAsync(PosDocumentRow row)
    {
        var path = await CreatePdfAsync(row);
        if (path is null)
        {
            return;
        }

        ActionNotice.Text = string.Empty;
        if (OfficeSurface.Find(this) is { } office)
        {
            await office.ShowPdfAsync(path, row.Number, row.Id);
            return;
        }

        ActionNotice.Text = "Não foi possível abrir o documento.";
    }

    private Task LoadAsync() => _load.RunAsync(() => LoadCoreAsync());

    private void QueueSearch()
    {
        _searchDelay?.Cancel();
        _searchDelay = new CancellationTokenSource();
        var token = _searchDelay.Token;
        _ = SearchAfterPauseAsync(token);
    }

    private async Task SearchAfterPauseAsync(CancellationToken token)
    {
        try
        {
            await Task.Delay(400, token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if ((SearchBox.Text?.Trim() ?? string.Empty) == _loadedSearch)
        {
            return;
        }

        _page = 1;
        await LoadAsync();
    }

    private async Task LoadCoreAsync(bool background = false)
    {
        var services = AppComposition.Services;
        if (services is null)
        {
            return;
        }

        // Do not leave the empty-state label covering the spinner while a load is in flight.
        if (background == false)
        {
            EmptyLabel.IsVisible = false;
        }

        var generation = ++_loadGeneration;
        var start = Period.Start;
        var end = Period.End;
        if (end < start)
        {
            end = start;
            Period.SetRange(Period.Start, end);
        }

        var search = SearchBox.Text?.Trim();
        var selectedId = background && DocumentGrid.SelectedItem is CheckedDocument selected
            ? selected.Id
            : (Guid?)null;
        try
        {
            var page = await services.GetRequiredService<IPosDocumentService>().ListByPeriodAsync(
                start,
                end,
                _page,
                PageSize(),
                search,
                customerId: ListingFilters.CustomerId(CustomerBox),
                documentType: ListingFilters.TypeCode(TypeBox));
            if (generation != _loadGeneration)
            {
                return;
            }

            _rows.Clear();
            _rows.AddRange(page.Items);
            _page = Math.Max(1, page.Page);
            _totalPages = Math.Max(1, page.TotalPages);
            _loadedSearch = search ?? string.Empty;
            _picked.RemoveWhere(id => _rows.Exists(row => row.Id == id) == false);
            if (selectedId is Guid keepId)
                _picked.Add(keepId);
            _loadFailed = false;
            EmptyLabel.Text = DocumentsListingText.EmptyPeriod();
        }
        catch (Exception exception)
        {
            if (generation != _loadGeneration)
            {
                return;
            }

            if (background)
            {
                return;
            }

            _rows.Clear();
            _picked.Clear();
            _totalPages = 1;
            _loadFailed = true;
            EmptyLabel.Text = exception.Message;
        }

        if (background == false)
        {
            ActionNotice.Text = string.Empty;
        }

        ShowPage();
        if (selectedId is Guid restoreId
            && DocumentGrid.ItemsSource is IEnumerable<CheckedDocument> visible)
        {
            var match = visible.FirstOrDefault(row => row.Id == restoreId);
            if (match is not null)
                DocumentGrid.SelectedItem = match;
        }
    }

    private void GoToPage(int page)
    {
        var next = Math.Clamp(page, 1, Math.Max(1, _totalPages));
        if (next == _page)
        {
            return;
        }

        _page = next;
        _ = LoadAsync();
    }

    private void ShowPage()
    {
        var items = _rows
            .Select(row => new CheckedDocument(this, row, _picked.Contains(row.Id)))
            .ToList();
        // Swapping ItemsSource clears the grid selection; keep the checkbox picks instead of wiping them.
        // A real reload may go back to the top. Navigation must not.
        _documentScrollEdge = true;
        _documentScrollEdgeLayouts = 2;
        DocumentGrid.LayoutUpdated -= EndScrollReset;
        DocumentGrid.LayoutUpdated += EndScrollReset;
        _syncingSelection = true;
        try
        {
            DocumentGrid.ItemsSource = items;
        }
        finally
        {
            _syncingSelection = false;
        }

        CardList.ItemsSource = items;
        SyncGridSelectionFromPicks();
        PageLabel.Text = $"{_page} / {_totalPages}";
        EmptyLabel.IsVisible = _rows.Count == 0;
        if (_loadFailed == false
            && (string.IsNullOrEmpty(EmptyLabel.Text)
                || EmptyLabel.Text == DocumentsListingText.EmptyPeriod("pt-PT")
                || EmptyLabel.Text == DocumentsListingText.EmptyPeriod("en-US")
                || EmptyLabel.Text == DocumentsListingText.EmptyPeriod("fr-FR")
                || EmptyLabel.Text == DocumentsListingText.EmptyPeriod("es-ES")))
        {
            EmptyLabel.Text = DocumentsListingText.EmptyPeriod();
        }

        RefreshSelectionLabel();
        RefreshPickAll();
    }

    private List<PosDocumentRow> Filtered() => _rows;

    private async Task ExportAsync(bool excel)
    {
        Busy.Show("A exportar...");
        try
        {
            var columns = ChoosableColumns().Where(column => column.IsVisible).ToList();
            var headers = columns.Select(column => column.Header?.ToString() ?? string.Empty).ToList();
            var keys = columns.Select(ColumnExportKey).ToList();
            // Prefer the checkbox/grid selection; otherwise every row matching the same
            // period/filters as the grid (Period.Start/End — not StartDate/EndDate midnight).
            var source = DocumentsListingExport.ResolveRows(ChosenRows(), await AllMatchingAsync());
            var rows = source
                .Select(row => (IReadOnlyList<string>)DocumentsListingExport.BuildRow(row, keys))
                .ToList();
            await ListingFileExport.SaveAsync(TopLevel.GetTopLevel(this), "Documentos", excel, headers, rows);
        }
        finally
        {
            Busy.Hide();
        }
    }

    private static string ColumnExportKey(DataGridColumn column)
    {
        if (string.IsNullOrWhiteSpace(column.SortMemberPath) == false)
        {
            return column.SortMemberPath;
        }

        return column.Header?.ToString() ?? string.Empty;
    }

    private async Task<List<PosDocumentRow>> AllMatchingAsync()
    {
        var services = AppComposition.Services;
        if (services is null)
        {
            return _rows.ToList();
        }

        // Same bounds as LoadCoreAsync — StartDate/EndDate are midnight and drop the end day.
        var start = Period.Start;
        var end = Period.End;
        if (end < start)
        {
            end = start;
        }

        var search = SearchBox.Text?.Trim();
        var documents = services.GetRequiredService<IPosDocumentService>();
        var all = new List<PosDocumentRow>();
        for (var page = 1; page <= 40; page++)
        {
            var result = await documents.ListByPeriodAsync(
                start,
                end,
                page,
                50,
                search,
                customerId: ListingFilters.CustomerId(CustomerBox),
                documentType: ListingFilters.TypeCode(TypeBox));
            all.AddRange(result.Items);
            if (result.Items.Count == 0 || page >= result.TotalPages)
            {
                break;
            }
        }

        return all;
    }

    private int PageSize()
    {
        var text = (PageSizeBox.SelectedItem as ComboBoxItem)?.Content?.ToString();
        return int.TryParse(text, out var size) && size > 0 ? size : 20;
    }

    private int PageCount(int count)
    {
        var size = PageSize();
        return Math.Max(1, (int)Math.Ceiling(count / (double)size));
    }

    private void RefreshSelectionLabel()
    {
        var count = _rows.Count(row => _picked.Contains(row.Id));
        if (count == 0)
        {
            count = DocumentGrid.SelectedItems?.Count ?? 0;
        }

        SelectionLabel.Text = DocumentsListingText.SelectedCount(count);
    }

    private void RefreshPickAll()
    {
        var filtered = Filtered();
        var selected = filtered.Count(row => _picked.Contains(row.Id));
        _updatingPick = true;
        PickAll.IsChecked = filtered.Count == 0 || selected == 0
            ? false
            : selected == filtered.Count
                ? true
                : null;
        _updatingPick = false;
    }

    // The DataGrid zeroes its vertical scrollbar when a layout pass hides it or rebuilds rows.
    // That fires while arrowing or wheeling through the list. Put the thumb back unless the
    // user asked for the top (Home, dragging the bar) or the list was just reloaded.
    private void HookDocumentScroll()
    {
        if (_documentScroll is not null)
        {
            return;
        }

        _documentScroll = DocumentGrid.GetVisualDescendants()
            .OfType<Avalonia.Controls.Primitives.ScrollBar>()
            .FirstOrDefault(bar => bar.Name == "PART_VerticalScrollbar");
        if (_documentScroll is null)
        {
            return;
        }

        _documentScroll.AddHandler(PointerPressedEvent, (_, _) => _documentScrollPointer = true, RoutingStrategies.Tunnel);
        _documentScroll.AddHandler(PointerReleasedEvent, (_, _) => _documentScrollPointer = false, RoutingStrategies.Tunnel);
        _documentScroll.AddHandler(PointerCaptureLostEvent, (_, _) => _documentScrollPointer = false, RoutingStrategies.Tunnel);
        _documentScroll.ValueChanged += OnDocumentScrollValueChanged;
    }

    private void OnDocumentScrollValueChanged(object? sender, Avalonia.Controls.Primitives.RangeBaseValueChangedEventArgs e)
    {
        if (_documentScrollHold || _documentScroll is null)
        {
            return;
        }

        if (_documentScrollPointer || _documentScrollEdge || e.NewValue > 1 || e.OldValue < 150)
        {
            _documentScrollRestore = 0;
            return;
        }

        if (_documentScrollRestore > 2)
        {
            return;
        }

        var restore = e.OldValue;
        _documentScrollRestore++;
        Dispatcher.UIThread.Post(() =>
        {
            if (_documentScroll is null || _documentScrollPointer || _documentScrollEdge)
            {
                return;
            }

            if (_documentScroll.Value > 1 || _documentScroll.Maximum < 1)
            {
                return;
            }

            var value = Math.Min(restore, _documentScroll.Maximum);
            if (value <= 1)
            {
                return;
            }

            _documentScrollHold = true;
            try
            {
                _documentScroll.Value = value;
            }
            finally
            {
                _documentScrollHold = false;
            }
        }, DispatcherPriority.Background);
    }

    // -- Portrait layout --

    private void OnDocsLayoutUpdated(object? sender, EventArgs e)
    {
        HookDocumentScroll();
        RelayoutForViewport();
    }

    private void EndScrollReset(object? sender, EventArgs e)
    {
        if (--_documentScrollEdgeLayouts > 0)
        {
            return;
        }

        DocumentGrid.LayoutUpdated -= EndScrollReset;
        _documentScrollEdge = false;
    }

    private void RelayoutForViewport()
    {
        if (PortraitChrome.TryUpdate(this, ref _viewport, out _portrait) == false)
        {
            return;
        }

        MobileBar.IsVisible = _portrait;
        DesktopTools.IsVisible = _portrait == false;
        DocumentGrid.IsVisible = _portrait == false;
        CardList.IsVisible = _portrait;
        ActionBar.Classes.Set("bo_page_actions_compact", _portrait);
        PortraitChrome.FitToContent(PromptFrame, this, 520, minWidth: 360);
        if (_portrait == false)
        {
            FilterSheet.IsVisible = false;
            MoreSheet.IsVisible = false;
            RestoreDocFilters();
        }
    }

    private void OnMobileSearchChanged(object? sender, TextChangedEventArgs e)
    {
        SearchBox.Text = MobileSearchBox.Text;
        OnSearchChanged(sender, e);
    }

    private void OnMobileFilterClick(object? sender, RoutedEventArgs e)
    {
        _filtersHome ??= DocFilters.Parent as Panel;
        if (DocFilters.Parent is Panel parent)
        {
            parent.Children.Remove(DocFilters);
        }

        if (FilterSheetHost.Children.Contains(DocFilters) == false)
        {
            FilterSheetHost.Children.Add(DocFilters);
        }

        FilterSheet.IsVisible = true;
    }

    private void OnMobileFilterApplyClick(object? sender, RoutedEventArgs e)
    {
        OnFilterClick(sender, e);
        FilterSheet.IsVisible = false;
        RestoreDocFilters();
    }

    private void OnMobileFilterCloseClick(object? sender, RoutedEventArgs e)
    {
        FilterSheet.IsVisible = false;
        RestoreDocFilters();
    }

    private void RestoreDocFilters()
    {
        if (DocFilters.Parent != FilterSheetHost)
        {
            return;
        }

        FilterSheetHost.Children.Remove(DocFilters);
        _filtersHome?.Children.Insert(0, DocFilters);
        DockPanel.SetDock(DocFilters, Dock.Left);
    }

    private void OnMobileMoreClick(object? sender, RoutedEventArgs e)
    {
        MoreSheetHost.Children.Clear();
        MoreSheetHost.Children.Add(PortraitChrome.SheetButton("Novo", OnNewClick));
        MoreSheetHost.Children.Add(PortraitChrome.SheetButton("Copiar", OnCopyClick));
        MoreSheetHost.Children.Add(PortraitChrome.SheetButton("Editar", OnEditDraftClick));
        MoreSheetHost.Children.Add(PortraitChrome.SheetButton("Anular", OnCancelClick));
        MoreSheetHost.Children.Add(PortraitChrome.SheetButton("Imprimir", OnPrintClick));
        MoreSheetHost.Children.Add(PortraitChrome.SheetButton("Imprimir Como", OnPrintAsClick));
        if (SendToAtButton.IsVisible)
        {
            MoreSheetHost.Children.Add(PortraitChrome.SheetButton("AT", OnSendToAtClick));
        }
        MoreSheetHost.Children.Add(PortraitChrome.SheetButton("Abrir", OnOpenA4Click));
        MoreSheetHost.Children.Add(PortraitChrome.SheetButton("Email", OnEmailClick));
        MoreSheetHost.Children.Add(PortraitChrome.SheetButton(DocumentsListingText.Columns().TrimEnd(' ', '▾'), OnChooseColumnsClick));
        MoreSheetHost.Children.Add(PortraitChrome.SheetButton("Exportar Excel", OnExportExcelClick));
        MoreSheetHost.Children.Add(PortraitChrome.SheetButton("Exportar PDF", OnExportPdfClick));
        MoreSheet.IsVisible = true;
    }

    private void OnMobileMoreCloseClick(object? sender, RoutedEventArgs e)
        => MoreSheet.IsVisible = false;

    private async void OnCardTapped(object? sender, TappedEventArgs e)
    {
        if (CardList.SelectedItem is not CheckedDocument item)
        {
            return;
        }

        if (item.CanEdit)
        {
            await EditDraftAsync(item.Source);
            return;
        }

        await OpenPdfAsync(item.Source);
    }

    private sealed class CheckedDocument : INotifyPropertyChanged
    {
        private readonly DocumentsListing _owner;
        private bool _selected;

        public CheckedDocument(DocumentsListing owner, PosDocumentRow source, bool selected)
        {
            _owner = owner;
            Source = source;
            _selected = selected;
        }

        public PosDocumentRow Source { get; }

        public Guid Id => Source.Id;

        public bool IsSelected
        {
            get => _selected;
            set
            {
                if (_selected == value)
                {
                    return;
                }

                _selected = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
                _owner.OnRowPicked(Source.Id, value);
            }
        }

        public string DocumentDateText => Source.DocumentDateText;

        public string Number => Source.Number;

        public string Status => Source.Status;

        public string EntityName => Source.EntityName;

        public string TaxId => Source.TaxId;

        public string FinalTotalText => Source.FinalTotalText;

        public string PaidAmountText => Source.PaidAmountText;

        public string DebitAmountText => Source.DebitAmountText;

        public string AssociatedDocuments => Source.AssociatedDocuments;

        public bool CanEdit => Source.CanEdit;

        public bool CanView => Source.CanView;

        public bool CanPrint => Source.CanView;

        public bool CanCopy => true;

        public bool CanUseAsSource => Source.CanUseAsSource;

        // Bound tips — evaluated on bind and again when NotifyTipsChanged runs after culture change.
        public string CopyTip => DocumentsListingText.Tip("copy");

        public string OriginDocumentTip => DocumentsListingText.Tip("origin-document");

        public string ViewTip => DocumentsListingText.Tip("view");

        public string PrintTip => DocumentsListingText.Tip("print");

        public string EditTip => DocumentsListingText.Tip("edit");

        public void NotifyTipsChanged()
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CopyTip)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(OriginDocumentTip)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ViewTip)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(PrintTip)));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(EditTip)));
        }

        public void ApplySelected(bool selected)
        {
            if (_selected == selected)
            {
                return;
            }

            _selected = selected;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsSelected)));
        }

        public event PropertyChangedEventHandler? PropertyChanged;
    }
}
