using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using LogicPOS.App;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using LogicPOS.App.Hardware;
using LogicPOS.Core;
using LogicPOS.Core.BackOffice;
using LogicPOS.Core.Finance.Postal;
using LogicPOS.Core.FrontOffice;
using Microsoft.Extensions.DependencyInjection;

namespace LogicPOS.App.Views;

public partial class EntityListing : UserControl
{
    private readonly List<(string Key, Control Input, string Kind)> _inputs = new();
    private string _title = string.Empty;
    private string? _mode;
    private bool _showInactive;
    private Guid? _editingId;
    private string? _pendingAction;
    private string? _pendingRestorePath;
    private TaskCompletionSource<bool>? _deleteConfirm;
    private bool _fillingFilters;
    private bool _filtersRequested;
    private bool _articleFamilyFilterRequested;
    private Guid? _appliedCustomer;
    private Guid? _articleSubfamilyFilter;
    private Guid? _articleFamilyFilter;
    private string _importAction = string.Empty;
    private string _importFileName = string.Empty;
    private ExcelPreview.Sheet? _importSheet;
    private readonly ObservableCollection<ImportLine> _importRows = new();
    private bool _loadingModes;
    private bool _canEdit;
    private bool _updatingColumnChecks;
    private bool _vatBusy;
    private bool? _vatAutocomplete;
    private string? _notice;
    private string _columnSignature = string.Empty;
    private readonly List<ListingRow> _rows = new();
    private readonly ListingImageCache<Bitmap> _rowImages = new();
    private DispatcherTimer? _postalSearchTimer;
    private int _postalQuery;
    private int _receiptQuery;
    private ListingLoad _load = null!;
    private readonly Dictionary<string, string> _columnKeys = new(StringComparer.Ordinal);
    private readonly Dictionary<string, bool> _defaultVisible = new(StringComparer.Ordinal);
    private readonly List<(DataGridColumn Column, bool Visible)> _columnSnapshot = new();
    private static readonly string[] DateKeys = ["Date", "StartDate", "ReadingDate", "CreatedAt", "UpdatedAt", "EndDate"];
    private bool _portrait;
    private UiViewport _viewport;
    private readonly List<string> _cardKeys = new();
    private Panel? _dateFiltersHome;
    private Panel? _modeFieldHome;
    private int _modeFieldIndex = -1;
    private readonly List<(Button Header, Control Page, string? ShowWhen)> _articleTabs = new();
    private readonly List<(Control Block, string ShowWhen)> _articleFieldBlocks = new();
    private ContentControl? _articlePages;
    private readonly SemaphoreSlim _editorBuild = new(1, 1);
    private int _editorGeneration;
    private bool _isDeviceListing;
    private bool _deviceCanEdit;
    private bool _deviceCanDelete;

    private static readonly HashSet<string> DeviceTitles = new(StringComparer.Ordinal)
    {
        "Impressoras",
        "Dispositivos de Entrada",
        "Display de Cliente",
        "Balanças",
        "Terminais"
    };

    private static readonly Dictionary<string, string[]> DeviceMetaKeys = new(StringComparer.Ordinal)
    {
        ["Impressoras"] = ["PrinterTypeId", "NetworkName"],
        ["Dispositivos de Entrada"] = ["Type", "PortName"],
        ["Display de Cliente"] = ["PortName", "BaudRate"],
        ["Balanças"] = ["PortName", "BaudRate"],
        ["Terminais"] = ["HardwareId"]
    };

    public EntityListing()
    {
        InitializeComponent();
        EnglishUi.Apply(this);
        ListingFilters.EnableCustomerSearch(CustomerBox);
        _load = new ListingLoad(Busy);
        DocumentListingRefresh.Attach(this, ReloadAsync,
            () => _title == "Recibos" && _load.IsRunning == false,
            () => ReloadCoreAsync(background: true), () => _title == "Recibos");
        ListingNotice.BindToast(Notice, this, keepCountsInline: true, skipProgress: true);
        ListingNotice.BindToast(EditorNotice, this);
        ListingNotice.BindToast(BulkNotice, this);
        ListingNotice.BindToast(
            ImportNotice,
            this,
            keepInline: text => text.Contains("Selecione as que não quer importar", StringComparison.Ordinal));
        FiscalYearHost.Finished += OnFiscalYearFinished;
        ArticleSetupHost.Finished += OnArticleSetupFinished;
        FinalConsumerSetupHost.Finished += OnFinalConsumerSetupFinished;
        TableSetupHost.Finished += OnTableSetupFinished;
        PrinterSetupHost.Finished += OnPrinterSetupFinished;
        // No recycling: cards bake title/Tag from the row; recycled cells would show the wrong item.
        CardList.ItemTemplate = new FuncDataTemplate<ListingRow>((row, _) => BuildCard(row), false);
        AttachedToVisualTree += (_, _) =>
        {
            RelayoutForViewport();
            LayoutUpdated += OnListingLayoutUpdated;
        };
        DetachedFromVisualTree += (_, _) => LayoutUpdated -= OnListingLayoutUpdated;
        Period.PeriodChanged += (_, _) =>
        {
            if (DateFilters.IsVisible == false)
            {
                return;
            }

            // The statement needs the period on the server: opening and running balances depend on it.
            if (IsCurrentAccount(_title))
            {
                _ = ReloadAsync();
                return;
            }

            ApplyFilter();
        };
    }

    public event EventHandler? FiscalYearCompleted;

    public event EventHandler? ArticleSetupCompleted;

    public event EventHandler? FinalConsumerSetupCompleted;

    public event EventHandler? TableSetupCompleted;

    public event EventHandler? PrinterSetupCompleted;

    public event EventHandler? EntitySaved;

    /// <summary>Fired when an overlay opened from onboarding is closed without completing setup.</summary>
    public event EventHandler? OverlayDismissed;

    private bool _overlayOnly;

    private async void OnFiscalYearFinished(object? sender, string? message)
        => await FinishOnboardingOverlayAsync(
            FiscalYearOverlay,
            message,
            () => FiscalYearCompleted?.Invoke(this, EventArgs.Empty));

    private async void OnArticleSetupFinished(object? sender, string? message)
        => await FinishOnboardingOverlayAsync(
            ArticleSetupOverlay,
            message,
            () => ArticleSetupCompleted?.Invoke(this, EventArgs.Empty));

    private async void OnFinalConsumerSetupFinished(object? sender, string? message)
        => await FinishOnboardingOverlayAsync(
            FinalConsumerSetupOverlay,
            message,
            () => FinalConsumerSetupCompleted?.Invoke(this, EventArgs.Empty));

    private async void OnTableSetupFinished(object? sender, string? message)
        => await FinishOnboardingOverlayAsync(
            TableSetupOverlay,
            message,
            () => TableSetupCompleted?.Invoke(this, EventArgs.Empty));

    private async void OnPrinterSetupFinished(object? sender, string? message)
        => await FinishOnboardingOverlayAsync(
            PrinterSetupOverlay,
            message,
            () => PrinterSetupCompleted?.Invoke(this, EventArgs.Empty));

    private async Task FinishOnboardingOverlayAsync(Panel overlay, string? message, Action completed)
    {
        overlay.IsVisible = false;
        if (_overlayOnly == false)
        {
            await ReloadAsync();
        }

        Notice.Text = message ?? string.Empty;
        if (string.IsNullOrWhiteSpace(message) && _overlayOnly)
        {
            OverlayDismissed?.Invoke(this, EventArgs.Empty);
            return;
        }

        completed();
    }

    /// <summary>
    /// Hides the listing chrome so overlays can sit on top of the onboarding panel.
    /// </summary>
    public void SetOverlayOnly(bool overlayOnly)
    {
        _overlayOnly = overlayOnly;
        ListingSurface.IsVisible = overlayOnly == false;
        Background = overlayOnly ? Brushes.Transparent : null;
        Classes.Set("bo_listing_overlay_only", overlayOnly);
    }

    /// <summary>Opens the Novo editor overlay for the current listing page.</summary>
    public Task OpenNewEntityAsync() => EditAsync(null);

    /// <summary>Opens the editor overlay for an existing row on the current listing page.</summary>
    public Task OpenEditEntityAsync(Guid id) => EditAsync(id);

    public async Task OpenArticleSetupWizardAsync()
    {
        ArticleSetupOverlay.IsVisible = true;
        await ArticleSetupHost.ShowAsync();
    }

    public async Task OpenFinalConsumerSetupWizardAsync()
    {
        FinalConsumerSetupOverlay.IsVisible = true;
        await FinalConsumerSetupHost.ShowAsync();
    }

    public async Task OpenTableSetupWizardAsync()
    {
        TableSetupOverlay.IsVisible = true;
        await TableSetupHost.ShowAsync();
    }

    public async Task OpenPrinterSetupWizardAsync()
    {
        PrinterSetupOverlay.IsVisible = true;
        await PrinterSetupHost.ShowAsync();
    }

    public async Task ShowAsync(string title)
    {
        _title = title;
        _mode = null;
        _receiptQuery++;
        ReceiptRefreshButton.IsVisible = MobileReceiptRefreshButton.IsVisible = title == "Recibos";
        _picked.Clear();
        TitleText.Text = title;
        BackOfficePageIcons.Apply(TitleIcon, title);
        SearchBox.Text = string.Empty;
        Notice.Text = string.Empty;
        ResetDates();
        DateFilters.IsVisible = UsesDateFilter(title) || IsArticlesListingTitle(title);
        Period.IsVisible = UsesDateFilter(title);
        CustomerFilterField.IsVisible = UsesCustomerFilter(title);
        ArticleFamilyFilterField.IsVisible = IsArticlesListingTitle(title);
        if (UsesCustomerFilter(title))
        {
            ResetCustomerFilter();
            EnsureCustomerFilter();
        }

        if (IsArticlesListingTitle(title))
        {
            ResetArticleFamilyFilter();
            EnsureArticleFamilyFilter();
            _showInactive = false;
            _mode = "Ativo";
            SyncShowDisabledButton();
            ShowDisabledButton.IsVisible = true;
        }
        else
        {
            ShowDisabledButton.IsVisible = false;
            ArticleFamilyFilterHost.Content = null;
            _articleFamilyFilterRequested = false;
            _articleSubfamilyFilter = null;
            _articleFamilyFilter = null;
        }

        _isDeviceListing = DeviceTitles.Contains(title);
        CatalogImportButton.IsVisible = title is "Artigos" or "Clientes";
        ApplyListingChromeVisibility();

        await ReloadAsync();
    }

    private static bool IsArticlesListingTitle(string title)
        => title is "Artigos" or "Articles";

    /// <summary>Opens the fiscal-year wizard overlay (same as «Criar ano fiscal»).</summary>
    public async Task OpenFiscalYearWizardAsync()
    {
        FiscalYearOverlay.IsVisible = true;
        await FiscalYearHost.ShowAsync();
    }

    private static bool IsCurrentAccount(string? title) => title == "Conta corrente";

    private static bool UsesCustomerFilter(string? title) => title is "Recibos" or "Conta corrente";

    private static bool UsesDateFilter(string title)
        => title is "Recibos" or "Emissão Recibos" or "Gestão de Stocks" or "Conta corrente" or "Registo de alterações" or "Séries";

    private IBackOfficeListingService? Service => AppComposition.Services?.GetService<IBackOfficeListingService>();

    private void OnSearchClick(object? sender, RoutedEventArgs e)
    {
        if (_title == "Códigos-postais")
        {
            ReloadPostalNow();
            return;
        }

        ApplyFilter();
    }

    private void OnSearchChanged(object? sender, TextChangedEventArgs e)
    {
        if (_title == "Códigos-postais")
        {
            SchedulePostalSearch();
            return;
        }

        ApplyFilter();
    }

    private void SchedulePostalSearch()
    {
        _postalSearchTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(280) };
        _postalSearchTimer.Stop();
        _postalSearchTimer.Tick -= OnPostalSearchTick;
        _postalSearchTimer.Tick += OnPostalSearchTick;
        _postalSearchTimer.Start();
    }

    private async void OnPostalSearchTick(object? sender, EventArgs e)
    {
        _postalSearchTimer?.Stop();
        await ReloadAsync();
    }

    private void ReloadPostalNow()
    {
        _postalSearchTimer?.Stop();
        _ = ReloadAsync();
    }

    private async void OnClearFilterClick(object? sender, RoutedEventArgs e)
    {
        SearchBox.Text = string.Empty;
        ResetDates();
        if (UsesCustomerFilter(_title))
        {
            ResetCustomerFilter();
            await ReloadAsync();
            return;
        }

        if (IsArticlesListing())
        {
            ResetArticleFamilyFilter();
            EnsureArticleFamilyFilter();
            ApplyFilter();
            return;
        }

        if (_title == "Códigos-postais")
        {
            return;
        }

        ApplyFilter();
    }

    private async void OnResetClick(object? sender, RoutedEventArgs e)
    {
        SearchBox.Text = string.Empty;
        ResetDates();
        ResetCustomerFilter();
        if (IsArticlesListing())
        {
            ResetArticleFamilyFilter();
            EnsureArticleFamilyFilter();
            _showInactive = false;
            _mode = "Ativo";
            SyncShowDisabledButton();
        }

        RestoreColumns();
        await ReloadAsync();
    }

    private void OnFilterClick(object? sender, RoutedEventArgs e) => ApplyFilter();

    private void ResetDates()
    {
        var year = DefaultPeriods.Year(DateTime.Today);
        Period.SetRange(year.Start, year.End);
    }

    private void OnCustomerFilterChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_fillingFilters || UsesCustomerFilter(_title) == false || CustomerFilterField.IsVisible == false)
        {
            return;
        }

        var next = ListingFilters.CustomerId(CustomerBox);
        if (next == _appliedCustomer)
        {
            return;
        }

        _appliedCustomer = next;
        _ = ReloadAsync();
    }

    private void EnsureCustomerFilter()
    {
        if (_filtersRequested)
        {
            return;
        }

        _filtersRequested = true;
        _ = LoadCustomerFilterAsync();
    }

    private async Task LoadCustomerFilterAsync()
    {
        try
        {
            var customers = await ListingFilters.CustomersAsync();
            _fillingFilters = true;
            CustomerBox.ItemsSource = customers;
            ListingFilters.SelectEveryone(CustomerBox);
            _appliedCustomer = null;
        }
        catch (Exception exception)
        {
            Notice.Text = exception.Message;
        }
        finally
        {
            _fillingFilters = false;
        }
    }

    private void ResetCustomerFilter()
    {
        _fillingFilters = true;
        ListingFilters.SelectEveryone(CustomerBox);
        _appliedCustomer = null;
        _fillingFilters = false;
    }

    private void EnsureArticleFamilyFilter()
    {
        if (_articleFamilyFilterRequested)
            return;

        _articleFamilyFilterRequested = true;
        _ = LoadArticleFamilyFilterAsync();
    }

    private async Task LoadArticleFamilyFilterAsync()
    {
        var service = Service;
        if (service is null)
            return;

        try
        {
            var groups = await service.LookupAsync("Subfamílias");
            _fillingFilters = true;
            _articleSubfamilyFilter = null;
            _articleFamilyFilter = null;
            ArticleFamilyFilterHost.Content = new ArticleSubfamilyPicker(
                groups,
                "",
                false,
                selected =>
                {
                    _articleSubfamilyFilter = selected?.Id;
                    _articleFamilyFilter = selected?.FamilyId;
                    ApplyFilter();
                },
                showFamilyIcon: true);
        }
        catch (Exception exception)
        {
            Notice.Text = exception.Message;
        }
        finally
        {
            _fillingFilters = false;
        }
    }

    private void ResetArticleFamilyFilter()
    {
        _articleSubfamilyFilter = null;
        _articleFamilyFilter = null;
        if (ArticleFamilyFilterHost.Content is ArticleSubfamilyPicker)
            ArticleFamilyFilterHost.Content = null;

        _articleFamilyFilterRequested = false;
    }

    private async void OnExportExcelClick(object? sender, RoutedEventArgs e)
    {
        if (_title == "Artigos")
        {
            await ExecuteAsync("export-articles", null, null);
            return;
        }

        if (_title == "Clientes")
        {
            await ExecuteAsync("export-customers", null, null);
            return;
        }

        await ExportAsync(true);
    }

    private async void OnCatalogImportClick(object? sender, RoutedEventArgs e) =>
        await ImportAsync(_title == "Clientes" ? "import-customers" : "import-articles");

    private async void OnExportPdfClick(object? sender, RoutedEventArgs e) => await ExportAsync(false);

    private async void OnShowDisabledClick(object? sender, RoutedEventArgs e)
    {
        _showInactive = _showInactive == false;
        _mode = _showInactive ? "Inativo" : "Ativo";
        SyncShowDisabledButton();
        await ReloadAsync();
    }

    private void SyncShowDisabledButton()
    {
        ShowDisabledLabel.Text = _showInactive ? "Ocultar Desativados" : "Mostrar Desativados";
        ToolTip.SetTip(ShowDisabledButton, PreferenceLabels.Get("global_record_disabled", null));
    }

    private async void OnModeChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_loadingModes)
        {
            return;
        }

        _mode = ModeBox.SelectedItem as string;
        await ReloadAsync();
    }

    private async void OnGridDoubleTapped(object? sender, RoutedEventArgs e)
    {
        if (e.Source is Visual visual && visual.FindAncestorOfType<Button>() is not null)
        {
            return;
        }

        // Prefer the tapped row (portal Syncfusion RecordDoubleClick / RowData), then selection.
        var row = (e.Source as Visual)?.FindAncestorOfType<DataGridRow>()?.DataContext as ListingRow
            ?? Grid.SelectedItem as ListingRow;
        if (row is null)
        {
            return;
        }

        Grid.SelectedItem = row;

        if (ShowsDocument)
        {
            await OpenListedDocumentAsync(row);
            return;
        }

        if (_canEdit)
        {
            await EditAsync(row.Id);
        }
    }

    private bool ShowsDocument => _title == "Recibos";

    private async Task OpenListedDocumentAsync(ListingRow row)
    {
        var path = await ResolveListedDocumentPdfAsync(row);
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        Notice.Text = string.Empty;
        if (OfficeSurface.Find(this) is { } office)
        {
            var title = string.IsNullOrWhiteSpace(row["Number"]) ? row["RefNo"] : row["Number"];
            await office.ShowPdfAsync(path, title);
        }
    }

    private async Task PrintListedDocumentAsync(ListingRow row)
    {
        var path = await ResolveListedDocumentPdfAsync(row);
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        await PrintUi.RunAsync(this, Busy, async () =>
        {
            await Task.Run(() =>
            {
                if (PdfWindowsPrint.PrintOrOpen(path) == false)
                {
                    throw new InvalidOperationException("Não foi possível enviar o documento para a impressora.");
                }
            });
        });
        Notice.Text = string.Empty;
    }

    private async Task<string?> ResolveListedDocumentPdfAsync(ListingRow row)
    {
        var service = Service;
        if (service is null || row.Id == Guid.Empty)
        {
            Notice.Text = "Selecione o documento.";
            return null;
        }

        var result = await service.RunActionAsync("view-receipt", row.Id, null);
        if (result.Succeeded && string.IsNullOrWhiteSpace(result.Message) == false && File.Exists(result.Message))
        {
            return result.Message;
        }

        Notice.Text = result.Error ?? "Não foi possível abrir o documento.";
        return null;
    }

    private async void OnReceiptRefreshClick(object? sender, RoutedEventArgs e) => await ReloadAsync();

    private Task ReloadAsync() => _load.RunAsync(() => ReloadCoreAsync());

    private async Task ReloadCoreAsync(bool background = false)
    {
        var service = Service;
        if (service is null)
        {
            Notice.Text = "A aplicação ainda não está ligada à base de dados.";
            return;
        }

        var title = _title;
        var receipts = title == "Recibos";
        var receiptQuery = receipts ? ++_receiptQuery : 0;
        try
        {
            var postal = title == "Códigos-postais";
            var generation = postal ? ++_postalQuery : 0;
            var snapshot = await service.QueryAsync(
                title,
                postal ? SearchBox.Text : null,
                _mode,
                customerId: UsesCustomerFilter(title) ? ListingFilters.CustomerId(CustomerBox) : null,
                periodStart: IsCurrentAccount(title) ? Period.StartDate : null,
                periodEnd: IsCurrentAccount(title) ? Period.EndDate : null);
            if ((postal && generation != _postalQuery) || (receipts && receiptQuery != _receiptQuery))
            {
                return;
            }
            var selectedReceiptId = background && Grid.SelectedItem is ListingRow selected ? selected.Id : (Guid?)null;
            _canEdit = snapshot.CanEdit;
            _deviceCanEdit = snapshot.CanEdit;
            _deviceCanDelete = snapshot.CanDelete;
            _notice = snapshot.Notice;
            TitleText.Text = snapshot.Title;
            _rowImages.Clear();
            _rows.Clear();
            _rows.AddRange(snapshot.Rows);
            BindModes(snapshot.Modes);
            BindActions(snapshot);
            BindColumns(snapshot);
            ApplyFilter();
            if (selectedReceiptId is Guid receiptId && Grid.ItemsSource is IEnumerable<ListingRow> visibleRows)
            {
                Grid.SelectedItem = visibleRows.FirstOrDefault(row => row.Id == receiptId);
            }
        }
        catch (Exception exception)
        {
            if (background == false && (receipts == false || receiptQuery == _receiptQuery))
            {
                Notice.Text = exception.Message;
            }
        }
    }

    private void BindModes(IReadOnlyList<string> modes)
    {
        if (IsArticlesListing())
        {
            ModeBox.IsVisible = false;
            ArticleStatusFilterField.IsVisible = false;
            ShowDisabledButton.IsVisible = true;
            SyncShowDisabledButton();
            return;
        }

        ShowDisabledButton.IsVisible = false;
        var visible = modes.Count > 0;
        ModeBox.IsVisible = visible;
        ArticleStatusFilterField.IsVisible = visible;
        if (visible == false)
        {
            return;
        }

        _loadingModes = true;
        ModeBox.ItemsSource = modes;
        ModeBox.SelectedItem = string.IsNullOrEmpty(_mode) ? modes[0] : _mode;
        _mode = ModeBox.SelectedItem as string;
        _loadingModes = false;
    }

    private void BindActions(ListingSnapshot snapshot)
    {
        ActionBar.Children.Clear();
        CreateBar.Children.Clear();
        var fiscalYear = _title == "Abertura de ano fiscal";
        if (snapshot.CanCreate || fiscalYear)
        {
            var label = fiscalYear ? "Criar ano fiscal" : "Novo";
            var content = new StackPanel { Classes = { "bo_doc_action_content" } };
            content.Children.Add(new Avalonia.Svg.Skia.Svg(new Uri("avares://LogicPOS.App/"))
            {
                Classes = { "bo_doc_action_icon" },
                Path = "avares://LogicPOS.App/Assets/Images/Listing/botao_novo_w.svg"
            });
            content.Children.Add(new TextBlock { Classes = { "bo_doc_action_text" }, Text = label });
            var create = new Button { Classes = { "bo_page_action" }, Content = content };
            ToolTip.SetTip(create, label);
            create.Click += async (_, _) =>
            {
                if (fiscalYear)
                {
                    FiscalYearOverlay.IsVisible = true;
                    await FiscalYearHost.ShowAsync();
                    return;
                }

                await EditAsync(null);
            };
            CreateBar.Children.Add(create);
        }

        foreach (var action in snapshot.Actions)
        {
            var key = action.Key;
            var button = new Button
            {
                Classes = { "bo_page_action" },
                Content = ActionButtonContent(action.Label, IconForAction(key))
            };
            ToolTip.SetTip(button, action.Label);
            button.Click += async (_, _) => await RunActionAsync(key);
            ActionBar.Children.Add(button);
        }

        if (snapshot.CanEdit && BulkEditable)
        {
            ActionBar.Children.Add(BulkEditButton());
        }
    }

    private static Control ActionButtonContent(string label, string? iconPath)
    {
        var content = new StackPanel { Classes = { "bo_doc_action_content" } };
        if (string.IsNullOrWhiteSpace(iconPath) == false)
        {
            if (iconPath.EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
            {
                content.Children.Add(new Avalonia.Svg.Skia.Svg(new Uri("avares://LogicPOS.App/"))
                {
                    Classes = { "bo_doc_action_icon" },
                    Path = iconPath
                });
            }
            else
            {
                content.Children.Add(new Image
                {
                    Classes = { "bo_doc_action_icon" },
                    Source = new Bitmap(Avalonia.Platform.AssetLoader.Open(new Uri(iconPath)))
                });
            }
        }

        content.Children.Add(new TextBlock { Classes = { "bo_doc_action_text" }, Text = label });
        return content;
    }

    private static string? IconForAction(string key)
        => key switch
        {
            "export-saft" or "saft-year" or "saft-month" or "saft-period"
                => "avares://LogicPOS.App/Assets/Images/BackOffice/Menu/menu_exportacao_saft_anual.svg",
            "register-at"
                => "avares://LogicPOS.App/Assets/Images/Documents/botao_email_w.svg",
            "request-agt" or "request-series"
                => "avares://LogicPOS.App/Assets/Images/BackOffice/Menu/menu_informacoes_fiscais_series_documentos.svg",
            "undo-receipt"
                => "avares://LogicPOS.App/Assets/Images/Documents/botao_anular_w.svg",
            "backup" or "restore"
                => "avares://LogicPOS.App/Assets/Images/Documents/botao_ver_w.svg",
            "import-articles" or "import-customers"
                => "avares://LogicPOS.App/Assets/Images/Listing/botao_novo_w.svg",
            "export-articles" or "export-customers"
                => "avares://LogicPOS.App/Assets/Images/BackOffice/Menu/menu_exportacao.svg",
            "open-session" or "close-session" or "cash-in" or "cash-out"
                => "avares://LogicPOS.App/Assets/Images/Pos/Payments/icon_window_payments.png",
            "stock-in" or "stock-out"
                => "avares://LogicPOS.App/Assets/Images/BackOffice/Menu/menu_artigos_gestao_stocks.svg",
            "emit-receipt"
                => "avares://LogicPOS.App/Assets/Images/BackOffice/Menu/menu_dashboard_emissao_recibos.svg",
            "agt-consult"
                => "avares://LogicPOS.App/Assets/Images/Documents/botao_ver_w.svg",
            _ => null
        };

    private void BindColumns(ListingSnapshot snapshot)
    {
        var picks = snapshot.CanEdit && BulkEditable;
        var signature = string.Join("|", snapshot.Columns.Select(column => column.Key)) + snapshot.CanEdit + snapshot.CanDelete + ShowsDocument + picks;
        if (signature == _columnSignature)
        {
            return;
        }

        _columnSignature = signature;
        _columnKeys.Clear();
        _defaultVisible.Clear();
        _cardKeys.Clear();
        Grid.Columns.Clear();
        _pickAll = null;
        var imageFirst = IsArticlesListing() && snapshot.Columns.FirstOrDefault()?.Key == "ButtonImage";
        if (picks && imageFirst == false)
        {
            Grid.Columns.Add(PickColumn());
        }

        var starred = false;
        foreach (var column in snapshot.Columns)
        {
            var source = column.Header ?? string.Empty;
            var title = UiCaption.Display(source);
            if (column.Key == "ButtonImage")
            {
                Grid.Columns.Add(ThumbnailColumn(title));
                RememberColumn(source, title, column.Key, column.Visible);
                if (picks && imageFirst)
                {
                    Grid.Columns.Add(PickColumn());
                }

                continue;
            }

            var fixedDate = IsCurrentAccount(_title) && column.Key == "Date";
            var flexible = starred == false && (column.Key is "Designation" or "Name" or "Message" or "Notes" or "Value"
                || (IsCurrentAccount(_title) && column.Key == "RelatedDocuments"));
            if (flexible)
            {
                starred = true;
            }

            var titleWidth = fixedDate ? 120 : Math.Max(120, title.Length * 8 + 64);
            var headerBlock = new TextBlock
            {
                Text = title,
                TextTrimming = TextTrimming.CharacterEllipsis,
                TextWrapping = TextWrapping.NoWrap
            };
            ToolTip.SetTip(headerBlock, UiCaption.Display(ListingLabelTips.Tooltip(source)));
            Grid.Columns.Add(new DataGridTextColumn
            {
                Header = headerBlock,
                Binding = new Binding($"[{column.Key}]"),
                IsVisible = column.Visible,
                MinWidth = titleWidth,
                MaxWidth = flexible ? double.PositiveInfinity : Math.Max(280, titleWidth),
                Width = flexible
                    ? new DataGridLength(1, DataGridLengthUnitType.Star)
                    : fixedDate
                        ? new DataGridLength(120)
                        : new DataGridLength(1, DataGridLengthUnitType.Auto)
            });
            RememberColumn(source, title, column.Key, column.Visible);
            if (column.Visible && _cardKeys.Count < 3)
            {
                _cardKeys.Add(column.Key);
            }
        }

        if (starred == false && Grid.Columns.Count > 0)
        {
            Grid.Columns[0].Width = new DataGridLength(1, DataGridLengthUnitType.Star);
            Grid.Columns[0].MaxWidth = double.PositiveInfinity;
        }

        if (ShowsDocument)
        {
            Grid.Columns.Add(ActionColumn("avares://LogicPOS.App/Assets/Images/Documents/botao_ver_b.svg", "Ver", row => _ = OpenListedDocumentAsync(row), _ => true));
            Grid.Columns.Add(ActionColumn("avares://LogicPOS.App/Assets/Images/Documents/botao_imprimir_b.svg", "Imprimir", row => _ = PrintListedDocumentAsync(row), _ => true));
        }

        if (snapshot.CanEdit)
        {
            Grid.Columns.Add(ActionColumn("avares://LogicPOS.App/Assets/Images/Documents/botao_editar_b.svg", "Editar", row => _ = EditAsync(row.Id), _ => true));
        }

        if (snapshot.CanDelete)
        {
            Grid.Columns.Add(ActionColumn("avares://LogicPOS.App/Assets/Images/Documents/botao_eliminar_b.svg", "Eliminar", row => _ = DeleteAsync(row), row => row.CanDelete));
        }
    }

    private DataGridTemplateColumn ThumbnailColumn(string header)
    {
        return new DataGridTemplateColumn
        {
            Header = header,
            CanUserSort = false,
            CanUserReorder = false,
            MinWidth = 52,
            MaxWidth = 52,
            Width = new DataGridLength(52),
            IsVisible = true,
            CellTemplate = new FuncDataTemplate<ListingRow>((_, _) =>
            {
                var image = new Image
                {
                    Classes = { "bo_listing_thumb" },
                    Width = 30,
                    Height = 30,
                    Stretch = Stretch.Uniform
                };
                var frame = new Border
                {
                    Classes = { "bo_listing_thumb_frame" },
                    Child = image,
                    ClipToBounds = true
                };
                async void Apply()
                {
                    image.Source = null;
                    if (frame.DataContext is not ListingRow row) return;
                    if (HasInlineImage(row) == false && AppComposition.Services?.GetService<IPosCatalogService>() is null)
                    {
                        return;
                    }

                    var bitmap = await _rowImages.GetOrLoadAsync(row.Id, _ => LoadListingImageAsync(row));
                    if (!ReferenceEquals(frame.DataContext, row)) return;
                    image.Source = bitmap;
                }

                frame.DataContextChanged += (_, _) => Apply();
                Apply();
                return frame;
            }, false)
        };
    }

    private static DataGridTemplateColumn ActionColumn(string icon, string tip, Action<ListingRow> click, Func<ListingRow, bool> enabled)
    {
        return new DataGridTemplateColumn
        {
            Header = string.Empty,
            CanUserSort = false,
            CanUserReorder = false,
            MinWidth = 36,
            MaxWidth = 36,
            Width = new DataGridLength(36),
            // No recycling: recycled cells would keep the previous row in the click closure.
            CellTemplate = new FuncDataTemplate<ListingRow>((row, _) =>
            {
                var button = new Button { Classes = { "bo_doc_icon_button" }, IsEnabled = enabled(row) };
                ToolTip.SetTip(button, UiCaption.Display(ListingLabelTips.Tooltip(tip)));
                button.Content = new Avalonia.Svg.Skia.Svg(new Uri("avares://LogicPOS.App/"))
                {
                    Classes = { "bo_doc_row_icon" },
                    Path = icon
                };
                button.Click += (_, _) =>
                {
                    var current = button.DataContext as ListingRow
                        ?? button.FindAncestorOfType<DataGridRow>()?.DataContext as ListingRow
                        ?? row;
                    if (enabled(current))
                    {
                        click(current);
                    }
                };
                return button;
            }, false)
        };
    }

    private void ApplyFilter()
    {
        var term = SearchBox.Text?.Trim();
        var rows = _rows.Where(InDateRange).Where(MatchesArticleFamilyFilter).Where(row =>
            string.IsNullOrEmpty(term) || row.Values.Values.Any(value => TextSearch.Contains(value, term))).ToList();
        Grid.ItemsSource = rows;
        CardList.ItemsSource = rows;
        if (_isDeviceListing)
        {
            PopulateDeviceCards(rows);
        }

        var keepNotice = _notice is not null && rows.Count == _rows.Count
            && (string.IsNullOrEmpty(term) || _title == "Códigos-postais");
        Notice.Text = keepNotice ? _notice! : $"{rows.Count} registo(s)";
        RefreshPickAll();
    }

    private bool MatchesArticleFamilyFilter(ListingRow row)
    {
        if (IsArticlesListing() == false)
            return true;

        if (_articleSubfamilyFilter is Guid subfamilyId && subfamilyId != Guid.Empty)
        {
            return row.Values.TryGetValue("SubfamilyOid", out var raw)
                && Guid.TryParse(raw, out var rowSubfamily)
                && rowSubfamily == subfamilyId;
        }

        if (_articleFamilyFilter is Guid familyId && familyId != Guid.Empty)
        {
            return row.Values.TryGetValue("FamilyOid", out var raw)
                && Guid.TryParse(raw, out var rowFamily)
                && rowFamily == familyId;
        }

        return true;
    }

    private bool InDateRange(ListingRow row)
    {
        if (DateFilters.IsVisible == false)
        {
            return true;
        }

        var start = Period.Start;
        var end = Period.End;
        if (end < start)
        {
            (start, end) = (end, start);
        }

        foreach (var key in DateKeys)
        {
            if (row.Values.TryGetValue(key, out var text) == false || string.IsNullOrWhiteSpace(text))
            {
                continue;
            }

            if (UiDateTimeFormat.TryParsePeriod(text, out var date))
            {
                // Unset audit dates deserialize as year 1 and must not hide a row that was just saved.
                if (date.Year < 1900)
                {
                    continue;
                }

                return DefaultPeriods.Includes(start, end, date);
            }
        }

        return true;
    }

    private void RememberColumn(string source, string title, string key, bool visible)
    {
        _columnKeys[source] = key;
        _defaultVisible[source] = visible;
        if (string.Equals(source, title, StringComparison.Ordinal) == false)
        {
            _columnKeys[title] = key;
            _defaultVisible[title] = visible;
        }
    }

    /// <summary>Retitles grid headers after the UI culture changes, and keeps export keys aligned.</summary>
    internal void ApplyColumnCulture()
    {
        foreach (var column in Grid.Columns)
        {
            switch (column.Header)
            {
                case TextBlock block:
                    Retitle(block.Text, next =>
                    {
                        block.Text = next;
                        ToolTip.SetTip(block, UiCaption.Display(ListingLabelTips.Tooltip(next)));
                    });
                    break;
                case string text when text.Length > 0:
                    Retitle(text, next => column.Header = next);
                    break;
            }
        }
    }

    private void Retitle(string? current, Action<string> set)
    {
        var text = current ?? string.Empty;
        var next = UiCaption.ForUi(text);
        if (string.Equals(next, text, StringComparison.Ordinal))
        {
            return;
        }

        if (_columnKeys.TryGetValue(text, out var key))
        {
            _columnKeys[next] = key;
        }

        if (_defaultVisible.TryGetValue(text, out var visible))
        {
            _defaultVisible[next] = visible;
        }

        set(next);
    }

    private static string ColumnHeaderText(DataGridColumn column)
        => column.Header switch
        {
            TextBlock block => block.Text ?? string.Empty,
            string text => text,
            null or CheckBox => string.Empty,
            var other => other.ToString() ?? string.Empty
        };

    private void RestoreColumns()
    {
        foreach (var column in ChoosableColumns())
        {
            var header = ColumnHeaderText(column);
            if (_defaultVisible.TryGetValue(header, out var visible))
            {
                column.IsVisible = visible;
            }
        }
    }

    private void OnChooseColumnsClick(object? sender, RoutedEventArgs e)
    {
        ColumnSearch.Text = string.Empty;
        _columnSnapshot.Clear();
        ColumnChecks.Children.Clear();
        var columns = ChoosableColumns().ToList();
        var selectAll = new CheckBox
        {
            Content = UiCaption.Display("Selecionar tudo"),
            IsChecked = columns.All(column => column.IsVisible)
        };
        selectAll.IsCheckedChanged += OnSelectAllColumnsChanged;
        ColumnChecks.Children.Add(selectAll);
        foreach (var column in columns)
        {
            _columnSnapshot.Add((column, column.IsVisible));
            var box = new CheckBox
            {
                Content = ColumnHeaderText(column),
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
        return Grid.Columns.Where(column =>
        {
            var header = ColumnHeaderText(column);
            return header is not ("Editar" or "Eliminar") && string.IsNullOrWhiteSpace(header) == false;
        });
    }

    private async Task ExportAsync(bool excel)
    {
        var columns = ChoosableColumns().Where(column => column.IsVisible).ToList();
        var headers = columns.Select(ColumnHeaderText).ToList();
        var rows = (Grid.ItemsSource as IEnumerable<ListingRow> ?? []).Select(row =>
            (IReadOnlyList<string>)headers.Select(header =>
                _columnKeys.TryGetValue(header, out var key) ? row[key] : string.Empty).ToList()).ToList();
        await ListingFileExport.SaveAsync(TopLevel.GetTopLevel(this), _title, excel, headers, rows);
    }

    private async Task EditAsync(Guid? id)
    {
        var service = Service;
        if (service is null)
        {
            return;
        }

        // Overlapping opens (double-click plus the edit button) used to append a second tab strip.
        var generation = Interlocked.Increment(ref _editorGeneration);
        await _editorBuild.WaitAsync();
        try
        {
            if (generation != _editorGeneration)
            {
                return;
            }

            await EditCoreAsync(service, id);
        }
        finally
        {
            _editorBuild.Release();
        }
    }

    private async Task EditCoreAsync(IBackOfficeListingService service, Guid? id)
    {
        _editingId = id;
        EditorTitle.Text = EditorDialogTitle(id is null);
        if (id is null)
        {
            DialogTitleIcons.ApplyCreate(EditorTitleIcon);
        }
        else
        {
            DialogTitleIcons.ApplyEdit(EditorTitleIcon);
        }

        EditorNotice.Text = string.Empty;
        EditorFields.Children.Clear();
        _inputs.Clear();
        _articleTabs.Clear();
        _articleFieldBlocks.Clear();
        _articlePages = null;
        IReadOnlyList<ListingField> fields;
        try
        {
            fields = await service.LoadFieldsAsync(_title, id);
        }
        catch (Exception exception)
        {
            Notice.Text = exception.Message;
            return;
        }
        var groups = OrderEditorGroups(fields);

        // Tabbed editors keep a stable workspace; simple forms size to content.
        var simpleForm = groups.Count <= 1;
        EditorFrame.Classes.Set("bo_entity_editor_fit", simpleForm);
        EditorFrame.Classes.Set("bo_entity_editor_narrow", simpleForm);
        EditorBody.VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto;
        EditorBody.HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled;
        if (groups.Count > 1)
        {
            var imageField = fields.FirstOrDefault(field => field.Kind == "image");
            // Articles: image lives in Identificação (web parity). Other entities keep it on the tab bar.
            var imageInDetails = IsArticlesListing();
            var headers = new StackPanel { Classes = { "bo_entity_tab_headers" } };
            var pages = new ContentControl();
            _articlePages = pages;
            foreach (var group in groups)
            {
                var groupFields = OrderEditorFields(
                    fields.Where(item => EntityEditorLayout.TabOf(item) == group
                        && (item.Kind != "image" || (imageInDetails && group == "Detalhes"))));
                if (groupFields.Count == 0)
                {
                    continue;
                }

                var page = await LayoutCardsAsync(service, group, groupFields);
                var header = new Button
                {
                    Classes = { "bo_entity_tab" },
                    Content = ArticleTabContent(group)
                };
                // Finance tab stays visible: TypeHasPrice used to hide it when TypeId lookup
                // had not bound yet, so prices / IVA looked "missing" from the article form.
                var showWhen = group == "Detalhes financeiros"
                    ? null
                    : groupFields.Select(item => item.ShowWhen).FirstOrDefault(value => string.IsNullOrWhiteSpace(value) == false);
                var tab = (header, page, showWhen);
                header.Click += (_, _) => SelectArticleTab(tab);
                headers.Children.Add(header);
                _articleTabs.Add(tab);
            }

            var bar = new Grid { Classes = { "bo_entity_tab_bar" } };
            bar.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(1, GridUnitType.Star)));
            bar.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
            bar.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
            var strip = new Border { Classes = { "bo_article_tab_strip" }, Child = headers };
            Avalonia.Controls.Grid.SetColumn(strip, 0);
            bar.Children.Add(strip);
            if (imageField is not null && imageInDetails == false)
            {
                var tools = ImageToolsFor(imageField);
                Avalonia.Controls.Grid.SetColumn(tools, 1);
                bar.Children.Add(tools);
            }

            var shell = new StackPanel();
            shell.Children.Add(bar);
            shell.Children.Add(pages);
            EditorFields.Children.Add(shell);
            WireArticleRules();
            ApplyArticleTabs();
            ApplyArticleFieldVisibility();
            // Re-evaluate after AutoCompleteBox binds SelectedItem (TypeHasPrice / VatDutyFree).
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                ApplyArticleTabs();
                ApplyArticleFieldVisibility();
                PinArticlePagesHeight();
            });
        }
        else
        {
            EditorFields.Children.Add(await LayoutCardsAsync(service, groups.FirstOrDefault(), OrderEditorFields(fields)));
            ApplyArticleFieldVisibility();
        }

        EditorOverlay.IsVisible = true;
    }

    private string EditorDialogTitle(bool creating) => EntityEditorLayout.Title(_title, creating);

    private bool IsArticlesListing()
        => _title is "Artigos" or "Articles";

    private const string ArticleIconFolder = "avares://LogicPOS.App/Assets/Images/Articles/";

    private static string ArticleIcon(string name, bool green) => $"{ArticleIconFolder}icon_{name}_{(green ? "g" : "b")}.svg";

    private static Control ArticleTabContent(string group)
    {
        var icon = EntityEditorLayout.TabIcon(group);
        var content = new StackPanel { Classes = { "bo_article_tab_content" } };
        content.Children.Add(new Avalonia.Svg.Skia.Svg(new Uri("avares://LogicPOS.App/"))
        {
            Classes = { "bo_article_tab_icon" },
            Tag = icon,
            Path = ArticleIcon(icon, false)
        });
        content.Children.Add(new TextBlock { Text = group, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center });
        return content;
    }

    internal static Border ArticleSection(string title, string icon, Control body)
    {
        var titleRow = new StackPanel { Classes = { "bo_article_section_title_row" } };
        titleRow.Children.Add(new Avalonia.Svg.Skia.Svg(new Uri("avares://LogicPOS.App/"))
        {
            Classes = { "bo_article_section_icon" },
            Path = ArticleIcon(icon, true)
        });
        titleRow.Children.Add(new TextBlock { Classes = { "bo_article_section_title" }, Text = title });
        var header = new Border { Classes = { "bo_article_section_header" }, Child = titleRow };
        var dock = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        dock.Children.Add(header);
        dock.Children.Add(new Border { Classes = { "bo_article_section_body" }, Child = body });
        return new Border { Classes = { "bo_article_section" }, Child = dock };
    }

    /// <summary>
    /// One tab (or the whole single-tab form) as section cards from <see cref="EntityEditorLayout"/>;
    /// fields no card claims land in the first card.
    /// </summary>
    private async Task<Control> LayoutCardsAsync(IBackOfficeListingService service, string? group, IReadOnlyList<ListingField> fields)
    {
        if (group == EntityEditorLayout.PermissionsTab)
        {
            return await BuildPermissionGroupAsync(service, fields);
        }

        if (IsArticlesListing() && group is "Detalhes" or "Detalhes financeiros")
        {
            return await LayoutArticleGroupAsync(service, group, fields);
        }

        var sections = EntityEditorLayout.CardsFor(_title, group, fields);
        var used = new HashSet<string>(StringComparer.Ordinal);
        var cards = sections
            .Select(section => section.Keys
                .Select(key => fields.FirstOrDefault(field => field.Key == key))
                .Where(field => field is not null && used.Add(field.Key))
                .Select(field => field!)
                .ToList())
            .ToList();
        cards[0].AddRange(fields.Where(field =>
            used.Contains(field.Key) == false
            && EntityEditorLayout.IsHiddenEditorKey(_title, field.Key) == false));

        var root = new StackPanel { Classes = { "bo_article_sections" } };
        for (var index = 0; index < sections.Count; index++)
        {
            if (cards[index].Count > 0)
            {
                root.Children.Add(ArticleSection(sections[index].Title, sections[index].Icon,
                    await CardBodyAsync(service, cards[index], _portrait ? 1 : sections[index].Columns)));
            }
        }

        return root;
    }

    /// <summary>Field grid of one card; an image field sits on the card's right edge.</summary>
    private async Task<Control> CardBodyAsync(IBackOfficeListingService service, IReadOnlyList<ListingField> fields, int columns)
    {
        var grid = await BuildColumnsAsync(service, fields, columns);
        var image = fields.FirstOrDefault(field => field.Kind == "image");
        if (image is null)
        {
            return grid;
        }

        var body = new Grid { Classes = { "bo_article_row" }, ColumnDefinitions = ColumnDefinitions.Parse("*,Auto") };
        var tools = ImageToolsFor(image);
        Avalonia.Controls.Grid.SetColumn(tools, 1);
        body.Children.Add(grid);
        body.Children.Add(tools);
        return body;
    }

    private async Task<Control> LayoutArticleGroupAsync(IBackOfficeListingService service, string group, IReadOnlyList<ListingField> fields)
    {
        var root = new StackPanel { Classes = { "bo_article_sections" } };
        if (group == "Detalhes")
        {
            await AddArticleDetailSectionsAsync(service, root, fields);
            return root;
        }

        var prices = fields.Where(field => IsPriceCell(field.Key)).ToList();
        if (prices.Count > 0)
        {
            root.Children.Add(ArticleSection("Preços", "coins", await BuildPriceTableAsync(service, prices)));
        }

        var rest = fields.Where(field => IsPriceCell(field.Key) == false).ToList();
        if (rest.Count > 0)
        {
            root.Children.Add(ArticleSection("IVA e descontos", "tag", await BuildColumnsAsync(service, rest, 3)));
        }

        return root;
    }

    /// <summary>
    /// Detalhes tab: Identificação, Classificação and Estado e composição cards (web ArticleEditDialog parity).
    /// </summary>
    private async Task AddArticleDetailSectionsAsync(IBackOfficeListingService service, Panel root, IReadOnlyList<ListingField> fields)
    {
        var used = new HashSet<string>(StringComparer.Ordinal);
        List<ListingField> Take(params string[] keys)
            => keys
                .Select(key => fields.FirstOrDefault(field => field.Key == key && field.Kind != "bool" && field.Kind != "image"))
                .Where(field => field is not null && used.Add(field.Key))
                .Select(field => field!)
                .ToList();

        // FamilyId is synthetic for grid filters; editor keeps the grouped Família/Sub-família picker.
        used.Add("FamilyId");
        var first = Take("Designation", "Code", "CodeDealer");
        var family = Take("SubfamilyId");
        var second = Take("TypeId", "ButtonLabel", "Order", "Ord");
        var classification = Take("MeasurementUnitId", "SizeUnitId", "CommissionGroupId", "DiscountGroupId");
        var image = fields.FirstOrDefault(field => field.Kind == "image" && used.Add(field.Key));
        var extra = fields.Where(field => field.Kind is not ("bool" or "image") && used.Contains(field.Key) == false).ToList();

        var identity = new StackPanel { Classes = { "bo_article_rows" } };
        if (first.Count > 0)
        {
            identity.Children.Add(await ArticleRowAsync(service, first, first.Count == 3 ? "2*,*,*" : null));
        }

        if (family.Count > 0)
        {
            identity.Children.Add(await ArticleRowAsync(service, family, family.Count == 1 ? "2*" : null));
        }

        if (second.Count > 0)
        {
            identity.Children.Add(await ArticleRowAsync(service, second, null));
        }

        foreach (var chunk in extra.Chunk(3))
        {
            identity.Children.Add(await ArticleRowAsync(service, chunk, "*,*,*"));
        }

        if (image is not null)
        {
            var imageBlock = new StackPanel { Classes = { "bo_article_image_block" } };
            imageBlock.Children.Add(FieldCaption(image));
            imageBlock.Children.Add(ImageToolsFor(image));
            identity.Children.Add(imageBlock);
        }

        root.Children.Add(ArticleSection("Identificação", "tag", identity));
        if (classification.Count > 0)
        {
            var classRows = new StackPanel { Classes = { "bo_article_rows" } };
            foreach (var chunk in classification.Chunk(2))
            {
                classRows.Children.Add(await ArticleRowAsync(service, chunk, null));
            }

            root.Children.Add(ArticleSection("Classificação", "layers", classRows));
        }

        string[] flagOrder =
        [
            "Favorite", "UseWeighingBalance", "IsComposed", "Disabled",
            "IsSdrPackaging", "IsTicketing", "UniqueArticles"
        ];
        var flags = fields
            .Where(field => field.Kind == "bool")
            .OrderBy(field =>
            {
                var index = Array.IndexOf(flagOrder, field.Key);
                return index < 0 ? flagOrder.Length : index;
            })
            .ToList();
        if (flags.Count > 0)
        {
            var wrap = new WrapPanel { Classes = { "bo_entity_flags" } };
            foreach (var field in flags)
            {
                var block = await CreateFieldBlockAsync(service, field, caption: false);
                if (field.Key == "Disabled" && block is CheckBox disabled)
                {
                    disabled.Content = PreferenceLabels.Get("global_record_disabled", null);
                }

                wrap.Children.Add(block);
            }

            root.Children.Add(ArticleSection("Estado e composição", "gear", wrap));
        }
    }

    private async Task<Control> ArticleRowAsync(IBackOfficeListingService service, IReadOnlyList<ListingField> fields, string? columns)
    {
        var grid = new Grid
        {
            Classes = { "bo_article_row" },
            ColumnDefinitions = ColumnDefinitions.Parse(columns ?? string.Join(",", Enumerable.Repeat("*", Math.Max(1, fields.Count))))
        };
        for (var index = 0; index < fields.Count; index++)
        {
            var block = await CreateFieldBlockAsync(service, fields[index], caption: true);
            Avalonia.Controls.Grid.SetColumn(block, index);
            grid.Children.Add(block);
        }

        return grid;
    }

    private Control ImageToolsFor(ListingField field)
    {
        var chrome = CreateImageChrome(field);
        _inputs.Add((field.Key, chrome.Preview, field.Kind));
        return ArticleImageTools(chrome);
    }

    private static Control ArticleImageTools(ImageChrome chrome)
    {
        var browse = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 8 };
        browse.Children.Add(new Avalonia.Svg.Skia.Svg(new Uri("avares://LogicPOS.App/"))
        {
            Classes = { "bo_image_action_icon" },
            Path = ArticleIconFolder + "icon_folder_w.svg"
        });
        browse.Children.Add(new TextBlock { Text = "Procurar...", VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center });
        chrome.Browse.Content = browse;
        if (chrome.Remove.Parent is Panel owner)
        {
            owner.Children.Remove(chrome.Remove);
        }

        var tools = new StackPanel { Classes = { "bo_article_image_tools" } };
        tools.Children.Add(chrome.Browse);
        tools.Children.Add(chrome.Preview);
        tools.Children.Add(chrome.Remove);
        return tools;
    }

    /// <summary>Permissions tab: one search over one card per permission group; cards without matches hide.</summary>
    private async Task<Control> BuildPermissionGroupAsync(IBackOfficeListingService service, IReadOnlyList<ListingField> fields)
    {
        var root = new StackPanel { Classes = { "bo_perm_root" } };
        var search = new TextBox
        {
            Classes = { "bo_entity_input", "bo_perm_search" },
            PlaceholderText = "Pesquisar permissões..."
        };
        var cards = new StackPanel { Classes = { "bo_article_sections" } };
        var sections = new List<(Border Card, Grid Grid, List<(Control Block, string Label)> Items)>();
        foreach (var section in fields.GroupBy(field => field.Group ?? string.Empty))
        {
            var grid = new Grid { Classes = { "bo_perm_grid" } };
            grid.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(1, GridUnitType.Star)));
            grid.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(1, GridUnitType.Star)));
            var items = new List<(Control Block, string Label)>();
            foreach (var field in section)
            {
                var block = await CreateFieldBlockAsync(service, field, caption: false);
                block.Classes.Add("bo_perm_item");
                if (block is CheckBox box)
                {
                    box.Content = new TextBlock
                    {
                        Text = field.Label,
                        TextWrapping = TextWrapping.Wrap
                    };
                }

                grid.Children.Add(block);
                items.Add((block, field.Label ?? string.Empty));
            }

            var card = ArticleSection(section.Key, "lock", grid);
            cards.Children.Add(card);
            sections.Add((card, grid, items));
        }

        void ApplyFilter()
        {
            var needle = (search.Text ?? string.Empty).Trim();
            foreach (var (card, grid, items) in sections)
            {
                var visible = items
                    .Where(item => needle.Length == 0
                        || item.Label.Contains(needle, StringComparison.OrdinalIgnoreCase))
                    .ToList();
                foreach (var (block, _) in items)
                {
                    block.IsVisible = false;
                }

                var nextColumn = 0;
                var nextRow = 0;
                foreach (var (block, _) in visible)
                {
                    EnsureRow(grid, nextRow);
                    Avalonia.Controls.Grid.SetRow(block, nextRow);
                    Avalonia.Controls.Grid.SetColumn(block, nextColumn);
                    block.IsVisible = true;
                    if (nextColumn == 1)
                    {
                        nextColumn = 0;
                        nextRow++;
                    }
                    else
                    {
                        nextColumn++;
                    }
                }

                card.IsVisible = visible.Count > 0;
            }
        }

        ApplyFilter();
        search.TextChanged += (_, _) => ApplyFilter();
        root.Children.Add(search);
        root.Children.Add(cards);
        return root;
    }

    private async Task<Control> BuildPriceTableAsync(IBackOfficeListingService service, IReadOnlyList<ListingField> prices)
    {
        var grid = new Grid { Classes = { "bo_price_table" } };
        grid.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(120)));
        grid.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(1, GridUnitType.Star)));
        grid.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(1, GridUnitType.Star)));
        grid.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(70)));
        grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        AddPriceHeader(grid, 1, "Preço");
        AddPriceHeader(grid, 2, "Promoção");
        AddPriceHeader(grid, 3, "Usa");

        for (var index = 1; index <= 5; index++)
        {
            var value = prices.FirstOrDefault(field => field.Key == $"Price{index}");
            var promotion = prices.FirstOrDefault(field => field.Key == $"Price{index}Promotion");
            var use = prices.FirstOrDefault(field => field.Key == $"Price{index}UsePromotion");
            if (value is null && promotion is null && use is null)
            {
                continue;
            }

            var row = grid.RowDefinitions.Count;
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var label = new TextBlock { Classes = { "bo_new_doc_caption" }, Text = $"Preço {index}", VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
            Avalonia.Controls.Grid.SetRow(label, row);
            grid.Children.Add(label);
            if (value is not null)
            {
                Place(grid, await CreateInputAsync(service, value), row, 1, value);
            }

            if (promotion is not null)
            {
                Place(grid, await CreateInputAsync(service, promotion), row, 2, promotion);
            }

            if (use is not null)
            {
                Place(grid, await CreateInputAsync(service, use), row, 3, use);
            }
        }

        return grid;
    }

    private async Task<Control> BuildColumnsAsync(IBackOfficeListingService service, IReadOnlyList<ListingField> fields, int columns = 2)
    {
        var grid = new Grid { Classes = { "bo_entity_columns" } };
        for (var index = 0; index < columns; index++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(1, GridUnitType.Star)));
        }

        var flags = new WrapPanel { Classes = { "bo_entity_flags" } };
        var row = 0;
        var column = 0;
        foreach (var field in fields)
        {
            if (field.Kind == "image")
            {
                continue;
            }

            if (field.Kind == "bool")
            {
                flags.Children.Add(await CreateFieldBlockAsync(service, field, caption: false));
                continue;
            }

            var wide = field.Kind == "multiline";
            if (wide && column > 0)
            {
                column = 0;
                row++;
            }

            EnsureRow(grid, row);
            var block = await CreateFieldBlockAsync(service, field, caption: true);
            Avalonia.Controls.Grid.SetRow(block, row);
            Avalonia.Controls.Grid.SetColumn(block, column);
            if (wide)
            {
                Avalonia.Controls.Grid.SetColumnSpan(block, columns);
            }

            grid.Children.Add(block);
            if (wide || column == columns - 1)
            {
                column = 0;
                row++;
            }
            else
            {
                column++;
            }
        }

        if (flags.Children.Count > 0)
        {
            if (column > 0)
            {
                row++;
            }

            EnsureRow(grid, row);
            Avalonia.Controls.Grid.SetRow(flags, row);
            Avalonia.Controls.Grid.SetColumnSpan(flags, columns);
            grid.Children.Add(flags);
        }

        if (fields.Any(field => field.Key.StartsWith("ChildArticleId:", StringComparison.Ordinal)) == false)
        {
            return grid;
        }

        var nextIndex = fields
            .Select(field => CompositionIndex(field.Key))
            .Where(index => index >= 0)
            .DefaultIfEmpty(0)
            .Max() + 1;
        var add = new Button { Content = "Adicionar artigo", Classes = { "bo_listing_columns" } };
        add.Click += async (_, _) =>
        {
            await AppendCompositionRowAsync(service, grid, nextIndex);
            nextIndex++;
        };
        var host = new StackPanel { Spacing = 8 };
        host.Children.Add(grid);
        host.Children.Add(add);
        return host;
    }

    private static int CompositionIndex(string key)
    {
        const string prefix = "ChildArticleId:";
        if (key.StartsWith(prefix, StringComparison.Ordinal) == false)
        {
            return -1;
        }

        return int.TryParse(key[prefix.Length..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var index)
            ? index
            : -1;
    }

    private async Task AppendCompositionRowAsync(IBackOfficeListingService service, Grid grid, int index)
    {
        var article = new ListingField
        {
            Key = "ChildArticleId:" + index.ToString(CultureInfo.InvariantCulture),
            Label = "Artigo associado",
            Kind = "lookup",
            Lookup = "Article",
            ShowWhen = "IsComposed",
            Group = "Artigos Associados"
        };
        var quantity = new ListingField
        {
            Key = "ChildQuantity:" + index.ToString(CultureInfo.InvariantCulture),
            Label = "Quantidade",
            Kind = "text",
            Value = "1",
            ShowWhen = "IsComposed",
            Group = "Artigos Associados"
        };
        var row = grid.RowDefinitions.Count;
        EnsureRow(grid, row);
        var articleBlock = await CreateFieldBlockAsync(service, article, caption: true);
        var quantityBlock = await CreateFieldBlockAsync(service, quantity, caption: true);
        Avalonia.Controls.Grid.SetRow(articleBlock, row);
        Avalonia.Controls.Grid.SetColumn(articleBlock, 0);
        Avalonia.Controls.Grid.SetRow(quantityBlock, row);
        Avalonia.Controls.Grid.SetColumn(quantityBlock, 1);
        grid.Children.Add(articleBlock);
        grid.Children.Add(quantityBlock);
    }

    private async Task<Control> CreateFieldBlockAsync(IBackOfficeListingService service, ListingField field, bool caption)
    {
        var input = await CreateInputAsync(service, field);
        if (field.Kind == "bool" && input is CheckBox check)
        {
            check.Content = field.Label;
        }

        _inputs.Add((field.Key, input, field.Kind));
        Control block;
        if (caption == false)
        {
            block = input;
        }
        else
        {
            var stack = new StackPanel();
            stack.Children.Add(FieldCaption(field));
            stack.Children.Add(input);
            block = stack;
        }

        if (string.IsNullOrWhiteSpace(field.ShowWhen) == false)
        {
            _articleFieldBlocks.Add((block, field.ShowWhen!));
        }

        return block;
    }

    private void Place(Grid grid, Control input, int row, int column, ListingField field)
    {
        _inputs.Add((field.Key, input, field.Kind));
        Avalonia.Controls.Grid.SetRow(input, row);
        Avalonia.Controls.Grid.SetColumn(input, column);
        grid.Children.Add(input);
    }

    private static void EnsureRow(Grid grid, int row)
    {
        while (grid.RowDefinitions.Count <= row)
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        }
    }

    private static void AddPriceHeader(Grid grid, int column, string text)
    {
        var header = new TextBlock { Classes = { "bo_new_doc_caption" }, Text = text };
        Avalonia.Controls.Grid.SetColumn(header, column);
        grid.Children.Add(header);
    }

    private static bool IsPriceCell(string key)
        => key.Length > 5 && key.StartsWith("Price", StringComparison.Ordinal) && key[5] is >= '1' and <= '5';

    private async Task<Control> CreateInputAsync(IBackOfficeListingService service, ListingField field)
    {
        if (field.Kind == "image")
        {
            var chrome = CreateImageChrome(field);
            var stack = new StackPanel { Classes = { "bo_image_picker" }, Tag = chrome.Preview.Tag };
            stack.Children.Add(chrome.Preview);
            stack.Children.Add(chrome.Browse);
            return stack;
        }

        if (field.Kind == "bool")
        {
            // LoadFields uses ReadRaw → "Sim"/"Não"; save writes "true"/"false".
            return new CheckBox
            {
                Classes = { "bo_entity_input" },
                IsChecked = IsTruthy(field.Value),
                IsEnabled = field.ReadOnly == false
            };
        }

        if (field.Kind == "lookup" && field.Lookup is not null)
        {
            var options = (await service.LookupAsync(field.Lookup)).ToList();
            if (field.Key == "SubfamilyId" && (IsArticlesListing() || field.Required))
            {
                return new ArticleSubfamilyPicker(options, field.Value, field.ReadOnly);
            }

            if (field.Required == false)
            {
                options.Insert(0, new LookupOption { Id = Guid.Empty, Label = "(nenhum)" });
            }

            var search = new AutoCompleteBox
            {
                Classes = { "bo_entity_input" },
                ItemsSource = options,
                IsEnabled = field.ReadOnly == false
            };
            ListingFilters.EnableLookupSearch(search);
            var hasStoredId = Guid.TryParse(field.Value, out var storedId) && storedId != Guid.Empty;
            var current = options.FirstOrDefault(option => option.Id.ToString() == field.Value);
            if (current is null && hasStoredId && options.Count <= 40)
            {
                current = options.FirstOrDefault(option => option.Id != Guid.Empty);
            }

            if (current is not null)
            {
                ListingFilters.SelectLookup(search, current);
            }

            if (field.Lookup is "Article" or "Artigos" && !field.ReadOnly)
            {
                var group = await service.LookupAsync("Subfamílias");
                var articlePanel = new DockPanel();
                var filter = new ArticleSubfamilyPicker(group, "", false, selected =>
                {
                    ListingFilters.SelectLookup(search, null);
                    search.ItemsSource = options.Where(item => selected is null || item.Id == Guid.Empty || item.SubfamilyId == selected.Id).ToList();
                });
                DockPanel.SetDock(filter, Dock.Top);
                articlePanel.Children.Add(filter);
                articlePanel.Children.Add(search);
                return articlePanel;
            }
            if (field.Required == false && field.ReadOnly == false)
            {
                return WrapLookupClear(search);
            }

            return search;
        }

        if (field.Kind == "choice" && field.Options is { Count: > 0 } choices)
        {
            return new ComboBox
            {
                Classes = { "bo_entity_input" },
                ItemsSource = choices,
                SelectedItem = choices.FirstOrDefault(choice => choice == field.Value) ?? choices[0],
                IsEnabled = field.ReadOnly == false
            };
        }

        if (field.Kind == "enum")
        {
            var items = LocalizedEnumChoices(field);
            return new ComboBox
            {
                Classes = { "bo_entity_input" },
                ItemsSource = items,
                SelectedItem = items.FirstOrDefault(item => string.Equals(item.Value, field.Value, StringComparison.OrdinalIgnoreCase))
                    ?? items.FirstOrDefault(),
                IsEnabled = field.ReadOnly == false
            };
        }

        var box = new TextBox
        {
            Classes = { "bo_entity_input" },
            Text = field.Value,
            IsReadOnly = field.ReadOnly,
            AcceptsReturn = field.Kind == "multiline"
        };
        if (field.Kind == "multiline")
        {
            box.Classes.Add("bo_entity_multiline");
        }

        if (field.Kind == "password")
        {
            box.PasswordChar = '•';
        }

        if (TouchFields.IsNumericKey(field.Key))
        {
            box.Classes.Add("bo_numeric");
        }

        if (FormDecimal.IsMoneyKey(field.Key))
        {
            ToolTip.SetTip(box, FormDecimal.MoneyRule);
        }
        else if (FormDecimal.IsQuantityKey(field.Key))
        {
            ToolTip.SetTip(box, FormDecimal.QuantityRule);
        }
        else if (field.Key == "Email" && field.ReadOnly == false)
        {
            box.PlaceholderText = "ex.: a@b.com; c@d.com";
            ToolTip.SetTip(box, "V\u00E1rios emails: separar com ; ou ,");
        }

        if (_title == "Impressoras" && field.Key == "Designation" && field.ReadOnly == false)
        {
            return CreateWindowsPrinterCombo(field.Value);
        }

        var input = field.ReadOnly ? (Control)box : AttachKeyboard(box);
        if (field.Kind == "password" && field.ReadOnly == false)
        {
            PasswordReveal.Attach(box);
        }

        if (_title == "Clientes" && field.Key == "FiscalNumber" && field.ReadOnly == false && input is DockPanel dock)
        {
            // Same lupa as Novo documento → Novo cliente (EditorVies); tooltip keeps "Consultar VIES".
            var vies = new Button
            {
                Classes = { "bo_line_icon" },
                Content = new Avalonia.Svg.Skia.Svg(new Uri("avares://LogicPOS.App/"))
                {
                    Classes = { "bo_line_icon_image" },
                    Path = "avares://LogicPOS.App/Assets/Images/Listing/botao_pesquisar_b.svg"
                }
            };
            ToolTip.SetTip(vies, "Consultar VIES");
            vies.Click += async (_, _) => await CompleteVatAsync(true);
            DockPanel.SetDock(vies, Dock.Right);
            dock.Children.Insert(0, vies);
        }

        if (field.Key is "Address" or "Residence" or "Locality" or "City" && field.ReadOnly == false && input is DockPanel addressDock)
        {
            var addressBox = addressDock.Children.OfType<TextBox>().FirstOrDefault();
            if (addressBox is not null)
            {
                PostalZipSuggest.Attach(addressBox, addressDock, SearchFormPostalAsync, ApplyFormPostal);
            }
        }

        if (field.Key is "ZipCode" or "ZipCpde" && field.ReadOnly == false && input is DockPanel zipDock)
        {
            var postal = new Button
            {
                Classes = { "bo_line_icon" },
                Content = new Avalonia.Svg.Skia.Svg(new Uri("avares://LogicPOS.App/"))
                {
                    Classes = { "bo_line_icon_image" },
                    Path = "avares://LogicPOS.App/Assets/Images/Listing/botao_pesquisar_b.svg"
                }
            };
            ToolTip.SetTip(postal, "Procurar código-postal");
            postal.Click += async (_, _) => await CompletePostalAsync(true);
            DockPanel.SetDock(postal, Dock.Right);
            zipDock.Children.Insert(0, postal);
            PostalZipSuggest.Attach(box, zipDock, SearchFormPostalAsync, ApplyFormPostal);
            box.LostFocus += async (_, _) => await CompletePostalAsync(false);
        }

        if (_title == "Terminais" && field.Key == "HardwareId" && field.ReadOnly == false && input is DockPanel hardwareDock)
        {
            var bind = new Button { Classes = { "bo_doc_page_button" }, Content = "PC" };
            ToolTip.SetTip(bind, "Usar o Hardware ID desta máquina");
            bind.Click += (_, _) => box.Text = MachineIdentity.HardwareId;
            DockPanel.SetDock(bind, Dock.Right);
            hardwareDock.Children.Insert(0, bind);
        }

        return input;
    }

    private static Control WrapLookupClear(AutoCompleteBox search)
    {
        var clear = new Button
        {
            Classes = { "bo_lookup_clear" },
            Content = "×"
        };
        ToolTip.SetTip(clear, "Limpar");
        clear.Click += (_, _) =>
        {
            ListingFilters.SelectLookup(search, null);
            RefreshLookupClear(clear, search);
        };
        search.SelectionChanged += (_, _) => RefreshLookupClear(clear, search);
        search.TextChanged += (_, _) => RefreshLookupClear(clear, search);
        RefreshLookupClear(clear, search);

        var dock = new DockPanel { Classes = { "bo_touch_row" } };
        DockPanel.SetDock(clear, Dock.Right);
        dock.Children.Add(clear);
        dock.Children.Add(search);
        return dock;
    }

    private static void RefreshLookupClear(Button clear, AutoCompleteBox search)
        => clear.IsVisible = ListingFilters.SelectedLookup(search) is not null;

    private async void OnSaveClick(object? sender, RoutedEventArgs e) => await SaveEditorAsync();

    private async Task SaveEditorAsync()
    {
        var service = Service;
        if (service is null)
        {
            return;
        }

        var fields = new Dictionary<string, string>();
        foreach (var input in _inputs)
        {
            if (input.Input.Tag is ImagePick pick)
            {
                fields[input.Key] = pick.Data;
                fields[input.Key + "Extension"] = pick.Extension;
                continue;
            }

            fields[input.Key] = ReadInput(input.Input);
            var selected = ChosenLookup(input.Input);
            if (selected is not null && string.IsNullOrWhiteSpace(selected.Meta) == false)
            {
                fields[input.Key + "Meta"] = selected.Meta;
            }
        }

        if (_title == "Artigos")
        {
            var invalid = ArticleFormRules.Validate(fields, VatIsDutyFree(), _editingId);
            if (invalid is not null)
            {
                EditorNotice.Text = invalid;
                return;
            }
        }
        else
        {
            var invalid = GtkFormRules.Validate(_title, fields);
            if (invalid is not null)
            {
                EditorNotice.Text = invalid;
                return;
            }
        }

        var result = await service.SaveAsync(_title, _editingId, fields);
        var saveError = GtkFormRules.ResolveListingSaveError(result);
        EditorNotice.Text = saveError ?? string.Empty;
        ShowResultToast(result.Succeeded, saveError, result.Message ?? "Registo gravado com sucesso.");
        if (result.Succeeded)
        {
            ClearCatalogImageCacheIfNeeded();
            EditorOverlay.IsVisible = false;
            if (_overlayOnly == false)
            {
                await ReloadAsync();
            }

            EntitySaved?.Invoke(this, EventArgs.Empty);
            if (_overlayOnly)
            {
                OverlayDismissed?.Invoke(this, EventArgs.Empty);
            }

            if (_title == "Permissões" && this.FindAncestorOfType<BackOfficeWindow>() is BackOfficeWindow office)
            {
                await office.ApplyMenuAccessAsync();
            }
        }
    }

    private void ClearCatalogImageCacheIfNeeded()
    {
        if (_title is "Artigos" or "Famílias" or "Subfamílias" or "Families" or "Subfamilies" or "Articles")
        {
            AppComposition.Services?.GetService<IPosCatalogService>()?.ClearImageCache();
        }
    }

    private async Task CompleteVatAsync(bool force)
    {
        if (_title != "Clientes")
        {
            return;
        }

        // Preference / busy checks must run before taking the lock. Otherwise LostFocus
        // (clicking the lupa) holds _vatBusy during await and the forced click is dropped.
        if (force == false)
        {
            if (_vatBusy)
            {
                return;
            }

            if (await VatAutocompleteEnabledAsync() == false)
            {
                return;
            }
        }

        if (_vatBusy)
        {
            return;
        }

        _vatBusy = true;
        try
        {
            var fiscal = _inputs.FirstOrDefault(item => item.Key == "FiscalNumber");
            if (fiscal.Input is null)
            {
                return;
            }

            var fiscalNumber = ReadInput(fiscal.Input);
            if (fiscalNumber.Length < 3)
            {
                return;
            }

            var info = await EuropeanVatLookup.FindAsync(CountryCode(), fiscalNumber);
            if (info is null)
            {
                EditorNotice.Text = "NIF não encontrado no VIES.";
                return;
            }

            SetText("Name", info.Name);
            SetText("Address", info.Address);
            SetText("City", info.City);
            SetText("ZipCode", info.ZipCode);
            SetText("Locality", info.Locality);
            EditorNotice.Text = "Dados preenchidos a partir do VIES.";
        }
        finally
        {
            _vatBusy = false;
        }
    }

    private async Task CompletePostalAsync(bool force)
    {
        if (Service is null || PostalZipSuggest.IgnoreLostFocus)
        {
            return;
        }

        var zipInput = _inputs.FirstOrDefault(item => item.Key is "ZipCode" or "ZipCpde").Input;
        if (zipInput is null)
        {
            return;
        }

        var zip = ReadInput(zipInput).Trim();
        if (zip.Length < 2)
        {
            if (force)
            {
                EditorNotice.Text = "Indique o código-postal.";
            }

            return;
        }

        var hasCountry = _inputs.Any(item => item.Key == "CountryId");
        var country = ChosenLookup(_inputs.FirstOrDefault(item => item.Key == "CountryId").Input);
        var countryId = country?.Id ?? Guid.Empty;
        if (hasCountry && countryId == Guid.Empty)
        {
            if (force)
            {
                EditorNotice.Text = "Selecione o país antes de procurar o código-postal.";
            }

            return;
        }

        var trigger = force ? PostalSearchTrigger.Explicit : PostalSearchTrigger.AutoComplete;
        var matches = countryId == Guid.Empty
            ? await Service.SearchCompanyPostalLocalitiesAsync(zip, trigger: trigger)
            : await Service.SearchPostalLocalitiesAsync(countryId, zip, trigger: trigger);

        if (PostalLocalitySelection.ShouldOfferPicker(matches, zip, force)
            && zipInput is TextBox zipBox
            && zipInput.Parent is Panel zipHost)
        {
            PostalZipSuggest.ShowSuggestions(zipBox, zipHost, matches, ApplyFormPostal);
            return;
        }

        var match = PostalLocalitySelection.ChooseForAutoFill(matches, zip, force);
        if (match is null)
        {
            return;
        }

        ApplyFormPostal(match);
        if (force && string.IsNullOrWhiteSpace(match.Locality) == false)
        {
            EditorNotice.Text = "Localidade preenchida a partir do código-postal.";
        }
    }

    private async Task<IReadOnlyList<PostalLocalityMatch>> SearchFormPostalAsync(string term)
    {
        if (Service is null)
        {
            return [];
        }

        var country = ChosenLookup(_inputs.FirstOrDefault(item => item.Key == "CountryId").Input);
        if (country is not null && country.Id != Guid.Empty)
        {
            return await Service.SearchPostalLocalitiesAsync(country.Id, term, 12);
        }

        return await Service.SearchCompanyPostalLocalitiesAsync(term, 12);
    }

    private void ApplyFormPostal(PostalLocalityMatch match)
    {
        PostalZipSuggest.RunWithoutSearch(() => ApplyFormPostalCore(match));
    }

    private void ApplyFormPostalCore(PostalLocalityMatch match)
    {
        if (_inputs.Any(item => item.Key == "ZipCode"))
        {
            SetText("ZipCode", match.ZipCode);
        }

        if (_inputs.Any(item => item.Key == "ZipCpde"))
        {
            SetText("ZipCpde", match.ZipCode);
        }

        SetText("Locality", match.Locality);
        SetText("City", match.City);
        if (string.IsNullOrWhiteSpace(match.Street))
        {
            return;
        }

        if (_inputs.Any(item => item.Key == "Address"))
        {
            var current = ReadInput(_inputs.First(item => item.Key == "Address").Input);
            if (string.IsNullOrWhiteSpace(current))
            {
                SetText("Address", match.Street);
            }
        }

        if (_inputs.Any(item => item.Key == "Residence"))
        {
            SetText("Residence", match.Street);
        }
    }

    private async Task<bool> VatAutocompleteEnabledAsync()
    {
        if (_vatAutocomplete is bool cached)
        {
            return cached;
        }

        var service = Service;
        if (service is null)
        {
            _vatAutocomplete = true;
            return true;
        }

        try
        {
            var snapshot = await service.QueryAsync("Parâmetros de Sistema");
            var row = snapshot.Rows.FirstOrDefault(item =>
                item.Values.TryGetValue("Token", out var token) && token == "USE_EUROPEAN_VAT_AUTOCOMPLETE");
            if (row is null || row.Values.TryGetValue("Value", out var value) == false)
            {
                _vatAutocomplete = true;
                return true;
            }

            _vatAutocomplete = value is "1" or "true" or "True" or "Sim";
        }
        catch (Exception)
        {
            _vatAutocomplete = true;
        }

        return _vatAutocomplete.Value;
    }

    private string CountryCode()
    {
        var country = _inputs.FirstOrDefault(item => item.Key == "CountryId").Input;
        if (ChosenLookup(country) is { } option && string.IsNullOrWhiteSpace(option.Meta) == false)
        {
            return option.Meta;
        }

        var name = CultureInfo.CurrentUICulture.Name;
        var split = name.IndexOf('-');
        return split > 0 ? name[(split + 1)..] : "PT";
    }

    private void SetText(string key, string value)
    {
        var input = _inputs.FirstOrDefault(item => item.Key == key).Input;
        if (input is DockPanel dock)
        {
            input = dock.Children.OfType<TextBox>().FirstOrDefault();
        }

        if (input is TextBox box && box.IsReadOnly == false)
        {
            box.Text = value;
        }
    }

    private static LookupOption? ChosenLookup(Control? input)
    {
        if (input is DockPanel dock)
        {
            input = dock.Children.OfType<AutoCompleteBox>().FirstOrDefault() ?? input;
        }

        if (input is AutoCompleteBox box)
        {
            return ListingFilters.SelectedLookup(box);
        }

        if (input is ArticleSubfamilyPicker picker)
        {
            return picker.Selected;
        }

        return input is ComboBox combo && combo.SelectedItem is LookupOption option && option.Id != Guid.Empty
            ? option
            : null;
    }

    private static bool IsTruthy(string? value)
        => value is "1"
            || string.Equals(value, "true", StringComparison.OrdinalIgnoreCase)
            || string.Equals(value, "sim", StringComparison.OrdinalIgnoreCase)
            || string.Equals(value, "yes", StringComparison.OrdinalIgnoreCase);

    private static string ReadInput(Control input)
    {
        if (input is DockPanel dock)
        {
            var lookup = dock.Children.OfType<AutoCompleteBox>().FirstOrDefault();
            // PasswordReveal wraps the TextBox in a Panel inside the touch-keyboard DockPanel.
            input = lookup ?? FindTextBox(dock) ?? input;
        }

        if (input is CheckBox check)
        {
            return check.IsChecked == true ? "true" : "false";
        }

        if (input is AutoCompleteBox)
        {
            var picked = ListingFilters.SelectedLookup(input as AutoCompleteBox);
            return picked is null ? string.Empty : picked.Id.ToString();
        }

        if (input is ArticleSubfamilyPicker picker)
        {
            return picker.Selected?.Id.ToString() ?? string.Empty;
        }

        if (input is ComboBox combo && combo.SelectedItem is LookupOption option)
        {
            return option.Id == Guid.Empty ? string.Empty : option.Id.ToString();
        }

        if (input is ComboBox printerDesignation
            && printerDesignation.Tag as string == PrinterDesignationRules.InputTag)
        {
            return PrinterDesignationRules.Resolve(
                printerDesignation.Text,
                printerDesignation.SelectedItem as string);
        }

        if (input is ComboBox choice)
        {
            if (choice.SelectedItem is ListingChoice listed)
            {
                return listed.Value;
            }

            if (choice.SelectedItem is string selectedChoice && string.IsNullOrWhiteSpace(selectedChoice) == false)
            {
                return selectedChoice;
            }

            if (string.IsNullOrWhiteSpace(choice.Text) == false)
            {
                return choice.Text;
            }
        }

        if (input is TextBox box)
        {
            return box.Text ?? string.Empty;
        }

        return FindTextBox(input)?.Text ?? string.Empty;
    }

    private static TextBox? FindTextBox(Control root)
    {
        if (root is TextBox box)
        {
            return box;
        }

        if (root is Panel panel)
        {
            foreach (var child in panel.Children.OfType<Control>())
            {
                var found = FindTextBox(child);
                if (found is not null)
                {
                    return found;
                }
            }
        }

        return null;
    }

    private ComboBox CreateWindowsPrinterCombo(string? current)
    {
        var printers = new List<string>();
        string? hint = null;
        try
        {
            printers.AddRange(WindowsPrinters.Installed());
        }
        catch (Exception exception)
        {
            hint = exception.Message;
        }

        if (string.IsNullOrWhiteSpace(current) == false
            && printers.Exists(item => string.Equals(item, current, StringComparison.OrdinalIgnoreCase)) == false)
        {
            printers.Insert(0, current);
        }

        if (printers.Count == 0)
        {
            hint ??= "Não há impressoras instaladas no Windows.";
        }

        var combo = new ComboBox
        {
            Classes = { "bo_entity_input" },
            ItemsSource = printers,
            IsEditable = true,
            Tag = PrinterDesignationRules.InputTag,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
            PlaceholderText = hint ?? "Selecionar impressora do Windows"
        };
        ToolTip.SetTip(combo, "Impressoras instaladas no Windows");

        var suppressSync = true;
        combo.SelectionChanged += (_, _) =>
        {
            if (suppressSync
                || combo.SelectedItem is not string name
                || string.IsNullOrWhiteSpace(name))
            {
                return;
            }

            // Windows thermal printing uses NetworkName as the installed printer name.
            var network = _inputs.FirstOrDefault(item => item.Key == "NetworkName").Input;
            SetTextInput(network, name);
        };

        if (string.IsNullOrWhiteSpace(current) == false)
        {
            combo.SelectedItem = printers.Find(item => string.Equals(item, current, StringComparison.OrdinalIgnoreCase));
            combo.Text = current;
        }

        suppressSync = false;
        return combo;
    }

    private static void SetTextInput(Control? input, string value)
    {
        if (input is null)
        {
            return;
        }

        if (input is DockPanel dock)
        {
            input = dock.Children.OfType<TextBox>().FirstOrDefault() ?? input;
        }

        if (input is TextBox box)
        {
            box.Text = value;
        }
    }

    private static Control AttachKeyboard(TextBox box)
    {
        var button = new Button
        {
            Classes = { "bo_touch_key" },
            Content = new Avalonia.Svg.Skia.Svg(new Uri("avares://LogicPOS.App/"))
            {
                Classes = { "bo_touch_key_icon" },
                Path = "avares://LogicPOS.App/Assets/Images/Listing/botao_teclado.svg"
            }
        };
        ToolTip.SetTip(button, "Teclado virtual");
        Avalonia.Automation.AutomationProperties.SetName(button, "Teclado virtual");
        button.Click += (_, _) =>
        {
            box.Focus();
            TouchKeyboard.Show(TouchFields.IsNumeric(box));
        };
        box.AddHandler(InputElement.PointerPressedEvent, (_, args) =>
        {
            if (args.Pointer.Type == PointerType.Touch)
            {
                box.Focus();
                TouchKeyboard.Show(TouchFields.IsNumeric(box));
            }
        }, RoutingStrategies.Tunnel);
        var dock = new DockPanel { Classes = { "bo_touch_row" } };
        DockPanel.SetDock(button, Dock.Right);
        dock.Children.Add(button);
        dock.Children.Add(box);
        return dock;
    }

    private void OnEditorCancelClick(object? sender, RoutedEventArgs e)
    {
        EditorOverlay.IsVisible = false;
        if (_overlayOnly)
        {
            OverlayDismissed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// Designação, Código e Ordem ficam sempre no topo quando existem; o resto mantém a ordem original.
    /// </summary>
    private static List<ListingField> OrderEditorFields(IEnumerable<ListingField> fields)
    {
        var ranked = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["Designation"] = 0,
            ["Name"] = 0,
            ["Code"] = 1,
            ["Ord"] = 2,
            ["Order"] = 2
        };

        return fields
            .Select((field, index) => (field, index))
            .OrderBy(item => ranked.TryGetValue(item.field.Key, out var rank) ? rank : 100)
            .ThenBy(item => item.index)
            .Select(item => item.field)
            .ToList();
    }

    private static List<string> OrderEditorGroups(IReadOnlyList<ListingField> fields)
    {
        var present = fields
            .Select(EntityEditorLayout.TabOf)
            .Where(group => string.IsNullOrWhiteSpace(group) == false)
            .Select(group => group!)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        if (present.Count == 0)
        {
            return present;
        }

        // Prefer the catalog that matches the groups present (article vs user vs customer).
        IReadOnlyList<string> preferred =
            present.Any(name => BackOfficeListingService.ArticleTabOrder.Contains(name, StringComparer.Ordinal))
                ? BackOfficeListingService.ArticleTabOrder
                : present.Any(name => BackOfficeListingService.UserTabOrder.Contains(name, StringComparer.Ordinal))
                    ? BackOfficeListingService.UserTabOrder
                    : present.Any(name => BackOfficeListingService.CustomerTabOrder.Contains(name, StringComparer.Ordinal))
                        ? BackOfficeListingService.CustomerTabOrder
                        : Array.Empty<string>();

        var ordered = new List<string>();
        foreach (var name in preferred)
        {
            if (present.Contains(name, StringComparer.Ordinal))
            {
                ordered.Add(name);
            }
        }

        foreach (var name in present)
        {
            if (ordered.Contains(name, StringComparer.Ordinal) == false)
            {
                ordered.Add(name);
            }
        }

        return ordered;
    }

    private void WireArticleRules()
    {
        foreach (var input in _inputs)
        {
            if (input.Input is CheckBox check && input.Key is "IsComposed" or "UniqueArticles")
            {
                check.IsCheckedChanged += (_, _) =>
                {
                    ApplyArticleTabs();
                    ApplyArticleFieldVisibility();
                };
            }

            if (input.Key is "TypeId" or "VatOnTableId" or "VatDirectSellingId")
            {
                var box = LookupBox(input.Input);
                if (box is null)
                {
                    continue;
                }

                box.PropertyChanged += (_, args) =>
                {
                    if (args.Property == AutoCompleteBox.TextProperty || args.Property == AutoCompleteBox.SelectedItemProperty)
                    {
                        ApplyArticleTabs();
                        ApplyArticleFieldVisibility();
                    }
                };
            }
        }
    }

    private static AutoCompleteBox? LookupBox(Control? input)
    {
        if (input is DockPanel dock)
        {
            return dock.Children.OfType<AutoCompleteBox>().FirstOrDefault();
        }

        return input as AutoCompleteBox;
    }

    private void SelectArticleTab((Button Header, Control Page, string? ShowWhen) tab)
    {
        foreach (var item in _articleTabs)
        {
            item.Header.Classes.Remove("bo_entity_tab_on");
            SetArticleTabIcon(item.Header, false);
        }

        tab.Header.Classes.Add("bo_entity_tab_on");
        SetArticleTabIcon(tab.Header, true);
        if (_articlePages is not null)
        {
            _articlePages.Content = tab.Page;
        }
    }

    // Frame height follows content; pin it to the tallest tab so switching tabs does not resize the window.
    private void PinArticlePagesHeight()
    {
        if (_articlePages is not { } pages || EditorOverlay.IsVisible == false)
        {
            return;
        }

        var current = pages.Content;
        var tallest = 0d;
        foreach (var tab in _articleTabs.Where(tab => tab.Header.IsVisible))
        {
            pages.Content = tab.Page;
            pages.UpdateLayout();
            tallest = Math.Max(tallest, pages.Bounds.Height);
        }

        pages.Content = current;
        pages.MinHeight = tallest;
    }

    private static void SetArticleTabIcon(Button header, bool on)
    {
        if (header.Content is StackPanel content
            && content.Children.OfType<Avalonia.Svg.Skia.Svg>().FirstOrDefault() is { Tag: string icon } svg)
        {
            svg.Path = ArticleIcon(icon, on);
        }
    }

    private TextBlock FieldCaption(ListingField field)
    {
        var caption = new TextBlock { Classes = { "bo_new_doc_caption" } };
        var source = FieldLabelSource(field);
        var label = UiCaption.Display(source);
        ToolTip.SetTip(caption, UiCaption.Display(ListingLabelTips.Tooltip(source)));
        caption.Inlines.Add(new Avalonia.Controls.Documents.Run(label));
        if (field.Required)
        {
            caption.Inlines.Add(new Avalonia.Controls.Documents.Run(" *")
            {
                Foreground = new SolidColorBrush(Color.Parse("#E11D48"))
            });
        }

        return caption;
    }

    private string LocalizedFieldLabel(ListingField field) => UiCaption.Display(FieldLabelSource(field));

    private string FieldLabelSource(ListingField field)
    {
        if (field.Key == "SubfamilyId")
        {
            return "Família / Sub-família";
        }

        var fallback = field.Label ?? string.Empty;
        if (string.IsNullOrWhiteSpace(field.Key))
        {
            return fallback;
        }

        return PreferenceLabels.Text("bo_field_" + field.Key, fallback);
    }

    private static IReadOnlyList<ListingChoice> LocalizedEnumChoices(ListingField field)
    {
        IEnumerable<string> names = field.Choices is { Count: > 0 } listed
            ? listed.Select(item => item.Value)
            : field.Options is { Count: > 0 } options
                ? options
                : string.IsNullOrWhiteSpace(field.Value) ? Array.Empty<string>() : [field.Value];

        return names
            .Where(name => string.IsNullOrWhiteSpace(name) == false)
            .Select(name =>
            {
                var fromCore = field.Choices?.FirstOrDefault(item =>
                    string.Equals(item.Value, name, StringComparison.Ordinal))?.Label;
                return new ListingChoice(
                    name,
                    PreferenceLabels.Text("enum_" + field.Key + "_" + name, fromCore ?? name));
            })
            .ToList();
    }

    private void ApplyArticleTabs()
    {
        foreach (var tab in _articleTabs)
        {
            tab.Header.IsVisible = ShowArticleTab(tab.ShowWhen);
        }

        var current = _articleTabs.FirstOrDefault(tab => _articlePages?.Content == tab.Page);
        if (current.Header is null || current.Header.IsVisible == false)
        {
            var next = _articleTabs.FirstOrDefault(tab => tab.Header.IsVisible);
            if (next.Header is not null)
            {
                SelectArticleTab(next);
            }
        }
    }

    private void ApplyArticleFieldVisibility()
    {
        foreach (var field in _articleFieldBlocks)
        {
            field.Block.IsVisible = ShowArticleTab(field.ShowWhen);
        }
    }

    private bool ShowArticleTab(string? showWhen)
    {
        if (string.IsNullOrWhiteSpace(showWhen))
        {
            return true;
        }

        if (showWhen == "TypeHasPrice")
        {
            return TypeHasPrice();
        }

        if (showWhen == "VatDutyFree")
        {
            return VatIsDutyFree();
        }

        return _inputs.FirstOrDefault(input => input.Key == showWhen).Input is CheckBox check && check.IsChecked == true;
    }

    private bool TypeHasPrice()
    {
        var option = ResolveLookup("TypeId");
        if (option is null || option.Id == Guid.Empty)
        {
            // Unresolved type: keep finance-related UI available (hiding prices is worse UX).
            return true;
        }

        return option.Meta is not "0";
    }

    private bool VatIsDutyFree()
    {
        foreach (var key in new[] { "VatOnTableId", "VatDirectSellingId" })
        {
            var option = ResolveLookup(key);
            if (option is not null
                && decimal.TryParse(option.Meta, NumberStyles.Number, CultureInfo.InvariantCulture, out var rate)
                && rate == 0)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Resolves a lookup by SelectedItem first, then ItemsSource label/id, then typed text match.
    /// </summary>
    private LookupOption? ResolveLookup(string key)
    {
        var input = _inputs.FirstOrDefault(item => item.Key == key).Input;
        var box = LookupBox(input);
        if (box?.SelectedItem is LookupOption selected && selected.Id != Guid.Empty)
        {
            return selected;
        }

        if (box?.ItemsSource is System.Collections.IEnumerable items)
        {
            var text = (box.Text ?? string.Empty).Trim();
            if (text.Length > 0)
            {
                foreach (var item in items)
                {
                    if (item is LookupOption option
                        && option.Id != Guid.Empty
                        && string.Equals(option.Label, text, StringComparison.CurrentCultureIgnoreCase))
                    {
                        return option;
                    }
                }
            }
        }

        return ChosenLookup(input);
    }

    private ImageChrome CreateImageChrome(ListingField field)
    {
        var pick = new ImagePick();
        var photo = new Image { Classes = { "bo_image_photo" } };
        var frame = new Border { Classes = { "bo_image_frame" }, ClipToBounds = true, Child = photo };
        var remove = new Button
        {
            Classes = { "bo_image_remove" },
            IsVisible = false,
            Content = new Avalonia.Svg.Skia.Svg(new Uri("avares://LogicPOS.App/"))
            {
                Classes = { "bo_image_action_icon" },
                Path = "avares://LogicPOS.App/Assets/Images/Documents/botao_eliminar_b.svg"
            }
        };
        ToolTip.SetTip(remove, "Remover imagem");
        var wrap = new Grid { Classes = { "bo_image_photo_wrap" }, Tag = pick };
        wrap.Children.Add(frame);
        wrap.Children.Add(remove);
        var browse = new Button
        {
            Classes = { "bo_image_browse" },
            Content = "Procurar..."
        };

        void Show(Bitmap? bitmap)
        {
            photo.Source = bitmap;
            remove.IsVisible = bitmap is not null;
        }

        remove.Click += (_, _) =>
        {
            pick.Data = string.Empty;
            pick.Extension = string.Empty;
            Show(null);
        };
        browse.Click += async (_, _) =>
        {
            var file = await PickImageAsync();
            if (file is not null)
            {
                await LoadImageAsync(pick, file, Show);
            }
        };
        DragDrop.SetAllowDrop(wrap, true);
        wrap.AddHandler(DragDrop.DropEvent, async (_, args) =>
        {
            var file = args.DataTransfer.TryGetFiles()?.OfType<IStorageFile>().FirstOrDefault();
            if (file is not null)
            {
                await LoadImageAsync(pick, file, Show);
            }
        });
        if (string.IsNullOrWhiteSpace(field.Value) == false)
        {
            Show(DecodeImage(field.Value));
            if (photo.Source is not null)
            {
                pick.Data = field.Value;
            }
        }

        return new ImageChrome(wrap, browse, remove);
    }

    private async Task<IStorageFile?> PickImageAsync()
    {
        var top = TopLevel.GetTopLevel(this);
        if (top is null)
        {
            return null;
        }

        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Imagem",
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("Imagens") { Patterns = ["*.jpg", "*.jpeg", "*.png", "*.gif", "*.bmp", "*.webp"] }]
        });
        return files.FirstOrDefault();
    }

    private async Task LoadImageAsync(ImagePick pick, IStorageFile file, Action<Bitmap?> show)
    {
        var extension = Path.GetExtension(file.Name).TrimStart('.').ToLowerInvariant();
        if (extension is not ("jpg" or "jpeg" or "png" or "gif" or "bmp" or "webp"))
        {
            EditorNotice.Text = "A imagem tem de ser jpg, png, gif, bmp ou webp.";
            return;
        }

        await using var stream = await file.OpenReadAsync();
        using var memory = new MemoryStream();
        await stream.CopyToAsync(memory);
        if (memory.Length > 2 * 1024 * 1024)
        {
            EditorNotice.Text = "A imagem não pode exceder 2 MB.";
            return;
        }

        pick.Data = Convert.ToBase64String(memory.ToArray());
        pick.Extension = extension == "jpeg" ? "jpg" : extension;
        memory.Position = 0;
        show(new Bitmap(memory));
        EditorNotice.Text = string.Empty;
    }

    private static bool HasInlineImage(ListingRow row)
        => row.Values.TryGetValue("ButtonImage", out var data) && string.IsNullOrWhiteSpace(data) == false;

    private async Task<Bitmap?> LoadListingImageAsync(ListingRow row)
    {
        string? data = null;
        if (row.Values.TryGetValue("ButtonImage", out var stored) && string.IsNullOrWhiteSpace(stored) == false)
        {
            data = stored;
        }
        else
        {
            var catalog = AppComposition.Services?.GetService<IPosCatalogService>();
            if (catalog is null)
            {
                return null;
            }

            var kind = _title switch
            {
                "Famílias" or "Families" => ButtonImageKind.Family,
                "Subfamílias" or "Subfamilies" => ButtonImageKind.Subfamily,
                _ => ButtonImageKind.Article
            };
            data = await catalog.GetButtonImageAsync(kind, row.Id);
        }

        return string.IsNullOrWhiteSpace(data) ? null : DecodeImage(data);
    }

    private static Bitmap? DecodeImage(string value)
    {
        try
        {
            var bytes = Convert.FromBase64String(value);
            return new Bitmap(new MemoryStream(bytes));
        }
        catch (FormatException)
        {
            if (File.Exists(value))
            {
                return new Bitmap(value);
            }

            return null;
        }
    }

    private sealed class ImageChrome
    {
        public ImageChrome(Control preview, Button browse, Button remove)
        {
            Preview = preview;
            Browse = browse;
            Remove = remove;
        }

        public Control Preview { get; }

        public Button Browse { get; }

        public Button Remove { get; }
    }

    private sealed class ImagePick
    {
        public string Data { get; set; } = string.Empty;

        public string Extension { get; set; } = string.Empty;
    }

    private async Task DeleteAsync(ListingRow row)
    {
        if (row.CanDelete == false)
        {
            return;
        }

        var service = Service;
        if (service is null)
        {
            return;
        }

        if (await ConfirmDeleteAsync(row) == false)
        {
            return;
        }

        var result = await service.DeleteAsync(_title, row.Id);
        Notice.Text = result.Error ?? string.Empty;
        ShowResultToast(result.Succeeded, result.Error, result.Message ?? "Registo eliminado com sucesso.");
        await ReloadAsync();
    }

    private void ShowResultToast(bool succeeded, string? error, string success)
    {
        if (succeeded)
        {
            Toast.Success(this, success);
        }
        // Erros já passam pelo BindToast de Notice / EditorNotice.
    }

    private Task<bool> ConfirmDeleteAsync(ListingRow row)
    {
        var label = DeleteLabel(row);
        ConfirmMessage.Text = _title == "Sessões de Trabalho"
            ? $"Confirma que deseja apagar a sessão «{label}»?"
            : $"Confirma que deseja apagar «{label}»?";
        return ShowConfirmAsync();
    }

    private Task<bool> ConfirmActionAsync(string message)
    {
        ConfirmMessage.Text = message;
        return ShowConfirmAsync();
    }

    private Task<bool> ShowConfirmAsync()
    {
        _deleteConfirm = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        ConfirmOverlay.IsVisible = true;
        // Focus Não so Enter/Escape cancel instead of confirming.
        Dispatcher.UIThread.Post(() => ConfirmNoButton.Focus(), DispatcherPriority.Input);
        return _deleteConfirm.Task;
    }

    private static string DeleteLabel(ListingRow row)
    {
        if (row.Values.TryGetValue("Designation", out var designation) && string.IsNullOrWhiteSpace(designation) == false)
        {
            return designation;
        }

        if (row.Values.TryGetValue("Name", out var name) && string.IsNullOrWhiteSpace(name) == false)
        {
            return name;
        }

        if (row.Values.TryGetValue("Code", out var code) && string.IsNullOrWhiteSpace(code) == false)
        {
            return code;
        }

        if (row.Values.TryGetValue("Number", out var number) && string.IsNullOrWhiteSpace(number) == false)
        {
            return number;
        }

        return row.Id.ToString();
    }

    private void OnDeleteConfirmYesClick(object? sender, RoutedEventArgs e) => CompleteDeleteConfirm(true);

    private void OnDeleteConfirmNoClick(object? sender, RoutedEventArgs e) => CompleteDeleteConfirm(false);

    private void OnConfirmOverlayKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape || ConfirmOverlay.IsVisible == false)
        {
            return;
        }

        e.Handled = true;
        CompleteDeleteConfirm(false);
    }

    private void CompleteDeleteConfirm(bool confirmed)
    {
        ConfirmOverlay.IsVisible = false;
        _deleteConfirm?.TrySetResult(confirmed);
        _deleteConfirm = null;
    }

    private async Task RunActionAsync(string action)
    {
        if (action is "stock-in" or "stock-out")
        {
            OpenPrompt(action, "Quantidade", "Quantidade a movimentar", "1");
            return;
        }

        if (action is "cash-in" or "cash-out")
        {
            OpenPrompt(action, "Caixa", "Valor", "0,00");
            return;
        }

        if (action == "open-session")
        {
            OpenPrompt(action, "Abrir sessão", "Valor inicial em caixa", "0,00");
            return;
        }

        if (action == "restore")
        {
            OpenPrompt(action, "Restaurar", "Escreva RESTAURAR para substituir a base atual.", string.Empty);
            return;
        }

        if (action is "import-articles" or "import-customers")
        {
            await ImportAsync(action);
            return;
        }

        if (action == "restore-file")
        {
            await RestoreFileAsync();
            return;
        }

        if (action == "apply-privileges")
        {
            if (EditorOverlay.IsVisible == false || _inputs.Any(input => input.Key.StartsWith("perm:", StringComparison.Ordinal)) == false)
            {
                Notice.Text = "Abra o perfil, marque os privilégios e volte a aplicar.";
                return;
            }

            await SaveEditorAsync();
            if (this.FindAncestorOfType<BackOfficeWindow>() is BackOfficeWindow office)
            {
                await office.ApplyMenuAccessAsync();
            }

            return;
        }

        if (action == "undo-receipt")
        {
            if (Grid.SelectedItem is not ListingRow receipt || receipt.Id == Guid.Empty)
            {
                Notice.Text = "Selecione o recibo.";
                return;
            }

            OpenPrompt(action, "Anular recibo", "Motivo da anulação", string.Empty);
            return;
        }

        if (action == "open-report")
        {
            await OpenReportAsync();
            return;
        }

        if (action is "saft-year" or "saft-month")
        {
            await ExportSaftUiAsync(action, null);
            return;
        }

        if (action is "export-saft" or "saft-period")
        {
            var start = Period.StartDate;
            var end = Period.EndDate;
            await ExportSaftUiAsync(action, $"{start:yyyy-MM-dd}|{end:yyyy-MM-dd}");
            return;
        }

        if (action == "open-audit")
        {
            var start = Period.StartDate;
            var end = Period.EndDate;
            await ExecuteAsync(action, null, $"{start:yyyy-MM-dd}|{end:yyyy-MM-dd}");
            return;
        }

        if (action == "register-at")
        {
            if (Grid.SelectedItem is not ListingRow series)
            {
                Notice.Text = "Selecione a série.";
                return;
            }

            await ExecuteAsync(action, series.Id, null);
            return;
        }

        if (action == "request-agt")
        {
            OpenPrompt(action, "AGT", "Tipo de documento", "FT");
            return;
        }

        if (action == "agt-consult")
        {
            if (Grid.SelectedItem is not ListingRow document || string.IsNullOrWhiteSpace(document["Number"]))
            {
                Notice.Text = "Selecione o documento.";
                return;
            }

            await ExecuteAsync(action, null, document["Number"]);
            return;
        }

        var selected = (Grid.SelectedItem as ListingRow)?.Id;
        await ExecuteAsync(action, selected, null);
    }

    private void OpenPrompt(string action, string title, string label, string value)
    {
        _pendingAction = action;
        PromptTitle.Text = title;
        PromptLabel.Text = label;
        PromptValue.MaxLength = action == "undo-receipt" ? DocumentStatusReason.MaxLength : 0;
        PromptValue.Text = value;
        PromptOverlay.IsVisible = true;
    }

    private async void OnPromptConfirmClick(object? sender, RoutedEventArgs e)
    {
        var action = _pendingAction;
        PromptOverlay.IsVisible = false;
        if (action is null)
        {
            return;
        }

        if (action is "restore" or "restore-file")
        {
            if (DatabaseRestoreSafety.IsConfirmWord(PromptValue.Text) == false)
            {
                Notice.Text = "Restauração cancelada.";
                _pendingRestorePath = null;
                return;
            }

            var path = action == "restore-file"
                ? _pendingRestorePath
                : (Grid.SelectedItem as ListingRow)?["Path"];
            _pendingRestorePath = null;
            await ExecuteAsync("restore", null, path);
            return;
        }

        await ExecuteAsync(action, (Grid.SelectedItem as ListingRow)?.Id, PromptValue.Text);
    }

    private void OnPromptCancelClick(object? sender, RoutedEventArgs e)
    {
        PromptOverlay.IsVisible = false;
        _pendingRestorePath = null;
    }

    private async Task ImportAsync(string action)
    {
        var top = TopLevel.GetTopLevel(this);
        if (top is null)
        {
            return;
        }

        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Importar",
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("Excel") { Patterns = ["*.xlsx"] }]
        });
        var file = files.FirstOrDefault();
        if (file is null)
        {
            return;
        }

        await using var stream = await file.OpenReadAsync();
        using var memory = new MemoryStream();
        await stream.CopyToAsync(memory);
        ExcelPreview.Sheet sheet;
        try
        {
            sheet = ExcelPreview.Read(memory.ToArray());
        }
        catch (Exception)
        {
            Notice.Text = "Não foi possível ler o ficheiro Excel.";
            return;
        }

        if (sheet.Rows.Count == 0)
        {
            Notice.Text = "O ficheiro não tem linhas para importar.";
            return;
        }

        ShowImportPreview(action, file.Name, sheet);
    }

    private void ShowImportPreview(string action, string fileName, ExcelPreview.Sheet sheet)
    {
        _importAction = action;
        _importFileName = fileName;
        _importSheet = sheet;
        _importRows.Clear();
        foreach (var cells in sheet.Rows)
        {
            _importRows.Add(new ImportLine(cells));
        }

        ImportTitle.Text = action == "import-customers" ? "Importar Clientes" : "Importar Artigos";
        ImportGrid.Columns.Clear();
        var starIndex = sheet.Headers.Count > 1 ? 1 : 0;
        for (var index = 0; index < sheet.Headers.Count; index++)
        {
            if (sheet.Headers[index] is "Designation" or "Name" or "Designação" or "Nome")
            {
                starIndex = index;
                break;
            }
        }

        for (var index = 0; index < sheet.Headers.Count; index++)
        {
            var titleWidth = Math.Max(120, sheet.Headers[index].Length * 8 + 64);
            var flexible = index == starIndex;
            ImportGrid.Columns.Add(new DataGridTextColumn
            {
                Header = sheet.Headers[index],
                Binding = new Binding($"[c{index}]"),
                MinWidth = titleWidth,
                MaxWidth = flexible ? double.PositiveInfinity : Math.Max(280, titleWidth),
                Width = flexible
                    ? new DataGridLength(1, DataGridLengthUnitType.Star)
                    : new DataGridLength(1, DataGridLengthUnitType.Auto)
            });
        }

        ImportGrid.Columns.Add(ImportRemoveColumn());
        ImportGrid.ItemsSource = _importRows;
        UpdateImportNotice();
        ImportOverlay.IsVisible = true;
    }

    private DataGridTemplateColumn ImportRemoveColumn()
    {
        return new DataGridTemplateColumn
        {
            Header = string.Empty,
            CanUserSort = false,
            CanUserReorder = false,
            MinWidth = 36,
            MaxWidth = 36,
            Width = new DataGridLength(36),
            CellTemplate = new FuncDataTemplate<ImportLine>((line, _) =>
            {
                var button = new Button { Classes = { "bo_doc_icon_button" } };
                ToolTip.SetTip(button, "Remover");
                button.Content = new Avalonia.Svg.Skia.Svg(new Uri("avares://LogicPOS.App/"))
                {
                    Classes = { "bo_doc_row_icon" },
                    Path = "avares://LogicPOS.App/Assets/Images/Documents/botao_eliminar_b.svg"
                };
                button.Click += (_, _) =>
                {
                    var current = button.DataContext as ImportLine
                        ?? button.FindAncestorOfType<DataGridRow>()?.DataContext as ImportLine
                        ?? line;
                    RemoveImportLine(current);
                };
                return button;
            }, false)
        };
    }

    private void OnImportRemoveClick(object? sender, RoutedEventArgs e)
    {
        var selected = ImportGrid.SelectedItems.OfType<ImportLine>().ToList();
        if (selected.Count == 0)
        {
            ImportNotice.Text = "Selecione as linhas a remover.";
            return;
        }

        foreach (var line in selected)
        {
            _importRows.Remove(line);
        }

        UpdateImportNotice();
    }

    private async void OnImportConfirmClick(object? sender, RoutedEventArgs e)
    {
        if (_importSheet is null)
        {
            return;
        }

        if (_importRows.Count == 0)
        {
            ImportNotice.Text = "Não há linhas para importar.";
            return;
        }

        var action = _importAction;
        var fileName = _importFileName;
        var bytes = ExcelPreview.Write(_importSheet.Headers, _importRows.Select(line => line.Cells), _importSheet.HasHeader);
        ImportOverlay.IsVisible = false;
        await ExecuteAsync(action, null, fileName + "\n" + Convert.ToBase64String(bytes));
    }

    private void OnImportCancelClick(object? sender, RoutedEventArgs e) => ImportOverlay.IsVisible = false;

    private void RemoveImportLine(ImportLine line)
    {
        _importRows.Remove(line);
        UpdateImportNotice();
    }

    private void UpdateImportNotice()
    {
        ImportNotice.Text = _importRows.Count == 1
            ? "1 linha. Selecione as que não quer importar."
            : $"{_importRows.Count} linhas. Selecione as que não quer importar.";
    }

    private sealed class ImportLine
    {
        public ImportLine(string[] cells) => Cells = cells;

        public string[] Cells { get; }

        public string this[string key]
        {
            get
            {
                if (key.Length > 1 && key[0] == 'c' && int.TryParse(key.AsSpan(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out var index)
                    && index >= 0 && index < Cells.Length)
                {
                    return Cells[index];
                }

                return string.Empty;
            }
        }
    }

    /// <summary>Picks a .db backup, then asks to type RESTAURAR — used by Sistema → Restaurar de ficheiro.</summary>
    public Task RestoreFromExternalFileAsync() => RestoreFileAsync();

    private async Task RestoreFileAsync()
    {
        var top = TopLevel.GetTopLevel(this);
        if (top is null)
        {
            return;
        }

        var files = await top.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Restaurar de ficheiro",
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("Backup logicPOS") { Patterns = ["*.db"] }
            ]
        });
        if (files.Count == 0)
        {
            return;
        }

        var path = files[0].TryGetLocalPath();
        if (string.IsNullOrWhiteSpace(path))
        {
            Notice.Text = "Não foi possível aceder ao ficheiro selecionado.";
            return;
        }

        var livePath = ResolveLiveDatabasePath();
        if (string.IsNullOrWhiteSpace(livePath) == false)
        {
            var validation = DatabaseRestoreSafety.ValidateCandidateFile(livePath, path);
            if (validation is not null)
            {
                Notice.Text = validation;
                return;
            }
        }

        _pendingRestorePath = path;
        OpenPrompt(
            "restore-file",
            "Restaurar",
            DatabaseRestoreSafety.FileRestorePromptLabel(path),
            string.Empty);
    }

    private static string? ResolveLiveDatabasePath()
    {
        try
        {
            var configuration = AppComposition.Services?
                .GetService(typeof(Microsoft.Extensions.Configuration.IConfiguration))
                as Microsoft.Extensions.Configuration.IConfiguration;
            var connection = configuration?["DatabaseSettings:ConnectionString"] ?? "Data Source=logicpos.db";
            var dataSource = new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder(connection).DataSource;
            return string.IsNullOrWhiteSpace(dataSource) ? null : SqliteDataPath.Resolve(dataSource);
        }
        catch
        {
            return null;
        }
    }

    private async Task OpenReportAsync()
    {
        if (Grid.SelectedItem is not ListingRow row)
        {
            Notice.Text = "Selecione um relatório.";
            return;
        }

        var service = Service;
        if (service is null)
        {
            return;
        }

        var start = Period.StartDate;
        var end = Period.EndDate;
        var result = await service.RunActionAsync("open-report", row.Id, $"{start:yyyy-MM-dd}|{end:yyyy-MM-dd}");
        if (result.Succeeded && string.IsNullOrWhiteSpace(result.Message) == false && File.Exists(result.Message))
        {
            Process.Start(new ProcessStartInfo(result.Message) { UseShellExecute = true });
            Notice.Text = "Relatório aberto.";
            return;
        }

        Notice.Text = result.Error ?? "Não foi possível abrir o relatório.";
    }

    private async Task ExecuteAsync(string action, Guid? id, string? extra)
    {
        var service = Service;
        if (service is null)
        {
            return;
        }

        // SAF-T actions never use the generic "open temp file" path.
        if (IsSaftAction(action))
        {
            await ExportSaftUiAsync(action, extra);
            return;
        }

        var result = await service.RunActionAsync(action, id, extra);
        if (result.Succeeded && action == "undo-receipt")
        {
            DocumentListingRefresh.NotifyChanged(this);
        }

        if (result.Succeeded && string.IsNullOrWhiteSpace(result.Message) == false && File.Exists(result.Message))
        {
            Process.Start(new ProcessStartInfo(result.Message) { UseShellExecute = true });
            Notice.Text = "Ficheiro aberto.";
            await ReloadAsync();
            return;
        }

        var message = result.Error ?? result.Message ?? string.Empty;
        await ReloadAsync();
        if (IsSeriesFiscalAction(action) && string.IsNullOrWhiteSpace(message) == false)
        {
            // Reload clears Notice via ApplyFilter — keep the fiscal result until Ok.
            ShowResultDialog(SeriesFiscalTitle(action), message);
            return;
        }

        Notice.Text = message;
    }

    private static bool IsSaftAction(string action)
        => action is "export-saft" or "saft-year" or "saft-month" or "saft-period";

    private static bool IsSeriesFiscalAction(string action)
        => action is "register-at" or "request-agt" or "request-series";

    private static string SeriesFiscalTitle(string action)
        => action is "request-agt" or "request-series" ? "Série AGT" : "Comunicar série fiscal";

    private void ShowResultDialog(string title, string message)
    {
        ResultTitle.Text = title;
        ResultText.Text = message;
        ResultOverlay.IsVisible = true;
    }

    private void OnResultCloseClick(object? sender, RoutedEventArgs e)
        => ResultOverlay.IsVisible = false;

    /// <summary>
    /// Saves SAF-T to PATH_SAFTPT (or a SaveFilePicker), shows the Resx success path,
    /// and surfaces validation issues without opening the API temp file.
    /// </summary>
    private async Task ExportSaftUiAsync(string action, string? extra)
    {
        var service = Service;
        if (service is null)
        {
            return;
        }

        // ListingBusy covers the grid; also disable the header action so the user cannot re-click.
        ActionBar.IsEnabled = false;
        Notice.Text = "A exportar...";
        Busy.Show("A exportar...");
        // Yield so the overlay paints before the long fiscal export.
        await Task.Yield();

        ListingSaveResult result;
        try
        {
            result = await SaftExportUi.RunExportAsync(service, action, extra);
        }
        finally
        {
            Busy.Hide();
            ActionBar.IsEnabled = true;
        }

        var notice = await SaftExportUi.FormatResultAsync(result, TopLevel.GetTopLevel(this));
        // Reload first: ApplyFilter would otherwise overwrite the success notice.
        await ReloadAsync();
        if (string.IsNullOrWhiteSpace(notice) == false)
        {
            ShowResultDialog(SaftExportUi.ExportDialogTitle(), notice);
            return;
        }

        Notice.Text = notice;
    }

    private void ApplyListingChromeVisibility()
    {
        if (_isDeviceListing)
        {
            Grid.IsVisible = false;
            CardList.IsVisible = false;
            DeviceCardScroll.IsVisible = true;
        }
        else
        {
            Grid.IsVisible = _portrait == false;
            CardList.IsVisible = _portrait;
            DeviceCardScroll.IsVisible = false;
        }
    }

    // ── Portrait layout ──

    private void OnListingLayoutUpdated(object? sender, EventArgs e) => RelayoutForViewport();

    private void RelayoutForViewport()
    {
        if (PortraitChrome.TryUpdate(this, ref _viewport, out _portrait) == false)
        {
            return;
        }

        MobileBar.IsVisible = _portrait;
        DesktopTools.IsVisible = _portrait == false;
        ApplyListingChromeVisibility();

        PortraitChrome.FitOverlay(EditorFrame, this, 1080, 720, lockHeight: false);
        if (PromptFrame is not null)
        {
            PortraitChrome.FitOverlay(PromptFrame, this, 480, 320, lockHeight: false);
        }

        if (_portrait == false)
        {
            FilterSheet.IsVisible = false;
            MoreSheet.IsVisible = false;
            RestoreFilterControls();
        }

        ApplyFilter();
    }

    private Control BuildCard(ListingRow row)
    {
        var title = CardText(row, 0);
        var subtitle = CardText(row, 1);
        var meta = CardText(row, 2);
        return PortraitChrome.Card(title, subtitle, meta, row);
    }

    // ── Device card grid ──

    private void PopulateDeviceCards(IReadOnlyList<ListingRow> rows)
    {
        DeviceCardGrid.ItemsSource = null;
        var cards = new List<Control>(rows.Count);
        foreach (var row in rows)
        {
            cards.Add(BuildDeviceCard(row));
        }

        DeviceCardGrid.ItemsSource = cards;
    }

    private Control BuildDeviceCard(ListingRow row)
    {
        var designation = row["Designation"];
        if (string.IsNullOrWhiteSpace(designation))
        {
            designation = row["Name"];
        }

        if (string.IsNullOrWhiteSpace(designation))
        {
            designation = "(sem nome)";
        }

        var code = row["Code"];
        var isDeleted = string.Equals(row["Disabled"], "Sim", StringComparison.OrdinalIgnoreCase);

        // ── Header: status dot + title + #code ──
        var statusDot = new Border
        {
            Classes = { "bo_device_card_status" },
            Background = isDeleted
                ? new SolidColorBrush(Color.Parse("#E53E3E"))
                : new SolidColorBrush(Color.Parse("#8CC63F"))
        };
        var titleBlock = new TextBlock
        {
            Classes = { "bo_device_card_title" },
            Text = designation,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        var codeBlock = new TextBlock
        {
            Classes = { "bo_device_card_code" },
            Text = string.IsNullOrWhiteSpace(code) ? string.Empty : $"#{code}"
        };
        var header = new DockPanel { Classes = { "bo_device_card_header" } };
        DockPanel.SetDock(statusDot, Dock.Left);
        DockPanel.SetDock(codeBlock, Dock.Right);
        header.Children.Add(statusDot);
        header.Children.Add(codeBlock);
        header.Children.Add(titleBlock);

        // ── Body: large centered SVG illustration ──
        var iconUri = BackOfficePageIcons.UriFor(_title);
        var body = new Border { Classes = { "bo_device_card_body" } };
        if (string.IsNullOrWhiteSpace(iconUri) == false)
        {
            body.Child = new Avalonia.Svg.Skia.Svg(new Uri("avares://LogicPOS.App/"))
            {
                Classes = { "bo_device_card_icon" },
                Path = iconUri
            };
        }

        // ── Meta lines ──
        var metaPanel = new StackPanel { Classes = { "bo_device_card_meta" } };
        if (DeviceMetaKeys.TryGetValue(_title, out var metaKeys))
        {
            foreach (var key in metaKeys)
            {
                var value = row[key];
                if (string.IsNullOrWhiteSpace(value))
                {
                    continue;
                }

                metaPanel.Children.Add(new TextBlock
                {
                    Classes = { "bo_device_card_meta_line" },
                    Text = value,
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
            }
        }

        // ── Footer action row ──
        var actions = new StackPanel
        {
            Classes = { "bo_device_card_actions" },
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right
        };

        if (_deviceCanEdit)
        {
            var editButton = new Button { Classes = { "bo_device_card_action" } };
            editButton.Content = new Avalonia.Svg.Skia.Svg(new Uri("avares://LogicPOS.App/"))
            {
                Classes = { "bo_device_card_action_icon" },
                Path = "avares://LogicPOS.App/Assets/Images/Documents/botao_editar_b.svg"
            };
            ToolTip.SetTip(editButton, "Editar");
            var editRow = row;
            editButton.Click += (_, _) => _ = EditAsync(editRow.Id);
            actions.Children.Add(editButton);
        }

        if (_deviceCanDelete && row.CanDelete)
        {
            var deleteButton = new Button { Classes = { "bo_device_card_action" } };
            deleteButton.Content = new Avalonia.Svg.Skia.Svg(new Uri("avares://LogicPOS.App/"))
            {
                Classes = { "bo_device_card_action_icon" },
                Path = "avares://LogicPOS.App/Assets/Images/Documents/botao_eliminar_b.svg"
            };
            ToolTip.SetTip(deleteButton, "Eliminar");
            var deleteRow = row;
            deleteButton.Click += (_, _) => _ = DeleteAsync(deleteRow);
            actions.Children.Add(deleteButton);
        }

        // ── Assemble card ──
        var card = new StackPanel { Classes = { "bo_device_card_content" } };
        card.Children.Add(header);
        card.Children.Add(body);
        if (metaPanel.Children.Count > 0)
        {
            card.Children.Add(metaPanel);
        }

        card.Children.Add(actions);

        var border = new Border
        {
            Classes = { "bo_device_card" },
            Child = card,
            Tag = row
        };
        border.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(border).Properties.IsLeftButtonPressed && _deviceCanEdit)
            {
                _ = EditAsync(row.Id);
            }
        };

        return border;
    }

    private string CardText(ListingRow row, int index)
    {
        if (index >= _cardKeys.Count)
        {
            return string.Empty;
        }

        var key = _cardKeys[index];
        return row.Values.TryGetValue(key, out var value) ? value : string.Empty;
    }

    private async void OnCardTapped(object? sender, TappedEventArgs e)
    {
        ListingRow? row = null;
        if (e.Source is Visual visual)
        {
            row = visual.FindAncestorOfType<ListBoxItem>()?.Content as ListingRow
                ?? visual.FindAncestorOfType<ListBoxItem>()?.DataContext as ListingRow
                ?? visual.FindAncestorOfType<Border>()?.DataContext as ListingRow
                ?? visual.FindAncestorOfType<Border>()?.Tag as ListingRow;
        }

        row ??= CardList.SelectedItem as ListingRow;
        if (row is null)
        {
            return;
        }

        await OpenRowAsync(row);
    }

    private async Task OpenRowAsync(ListingRow row)
    {
        if (ShowsDocument)
        {
            await OpenListedDocumentAsync(row);
            return;
        }

        if (_canEdit)
        {
            await EditAsync(row.Id);
        }
    }

    private void OnMobileSearchChanged(object? sender, TextChangedEventArgs e)
    {
        SearchBox.Text = MobileSearchBox.Text;
        if (_title != "Códigos-postais")
        {
            ApplyFilter();
        }
    }

    private void OnSearchKeyUp(object? sender, Avalonia.Input.KeyEventArgs e)
    {
        if (e.Key != Avalonia.Input.Key.Enter)
        {
            return;
        }

        if (_title == "Códigos-postais")
        {
            ReloadPostalNow();
            return;
        }

        ApplyFilter();
    }

    private void OnMobileFilterClick(object? sender, RoutedEventArgs e)
    {
        _dateFiltersHome ??= DateFilters.Parent as Panel;
        var modeOnSheet = false;
        if (ModeBox.IsVisible && ArticleStatusFilterField.Parent != FilterSheetHost)
        {
            _modeFieldHome = ArticleStatusFilterField.Parent as Panel;
            _modeFieldIndex = _modeFieldHome?.Children.IndexOf(ArticleStatusFilterField) ?? -1;
            _modeFieldHome?.Children.Remove(ArticleStatusFilterField);
            modeOnSheet = true;
        }

        if (DateFilters.Parent is Panel dateParent)
        {
            dateParent.Children.Remove(DateFilters);
        }

        DateFilters.IsVisible = UsesDateFilter(_title)
            || CustomerFilterField.IsVisible
            || ArticleFamilyFilterField.IsVisible
            || (modeOnSheet == false && ArticleStatusFilterField.Parent == DateFilters && ArticleStatusFilterField.IsVisible);
        if (FilterSheetHost.Children.Contains(DateFilters) == false)
        {
            FilterSheetHost.Children.Add(DateFilters);
        }

        if (modeOnSheet || ArticleStatusFilterField.Parent == FilterSheetHost)
        {
            if (FilterSheetHost.Children.Contains(ArticleStatusFilterField))
            {
                FilterSheetHost.Children.Remove(ArticleStatusFilterField);
            }

            FilterSheetHost.Children.Add(ArticleStatusFilterField);
        }

        FilterSheet.IsVisible = true;
    }

    private void OnMobileFilterApplyClick(object? sender, RoutedEventArgs e)
    {
        ApplyFilter();
        FilterSheet.IsVisible = false;
        RestoreFilterControls();
    }

    private void OnMobileFilterCloseClick(object? sender, RoutedEventArgs e)
    {
        FilterSheet.IsVisible = false;
        RestoreFilterControls();
    }

    private void RestoreFilterControls()
    {
        if (ArticleStatusFilterField.Parent == FilterSheetHost)
        {
            FilterSheetHost.Children.Remove(ArticleStatusFilterField);
            if (_modeFieldHome is Panel home)
            {
                var index = _modeFieldIndex < 0
                    ? home.Children.Count
                    : Math.Min(_modeFieldIndex, home.Children.Count);
                home.Children.Insert(index, ArticleStatusFilterField);
            }
        }

        if (DateFilters.Parent == FilterSheetHost)
        {
            FilterSheetHost.Children.Remove(DateFilters);
            _dateFiltersHome?.Children.Insert(0, DateFilters);
            DockPanel.SetDock(DateFilters, Dock.Left);
        }
    }

    private void OnMobileMoreClick(object? sender, RoutedEventArgs e)
    {
        MoreSheet.IsVisible = true;
    }

    private void OnMobileMoreCloseClick(object? sender, RoutedEventArgs e)
        => MoreSheet.IsVisible = false;
}
