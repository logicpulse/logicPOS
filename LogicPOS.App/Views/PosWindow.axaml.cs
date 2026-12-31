using System.Globalization;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using LogicPOS.App.Branding;
using LogicPOS.App.Hardware;
using LogicPOS.Core;
using LogicPOS.Core.Authentication;
using LogicPOS.Core.BackOffice;
using LogicPOS.Core.FrontOffice;
using LogicPOS.Domain.Entities.Finance.Calculations;
using LogicPOS.Persistence.Interceptors;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace LogicPOS.App.Views;

public partial class PosWindow : UserControl, IOfficeSurface
{
    private const string ClockIconPath = "avares://LogicPOS.App/Assets/Images/BackOffice/icon_clock_w.svg";

    private string _userName;
    private string _terminalName = string.Empty;
    private BackOfficeWindow? _backOffice;
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _relayoutTimer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private readonly Dictionary<string, Bitmap> _bitmaps = new();

    private readonly List<Control> _menuControls = new();
    private PosLayout _layout = PosLayout.For(1920, 1080);
    private UiViewport _viewport = new(1920, 1080);
    private PosCatalog _catalog = PosCatalog.Empty;
    private TextBlock? _terminalLabel;
    private TextBlock? _clockDateLabel;
    private TextBlock? _clockTimeLabel;
    private Button? _familyPrevious;
    private Button? _familyNext;
    private Button? _subfamilyPrevious;
    private Button? _subfamilyNext;
    private Button? _articlePrevious;
    private Button? _articleNext;
    private Guid? _familyId;
    private Guid? _subfamilyId;
    private bool _showFavorites;
    private PortraitBrowseTab _portraitTab = PortraitBrowseTab.Favorites;
    /// <summary>
    /// In Subfamilies: true = tree root (families); false = children of the selected family.
    /// </summary>
    private bool _subfamilyTreeAtRoot;
    private string _articleSearch = string.Empty;
    private TextBox? _articleSearchBox;
    private int _familyPage;
    private int _subfamilyPage;
    private int _articlePage;
    private int _menuVersion;

    private enum PortraitBrowseTab
    {
        Favorites,
        Families,
        Subfamilies
    }
    private readonly PosTicket _ticket = new();
    private readonly ScannerInputReader _scanner;
    private TextBlock? _amountDue;
    private TextBlock? _ticketTotal;
    private ScrollViewer? _ticketLines;
    private StackPanel? _ticketRows;
    private TextBlock? _keypadValue;
    private TextBox? _pinEntry;
    private Grid? _quantityPad;
    private Grid? _pinPad;
    private StackPanel? _splitHost;
    private TextBlock? _splitNotice;
    private StackPanel? _splitList;
    private ScrollViewer? _splitScroll;
    private readonly List<SplitSeat> _splitSeats = new();
    private int _splitPeople;
    private bool _splitFilling;
    private bool _orderListMode;
    private int _orderSelectedIndex = -1;
    private bool _orderEditBusy;
    private Guid? _openOrderId;
    private TablePurpose _tablePurpose;
    private PosTicketLine? _moveLine;
    private PosTableSlot? _currentTable;
    private readonly List<PosTicketLine> _orderLines = new();
    private int _orderTicketCount;
    private TextBlock? _currentTableLabel;
    private List<PosTableSlot> _tableSlots = new();
    private decimal _tablesOrdersTotal;
    private string _tableFilter = "all";
    private Guid? _tablePlaceId;
    private string? _pickedTableKey;
    private Guid? _ordersViewTableId;
    private IReadOnlyList<PosOpenOrder> _ordersViewItems = Array.Empty<PosOpenOrder>();
    private int _tablesPage;
    private int _tablesPlacesPage;
    private const int TablesPerPage = 15;
    private const int TablesPlacesPerPage = 3;
    private const double TablesPlaceColumnWidth = 128;
    private Guid? _pendingUserId;
    private string _pendingUserName = string.Empty;
    private const string VoltaRefundPreferenceToken = "POS_VOLTA_REFUND_ENABLED";

    private FrontOfficeAccess _access = FrontOfficeAccess.All;
    private bool _voltaRefundEnabled = true;
    private string? _sessionAction;
    private bool _dayOpen;
    private bool _terminalOpen;
    private decimal _cashTotal;
    private TextBlock? _sessionStateLabel;
    private readonly Dictionary<string, Button> _toolbarButtons = new();
    private readonly Dictionary<string, Button> _padButtons = new();
    private PosCustomer? _saleCustomer;
    private bool _replaceKeypad;
    private bool _priceTyping;
    private decimal _priceMoney;
    private PosArticle? _pendingPriceArticle;
    private TicketPrompt _prompt = TicketPrompt.None;
    private StockManagementView? _stockView;
    /// <summary>
    /// True durante ActivateHostedAsync — evita tempestade de Relayout por SizeChanged no Android.
    /// </summary>
    private bool _openingHost;
    private int _relayoutGeneration;
    private int _chromeBuildGeneration;

    private enum TicketPrompt
    {
        None,
        Delete,
        DeleteNewLine,
        DeleteOrderLine,
        DeleteOpenOrder,
        DeleteOpenOrdersAll,
        CloseDay,
        Logout,
        Quantity,
        Price,
        Weight,
        Discount,
        Barcode,
        Card,
        ChangeUser,
        OpenDrawer,
        Split,
        CloseBill,
        Notice
    }

    private Guid? _pendingDeleteOrderId;

    private enum TablePurpose
    {
        Browse,
        ChangeOrder,
        MoveLine
    }

    public PosWindow()
        : this(string.Empty)
    {
    }

    public PosWindow(string userName)
    {
        _userName = userName;
        var configuration = AppComposition.Services?.GetService<IConfiguration>();
        _scanner = ScannerInputReader.FromConfiguration(configuration);
        _scanner.Captured += OnScannerCaptured;
        _scanner.Discarded += OnScannerDiscarded;
        InitializeComponent();
        // The startup scrim sits above the toolbar. A click on BackOffice must still reach it.
        StartupOverlay.AddHandler(
            InputElement.PointerPressedEvent,
            OnStartupOverlayPointerPressed,
            RoutingStrategies.Tunnel,
            handledEventsToo: true);
        EnglishUi.Apply(this);
        // FO dialog titlebars already show the page name; hide inner BO page titles in code.
        FoDialogChrome.ApplyHosted(DocumentsHost);
        FoDialogChrome.ApplyHosted(ReceiptHost);
        FoDialogChrome.ApplyHosted(EntityHost);
        ApplyFoListingTitleIcon(DocumentsTitleIcon, "Documentos");
        ApplyFoListingTitleIcon(ReceiptTitleIcon, "Emissão Recibos");
        ApplyFoListingTitleIcon(StockTitleIcon, "Gestão de Stocks");
        ListingNotice.BindToast(VoltaNotice, this);
        ListingNotice.BindToast(SessionNotice, this);
        DevEditionBanner.Apply(DevBanner);
        NewDocumentHost.PreviewRequested += async (path, title, documentId) =>
            await ShowPdfAsync(path, title, documentId);
        ReportsHost.PreviewRequested += async (path, title, exports) => await ShowPdfAsync(path, title, exports: exports);
        ReportsHost.Closed += (_, _) => ReportsOverlay.IsVisible = false;
        StartupHost.Finished += OnStartupWizardFinished;
        FirstSaleTipHost.Dismissed += (_, _) => FirstSaleTipOverlay.IsVisible = false;
        BuildKeypad();
        TouchFields.Attach(this);
        AddHandler(KeyDownEvent, OnWindowKeyDown, RoutingStrategies.Tunnel);
        AddHandler(KeyUpEvent, OnShortcutKeyUp, RoutingStrategies.Tunnel, handledEventsToo: true);
        _clock.Tick += (_, _) => UpdateClock();
        _relayoutTimer.Tick += (_, _) =>
        {
            _relayoutTimer.Stop();
            RelayoutForViewport();
        };
        SizeChanged += (_, _) =>
        {
            if (_openingHost)
            {
                return;
            }

            _relayoutTimer.Stop();
            _relayoutTimer.Start();
        };
        DetachedFromVisualTree += (_, _) =>
        {
            _clock.Stop();
            _relayoutTimer.Stop();
            _scanner.Reset();
            _scanner.Captured -= OnScannerCaptured;
            _scanner.Discarded -= OnScannerDiscarded;
        };
    }

    public event EventHandler? LoggedOut;

    /// <summary>
    /// Shared startup for desktop shell and Android host (Window.Opened is not available on UserControl).
    /// </summary>
    public async Task ActivateHostedAsync()
    {
        try
        {
            await OpenAsync();
        }
        catch (Exception exception)
        {
            App.WriteCrash("PosWindow.OpenAsync", exception);
        }
    }

    private async Task OpenAsync()
    {
        _openingHost = true;
        try
        {
            // Yield antes do chrome pesado — no Android o overlay de login ainda está por cima.
            await YieldUiAsync();

            // Só mede o viewport; o chrome completo constrói-se uma vez após o catálogo.
            ApplyViewportMetrics(force: true);
            UpdateClock();
            _clock.Start();

            await YieldUiAsync();

            var services = AppComposition.Services;
            if (services is null)
            {
                await BuildChromeAndMenusAsync();
                return;
            }

            _terminalName = await Task.Run(async () =>
                    await services.GetRequiredService<ILoginService>().GetFirstTerminalNameAsync() ?? string.Empty)
                .ConfigureAwait(true);
            // Read once: a change on the terminal only applies the next time the front office opens
            _screen = await Task.Run(() => services.GetRequiredService<ILoginService>().GetFrontOfficeScreenAsync())
                .ConfigureAwait(true);
            await LoadShortcutsAsync(services);
            await PrepareLinesWindowAsync(services);

            await YieldUiAsync();

            if (OperatingSystem.IsAndroid())
            {
                MobileHostView.UpdateLoadingMessage("A carregar o catálogo...");
            }

            await ReloadCatalogAsync(refreshMenus: false);
            ApplyCatalogSelectionDefaults();

            await YieldUiAsync();

            if (OperatingSystem.IsAndroid())
            {
                MobileHostView.UpdateLoadingMessage("A preparar menus...");
            }

            await RefreshWorkSessionAsync();
            await ReloadAccessAsync();
            await YieldUiAsync();

            // Bounds/ClientSize já estáveis: um único BuildChrome + menus (chunked no Android).
            ApplyViewportMetrics(force: true);
            await BuildChromeAndMenusAsync();
            if (_terminalLabel is not null)
            {
                _terminalLabel.Text = SessionCaption.Format(_terminalName, _userName);
            }

            await YieldUiAsync();
            await LoadDefaultTableAsync();
            await ShowStartupWizardIfNeededAsync();
            ShowFirstSaleTipIfNeeded();
        }
        finally
        {
            _openingHost = false;
        }
    }

    private async Task ShowStartupWizardIfNeededAsync()
    {
        if (_terminalOpen)
        {
            return;
        }

        StartupOverlay.IsVisible = true;
        var shown = await StartupHost.ShowAsync();
        if (shown == false)
        {
            StartupOverlay.IsVisible = false;
        }
    }

    private async void OnStartupWizardFinished(object? sender, FrontOfficeStartupResult result)
    {
        StartupOverlay.IsVisible = false;
        await RefreshWorkSessionAsync();
        if (result.SessionOpened == false)
        {
            return;
        }

        string? printError = null;
        try
        {
            printError = await PrintSessionMovementAsync("open-session");
        }
        catch
        {
            // Printing must not block opening the floor.
        }

        if (string.IsNullOrWhiteSpace(printError) == false)
        {
            ShowQuestion(TicketPrompt.Notice, "Caixa", printError, question: false, confirmText: "Ok", showCancel: false);
        }

        ShowFirstSaleTipIfNeeded();
    }

    private void ShowFirstSaleTipIfNeeded()
    {
        if (_terminalOpen == false
            || FrontOfficeFirstSaleTipStore.IsSeen()
            || StartupOverlay.IsVisible
            || FirstSaleTipOverlay.IsVisible)
        {
            return;
        }

        FirstSaleTipOverlay.IsVisible = true;
    }

    /// <summary>
    /// Liberta o UI thread (prioridade Background + frame) para o Android não disparar ANR.
    /// </summary>
    private static async Task YieldUiAsync(bool paintFrame = true)
    {
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
        if (paintFrame == false)
        {
            return;
        }

        await Task.Delay(16);
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Loaded);
    }

    private void RelayoutForViewport(bool force = false)
    {
        if (_openingHost && force == false)
        {
            return;
        }

        var next = UiViewport.From(this);
        // Chrome portrait (tabs) só no Android — Windows mantém FO landscape clássico.
        var preferPortrait = UsesPortraitChrome(next);
        if (force == false
            && next.Width == _viewport.Width
            && next.Height == _viewport.Height
            && preferPortrait == _layout.IsPortrait
            && Surface.Children.Count > 0)
        {
            return;
        }

        ApplyViewportMetrics(force: true);
        if (preferPortrait)
        {
            var generation = ++_relayoutGeneration;
            _ = RelayoutChromeAsync(generation);
            return;
        }

        BuildChrome();
        RefreshMenus();
        FitHostedOverlays();
    }

    private void ApplyViewportMetrics(bool force)
    {
        var next = UiViewport.From(this);
        var preferPortrait = UsesPortraitChrome(next);
        if (force == false
            && next.Width == _viewport.Width
            && next.Height == _viewport.Height
            && preferPortrait == _layout.IsPortrait)
        {
            return;
        }

        _viewport = next;
        // Android FO: PreferFrontOfficePortrait força tabs; Windows nunca.
        _layout = PosLayout.For(_viewport.Width, _viewport.Height, preferPortrait);
        Classes.Set("pos_portrait", preferPortrait);
        Classes.Set("pos_landscape", preferPortrait == false);
        if (preferPortrait)
        {
            _showFavorites = _portraitTab == PortraitBrowseTab.Favorites;
        }
    }

    private async Task RelayoutChromeAsync(int generation)
    {
        await YieldUiAsync();
        if (generation != _relayoutGeneration)
        {
            return;
        }

        await BuildChromeAndMenusAsync();
        if (generation != _relayoutGeneration)
        {
            return;
        }

        FitHostedOverlays();
    }

    private async Task BuildChromeAndMenusAsync()
    {
        // Cancela refresh chunked em curso (SizeChanged / Relayout a meio do OpenAsync).
        var chromeGeneration = ++_chromeBuildGeneration;
        _menuVersion++;

        if (OperatingSystem.IsAndroid())
        {
            BuildChrome();
            await YieldUiAsync();
            if (chromeGeneration != _chromeBuildGeneration)
            {
                return;
            }

            await RefreshMenusChunkedAsync();
            return;
        }

        BuildChrome();
        RefreshMenus();
    }

    private void ApplyCatalogSelectionDefaults()
    {
        _familyId = _catalog.Families.FirstOrDefault()?.Id;
        _subfamilyId = SubfamiliesOfSelectedFamily().FirstOrDefault()?.Id;

        // Android portrait: Favoritos vazio ⇒ começar em Famílias.
        var preferPortrait = OperatingSystem.IsAndroid()
            && (_layout.IsPortrait || _viewport.PreferFrontOfficePortrait);
        if (preferPortrait
            && _portraitTab == PortraitBrowseTab.Favorites
            && _catalog.Articles.Any(item => item.Favorite) == false)
        {
            _portraitTab = PortraitBrowseTab.Families;
            _showFavorites = false;
        }
    }

    private int OverlayBottomReserve()
        => FloatingToolbarHost.IsVisible ? PortraitChrome.FloatingToolbarReserve : 0;

    private void FitHostedOverlays()
    {
        // Dock FO: reserva inferior em portrait para o modal não colidir com a toolbar.
        var bottomReserve = OverlayBottomReserve();
        var sessionW = SessionCash.IsVisible ? 680.0 : 428.0;
        var sessionH = SessionCash.IsVisible ? 360.0 : 165.0;
        var listW = TablesBar.IsVisible ? 880.0 : 560.0;
        var listH = TablesBar.IsVisible ? 520.0 : 360.0;
        PortraitChrome.FitOverlay(DocumentsFrame, this, 1100, 700, bottomReserve: bottomReserve);
        PortraitChrome.FitOverlay(ReceiptFrame, this, 1100, 700, bottomReserve: bottomReserve);
        PortraitChrome.FitOverlay(EntityFrame, this, 1100, 700, bottomReserve: bottomReserve);
        PortraitChrome.FitOverlay(StockFrame, this, 1100, 700, bottomReserve: bottomReserve);
        PortraitChrome.FitOverlay(ListFrame, this, listW, listH, lockHeight: TablesBar.IsVisible, bottomReserve: bottomReserve);
        PortraitChrome.FitOverlay(OrdersFrame, this, 560, 360, lockHeight: false, bottomReserve: bottomReserve);
        PortraitChrome.FitOverlay(VoltaFrame, this, 620, 430, lockHeight: false, bottomReserve: bottomReserve);
        PortraitChrome.FitOverlay(SessionFrame, this, sessionW, sessionH, lockHeight: false, bottomReserve: bottomReserve);
        PortraitChrome.FitOverlay(DocumentsMenuFrame, this, 581, 286, lockHeight: false, bottomReserve: bottomReserve);
        if (PricePad.IsVisible)
        {
            // Same footprint as Payments "Valor entregue" cash pad.
            PortraitChrome.FitOverlay(TicketFrame, this, 680, 600, lockHeight: false, bottomReserve: bottomReserve);
        }
        else if (_splitHost?.IsVisible == true)
        {
            PortraitChrome.FitOverlay(TicketFrame, this, 420, 390, lockHeight: false, bottomReserve: bottomReserve);
        }
        else if (_pinPad?.IsVisible == true)
        {
            PortraitChrome.FitOverlay(TicketFrame, this, 340, 460, lockHeight: false, bottomReserve: bottomReserve);
        }
        else if (TicketKeypad.IsVisible)
        {
            // Digit-only quantity/weight pad (no side presets).
            PortraitChrome.FitOverlay(TicketFrame, this, 420, 540, lockHeight: false, bottomReserve: bottomReserve);
        }
        else
        {
            PortraitChrome.FitToContent(TicketFrame, this, 480, minWidth: 360, bottomReserve: bottomReserve);
        }

        PortraitChrome.FitToContent(QuitFrame, this, 480, minWidth: 360, bottomReserve: bottomReserve);
    }

    private async Task ReloadCatalogAsync(bool refreshMenus = true)
    {
        var services = AppComposition.Services;
        if (services is null)
        {
            return;
        }

        try
        {
            // Carga EF no thread pool — evita bloquear o UI durante queries longas.
            _catalog = await Task.Run(async () =>
                    await services.GetRequiredService<IPosCatalogService>().LoadAsync())
                .ConfigureAwait(true);
            AppLogging.Information(
                "[PosWindow] Catalog loaded: {Families} families, {Subfamilies} subfamilies, {Articles} articles, {Favorites} favorites",
                _catalog.Families.Count,
                _catalog.Subfamilies.Count,
                _catalog.Articles.Count,
                _catalog.Articles.Count(item => item.Favorite));
        }
        catch (Exception ex)
        {
            AppLogging.Warning(ex, "[PosWindow] Failed to load POS catalog");
            return;
        }

        if (_catalog.Families.Any(item => item.Id == _familyId) == false)
        {
            _familyId = _catalog.Families.FirstOrDefault()?.Id;
            _subfamilyId = null;
        }

        if (SubfamiliesOfSelectedFamily().Any(item => item.Id == _subfamilyId) == false)
        {
            _subfamilyId = SubfamiliesOfSelectedFamily().FirstOrDefault()?.Id;
        }

        var preferPortrait = OperatingSystem.IsAndroid()
            && (_layout.IsPortrait || _viewport.PreferFrontOfficePortrait);
        if (preferPortrait
            && _portraitTab == PortraitBrowseTab.Favorites
            && _catalog.Articles.Any(item => item.Favorite) == false)
        {
            _portraitTab = PortraitBrowseTab.Families;
            _showFavorites = false;
        }

        if (refreshMenus)
        {
            RefreshMenus();
        }
    }

    private void BuildChrome()
    {
        if (UsesLinesWindow)
        {
            PlaceLinesDesk();
            return;
        }

        ClearSurface();
        _menuControls.Clear();
        _toolbarButtons.Clear();
        _padButtons.Clear();
        var layout = _layout;

        _terminalLabel = null;
        _sessionStateLabel = null;
        _clockDateLabel = null;
        _clockTimeLabel = null;
        _currentTableLabel = null;
        _amountDue = null;

        // Portrait: no logo / terminal / clock — only articles + ticket zones.
        if (layout.IsPortrait == false)
        {
            Avalonia.Media.IImage? logoSource = null;
            try
            {
                logoSource = AppBranding.LoadFrontOfficeLogo();
            }
            catch
            {
                // BrandingItens / missing assets must not block POS after login.
            }

            var logoImage = new Image
            {
                Classes = { "pos_logo" },
                Source = logoSource,
                Stretch = Avalonia.Media.Stretch.Uniform,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Center
            };
            RenderOptions.SetBitmapInterpolationMode(logoImage, BitmapInterpolationMode.HighQuality);
            var logo = new Border { Classes = { "pos_logo_box" } };
            logo.Child = logoImage;
            logo.DoubleTapped += (_, _) => OpenCashDrawer();
            Place(logo, layout.LogoX, layout.LogoY, layout.LogoWidth, layout.LogoHeight);

            var status = new Border { Classes = { "pos_status_bar_1" } };
            var statusGrid = new Grid { Classes = { "pos_status_bar_content" } };
            statusGrid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
            statusGrid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            statusGrid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
            _terminalLabel = new TextBlock { Classes = { "pos_status_text" }, Text = SessionCaption.Format(_terminalName, _userName) };
            _sessionStateLabel = new TextBlock { Classes = { "pos_status_text" }, HorizontalAlignment = HorizontalAlignment.Center };
            Grid.SetColumn(_sessionStateLabel, 1);
            _clockDateLabel = new TextBlock { Classes = { "pos_status_text" } };
            _clockTimeLabel = new TextBlock { Classes = { "pos_status_text" } };
            var clockIcon = new Avalonia.Svg.Skia.Svg(new Uri("avares://LogicPOS.App/"))
            {
                Classes = { "pos_status_clock_icon" },
                Path = ClockIconPath
            };
            var clockPanel = new StackPanel
            {
                Classes = { "pos_status_clock" },
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                Spacing = 8,
                Children = { _clockDateLabel, clockIcon, _clockTimeLabel }
            };
            Grid.SetColumn(clockPanel, 2);
            statusGrid.Children.Add(_terminalLabel);
            statusGrid.Children.Add(_sessionStateLabel);
            statusGrid.Children.Add(clockPanel);
            status.Child = statusGrid;
            Place(status, layout.StatusBar1X, layout.StatusBar1Y, layout.StatusBar1Width, layout.StatusBar1Height);

            if (layout.StatusBar2Width > 0 && UsesLinesScreen == false)
            {
                var order = new Border { Classes = { "pos_status_bar_2" } };
                var orderGrid = new Grid { Classes = { "pos_status_bar_content" } };
                orderGrid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
                orderGrid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
                orderGrid.RowDefinitions.Add(new RowDefinition(GridLength.Star));
                orderGrid.RowDefinitions.Add(new RowDefinition(GridLength.Star));
                AddStatusText(orderGrid, TableSingularLabel, 0, 0, "pos_status_text_small", HorizontalAlignment.Left);
                _currentTableLabel = new TextBlock { Classes = { "pos_status_text" }, Text = CurrentTableCaption(), HorizontalAlignment = HorizontalAlignment.Left };
                Grid.SetRow(_currentTableLabel, 1);
                orderGrid.Children.Add(_currentTableLabel);
                AddStatusText(orderGrid, "Total a pagar", 0, 1, "pos_status_text_small", HorizontalAlignment.Right);
                _amountDue = new TextBlock { Classes = { "pos_status_text" }, Text = "0", HorizontalAlignment = HorizontalAlignment.Right };
                Grid.SetRow(_amountDue, 1);
                Grid.SetColumn(_amountDue, 1);
                orderGrid.Children.Add(_amountDue);
                order.Child = orderGrid;
                Place(order, layout.StatusBar2X, layout.StatusBar2Y, layout.StatusBar2Width, layout.StatusBar2Height);
            }
        }

        if (UsesLinesScreen)
        {
            PlaceLinesScreen(layout);
            PlaceToolbar(layout);
            ShowShortcutKeys();
            return;
        }

        PlaceTicketList(layout);
        PlaceTicketPad(layout);
        PlaceToolbar(layout);

        _familyPrevious = CreateScroll(ScrollChevron.Up, () => ChangePage(ref _familyPage, -1, FamilyPageCount()));
        _familyNext = CreateScroll(ScrollChevron.Down, () => ChangePage(ref _familyPage, 1, FamilyPageCount()));
        _subfamilyPrevious = CreateScroll(ScrollChevron.Left, () => ChangePage(ref _subfamilyPage, -1, SubfamilyPageCount()));
        _subfamilyNext = CreateScroll(ScrollChevron.Right, () => ChangePage(ref _subfamilyPage, 1, SubfamilyPageCount()));
        if (layout.IsPortrait)
        {
            // Em portrait as setas flanqueiam a pesquisa (cima / baixo).
            _articlePrevious = CreateScroll(
                ScrollChevron.Up,
                () => ChangePage(ref _articlePage, -1, ArticlePageCount()));
            _articleNext = CreateScroll(
                ScrollChevron.Down,
                () => ChangePage(ref _articlePage, 1, ArticlePageCount()));
            Place(_articlePrevious, layout.ArticlePreviousX, layout.ArticlePreviousY, layout.ScrollWidth, layout.SearchBarHeight);
            Place(_articleNext, layout.ArticleNextX, layout.ArticleNextY, layout.ScrollWidth, layout.SearchBarHeight);
        }
        else
        {
            _articlePrevious = CreateScroll(ScrollChevron.Left, () => ChangePage(ref _articlePage, -1, ArticlePageCount()));
            _articleNext = CreateScroll(ScrollChevron.Right, () => ChangePage(ref _articlePage, 1, ArticlePageCount()));
            Place(_familyPrevious, layout.FamilyPreviousX, layout.FamilyPreviousY, layout.ButtonWidth, layout.StatusBar1Height);
            Place(_familyNext, layout.FamilyNextX, layout.FamilyNextY, layout.ButtonWidth, layout.StatusBar1Height);
            Place(_subfamilyPrevious, layout.SubfamilyPreviousX, layout.SubfamilyPreviousY, layout.ScrollWidth, layout.StatusBar1Height);
            Place(_subfamilyNext, layout.SubfamilyNextX, layout.SubfamilyNextY, layout.ScrollWidth, layout.StatusBar1Height);
            Place(_articlePrevious, layout.ArticlePreviousX, layout.ArticlePreviousY, layout.ScrollWidth, layout.StatusBar1Height);
            Place(_articleNext, layout.ArticleNextX, layout.ArticleNextY, layout.ScrollWidth, layout.StatusBar1Height);
        }
    }

    private void PlaceTicketList(PosLayout layout)
    {
        var list = new Border { Classes = { "pos_ticket_list" } };
        var dock = new DockPanel { LastChildFill = true };
        var total = new Border { Classes = { "pos_ticket_total" } };
        if (layout.IsPortrait)
        {
            total.Classes.Add("pos_ticket_total_portrait");
        }

        DockPanel.SetDock(total, Dock.Bottom);
        var totalGrid = new Grid { Classes = { "pos_status_bar_content" } };
        totalGrid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        totalGrid.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Auto));
        var totalLabel = new TextBlock { Classes = { "pos_ticket_total_label" }, Text = "Total" };
        _ticketTotal = new TextBlock { Classes = { "pos_ticket_total_value" }, Text = MoneyFormat.Format(0m) };
        Grid.SetColumn(_ticketTotal, 1);
        totalGrid.Children.Add(totalLabel);
        totalGrid.Children.Add(_ticketTotal);
        total.Child = totalGrid;

        var header = new Border { Classes = { "pos_ticket_header_row" } };
        DockPanel.SetDock(header, Dock.Top);
        var columns = new Grid();
        columns.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(layout.DesignationColumnWidth)));
        columns.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(layout.PriceColumnWidth)));
        columns.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(layout.QuantityColumnWidth)));
        columns.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(layout.TotalColumnWidth)));
        AddTicketHeader(columns, "Designação", 0, false, layout.TicketFontSize);
        AddTicketHeader(columns, "Preço", 1, true, layout.TicketFontSize);
        AddTicketHeader(columns, "Qtd.", 2, true, layout.TicketFontSize);
        AddTicketHeader(columns, "Total", 3, true, layout.TicketFontSize);
        header.Child = columns;

        _ticketRows = new StackPanel();
        _ticketLines = new ScrollViewer { Classes = { "pos_ticket_lines" }, Content = _ticketRows };
        dock.Children.Add(total);
        dock.Children.Add(header);
        dock.Children.Add(_ticketLines);
        list.Child = dock;
        const int totalGap = 12;
        if (layout.IsPortrait)
        {
            Place(
                list,
                layout.TicketListX + PosLayout.Margin,
                layout.TicketListY,
                Math.Max(0, layout.TicketListWidth - (PosLayout.Margin * 2)),
                Math.Max(0, layout.TicketListHeight));
        }
        else
        {
            var buttonLeft = layout.TicketPadX + PosLayout.Margin + 2;
            var buttonTop = layout.TicketPadY + PosLayout.Margin + 2;
            var buttonWidth = (layout.TicketButtonWidth * PosLayout.TicketColumns) - 4;
            Place(list, buttonLeft, layout.TicketListY, buttonWidth, Math.Max(0, buttonTop - layout.TicketListY - totalGap));
        }

        RefreshTicket();
    }

    private void PlaceTicketPad(PosLayout layout)
    {
        if (layout.IsPortrait)
        {
            // Compacto 6×3 (ícones só) — inclui os botões que o landscape já tinha.
            AddPadButton("Anterior", "icon_pos_ticketpad_prev.png", 0, 0, 1, "pos_pad_button_grey", SelectPreviousLine);
            AddPadButton("Aumentar", "icon_pos_ticketpad_increase.png", 1, 0, 1, "pos_pad_button_grey", IncreaseSelected);
            AddPadButton("Eliminar", "icon_pos_ticketpad_delete.png", 2, 0, 1, "pos_pad_button_grey", RequestDeleteTicket);
            AddPadButton("Finalizar pedido", "icon_pos_retail_ticketpad_finish_order.png", 3, 0, 1, "pos_pad_button_green", FinishTicket);
            AddPadButton("Pagamentos", "icon_pos_ticketpad_payments.png", 4, 0, 1, "pos_pad_button_green", RequestPayments);
            AddPadButton(TablesPadLabel, "icon_pos_retail_view_orders.png", 5, 0, 1, "pos_pad_button_green", ShowOrders);
            AddPadButton("Próximo", "icon_pos_ticketpad_next.png", 0, 1, 1, "pos_pad_button_grey", SelectNextLine);
            AddPadButton("Diminuir", "icon_pos_ticketpad_decrease.png", 1, 1, 1, "pos_pad_button_grey", DecreaseSelected);
            AddPadButton("Quantidade", "icon_pos_ticketpad_change_quantity.png", 2, 1, 1, "pos_pad_button_grey", RequestQuantity);
            AddPadButton("Preço", "icon_pos_ticketpad_change_price.png", 3, 1, 1, "pos_pad_button_grey", RequestPrice);
            AddPadButton("Cartão", "icon_pos_ticketpad_card_entry.png", 4, 1, 1, "pos_pad_button_grey", RequestCard);
            AddPadButton("Alternar lista", "icon_pos_ticketpad_list_mode.png", 5, 1, 1, "pos_pad_button_grey", ToggleListMode);
            AddPadButton("Dividir", "icon_pos_ticketpad_split_payments.png", 0, 2, 1, "pos_pad_button_grey", RequestSplit);
            AddPadButton("Reembolso de depósito", "icon_pos_ticketpad_payments.png", 1, 2, 1, "pos_pad_button_grey", ShowVoltaRefund);
            AddPadButton("Código de barras/Artigo", "icon_pos_ticketpad_barcode.png", 2, 2, 1, "pos_pad_button_grey", RequestBarcode);
            AddPadButton("Peso", "icon_pos_ticketpad_weight.png", 3, 2, 1, "pos_pad_button_grey", RequestWeight, forceCaption: true);
            AddPadButton("Desconto", "icon_pos_ticketpad_decrease.png", 4, 2, 1, "pos_pad_button_grey", RequestDiscount, forceCaption: true);
        }
        else
        {
            AddPadButton("Anterior", "icon_pos_ticketpad_prev.png", 0, 0, 1, "pos_pad_button_grey", SelectPreviousLine);
            AddPadButton("Próximo", "icon_pos_ticketpad_next.png", 0, 1, 1, "pos_pad_button_grey", SelectNextLine);
            AddPadButton("Eliminar", "icon_pos_ticketpad_delete.png", 0, 2, 1, "pos_pad_button_grey", RequestDeleteTicket);
            AddPadButton("Quantidade", "icon_pos_ticketpad_change_quantity.png", 0, 3, 1, "pos_pad_button_grey", RequestQuantity);
            AddPadButton("Aumentar", "icon_pos_ticketpad_increase.png", 1, 0, 1, "pos_pad_button_grey", IncreaseSelected);
            AddPadButton("Diminuir", "icon_pos_ticketpad_decrease.png", 1, 1, 1, "pos_pad_button_grey", DecreaseSelected);
            AddPadButton("Alternar lista", "icon_pos_ticketpad_list_mode.png", 1, 2, 1, "pos_pad_button_grey", ToggleListMode);
            AddPadButton("Preço", "icon_pos_ticketpad_change_price.png", 1, 3, 1, "pos_pad_button_grey", RequestPrice);
            // Greens on the right column (like FO primary actions in 1.4 preference).
            AddPadButton("Dividir", "icon_pos_ticketpad_split_payments.png", 2, 0, 1, "pos_pad_button_grey", RequestSplit);
            AddPadButton("Finalizar pedido", "icon_pos_retail_ticketpad_finish_order.png", 3, 0, 1, "pos_pad_button_green", FinishTicket);
            AddPadButton("Reembolso de depósito", "icon_pos_ticketpad_payments.png", 2, 1, 1, "pos_pad_button_grey", ShowVoltaRefund);
            AddPadButton("Pagamentos", "icon_pos_ticketpad_payments.png", 3, 1, 1, "pos_pad_button_green", RequestPayments);
            AddPadButton("Cartão", "icon_pos_ticketpad_card_entry.png", 2, 2, 1, "pos_pad_button_grey", RequestCard);
            AddPadButton(TablesPadLabel, "icon_pos_retail_view_orders.png", 3, 2, 1, "pos_pad_button_green", ShowOrders);
            AddPadButton("Código de barras/Artigo", "icon_pos_ticketpad_barcode.png", 2, 3, 1, "pos_pad_button_grey", RequestBarcode);
            AddPadButton("Peso", "icon_pos_ticketpad_weight.png", 3, 3, 1, "pos_pad_button_grey", RequestWeight, half: 0, forceCaption: true);
            AddPadButton("Desconto", "icon_pos_ticketpad_decrease.png", 3, 3, 1, "pos_pad_button_grey", RequestDiscount, half: 1, forceCaption: true);
        }

        ApplyFrontOfficeRules();
    }

    private void PlaceToolbar(PosLayout layout)
    {
        var buttons = ToolbarItems();

        // Portrait uses the floating pill; landscape keeps the classic bottom toolbar.
        var useFloating = layout.IsPortrait;
        FloatingToolbarHost.IsVisible = useFloating;
        FloatingToolbarButtons.Children.Clear();

        if (useFloating)
        {
            PlaceFloatingToolbar(layout, buttons);
        }
        else
        {
            var x = layout.ToolbarX + PosLayout.Margin;
            var y = layout.ToolbarY + PosLayout.Margin;
            // Fit all toolbar buttons inside ToolbarWidth — never spill onto the ticket pad.
            var available = Math.Max(buttons.Length, layout.ToolbarWidth - (PosLayout.Margin * 2));
            var buttonWidth = Math.Min(layout.ToolbarButtonWidth, available / buttons.Length);
            var iconSize = Math.Min(layout.ToolbarIconSize, Math.Max(16, buttonWidth - 12));
            foreach (var item in buttons)
            {
                var button = CreateToolbarButton(item.Text, item.Icon, item.Style, item.Click, iconSize);
                Place(button, x, y, buttonWidth, layout.ToolbarButtonHeight, inset: 2);
                _toolbarButtons[item.Text] = button;
                x += buttonWidth;
            }
        }

        ApplyFrontOfficeRules();
    }

    private (string Text, string Icon, string Style, Action? Click)[] ToolbarItems()
        =>
        [
            ("Fechar", "icon_pos_toolbar_application_close.png", "pos_toolbar_button_close", ShowQuit),
            ("BackOffice", "icon_pos_toolbar_back_office.png", "pos_toolbar_button", ShowBackOffice),
            ("Sair da Sessão", "icon_pos_toolbar_logout_user.png", "pos_toolbar_button", Logout),
            ("Utilizador", "icon_pos_toolbar_show_change_user_dialog.png", "pos_toolbar_button", ShowChangeUser),
            ("Sessão", "icon_pos_toolbar_start_stop_worksession_period_day.png", "pos_toolbar_button", ShowSession),
            ("Gaveta", "icon_pos_toolbar_cashdrawer.png", "pos_toolbar_button", OpenCashDrawer),
            ("Relatórios", "icon_pos_toolbar_reports.png", "pos_toolbar_button", ShowReports),
            ("Documentos", "icon_pos_toolbar_finance_document.png", "pos_toolbar_button", ShowDocuments),
            ("Novo Doc.", "icon_pos_toolbar_finance_new_document.png", "pos_toolbar_button", () => _ = ShowNewDocumentAsync())
        ];

    private void PlaceFloatingToolbar(
        PosLayout layout,
        (string Text, string Icon, string Style, Action? Click)[] buttons)
    {
        FloatingToolbarButtons.Columns = buttons.Length;
        FloatingToolbarButtons.Rows = 1;
        var iconSize = Math.Min(layout.ToolbarIconSize, 28);
        foreach (var item in buttons)
        {
            var button = CreateToolbarButton(item.Text, item.Icon, item.Style, item.Click, iconSize, iconOnly: true);
            button.Classes.Add("pos_toolbar_float_button");
            ToolTip.SetTip(button, ListingLabelTips.Tooltip(item.Text));
            FloatingToolbarButtons.Children.Add(button);
            _toolbarButtons[item.Text] = button;
        }
    }

    private Button CreateToolbarButton(
        string text,
        string icon,
        string style,
        Action? click,
        int iconSize,
        bool iconOnly = false)
    {
        var button = new Button
        {
            Classes = { style },
            Content = CreateIconContent($"avares://LogicPOS.App/Assets/Images/Pos/{icon}", text, iconSize, iconOnly)
        };
        if (click is not null)
        {
            button.Click += (_, _) => ConfirmCellThenRun(click);
        }

        return button;
    }

    private void RefreshMenus()
    {
        // Android portrait: criar tabs/faixa/grelha com yields para não ANR.
        if (OperatingSystem.IsAndroid() && _layout.IsPortrait)
        {
            _ = RefreshMenusChunkedAsync();
            return;
        }

        RefreshMenusCore();
    }

    private void RefreshMenusCore()
    {
        if (UsesLinesScreen)
        {
            return;
        }

        ClearMenuControls();
        var version = ++_menuVersion;
        var layout = _layout;
        var images = layout.IsPortrait
            ? RefreshPortraitMenus(layout)
            : RefreshLandscapeMenus(layout);

        FinishMenuRefresh(images, version);
    }

    private async Task RefreshMenusChunkedAsync()
    {
        if (UsesLinesScreen)
        {
            return;
        }

        ClearMenuControls();
        var version = ++_menuVersion;
        var layout = _layout;
        var images = new List<MenuImageRequest>();

        PlacePortraitTabs(layout);
        await YieldUiAsync(paintFrame: false);
        if (version != _menuVersion)
        {
            return;
        }

        PlacePortraitCategoryStrip(layout, images);
        await YieldUiAsync(paintFrame: false);
        if (version != _menuVersion)
        {
            return;
        }

        PlacePortraitSearchBar(layout);
        await YieldUiAsync(paintFrame: false);
        if (version != _menuVersion)
        {
            return;
        }

        await PlaceArticleGridChunkedAsync(layout, images, version);
        if (version != _menuVersion)
        {
            return;
        }

        FinishMenuRefresh(images, version);
    }

    private void ClearMenuControls()
    {
        foreach (var control in _menuControls)
        {
            Surface.Children.Remove(control);
        }

        _menuControls.Clear();
        _articleSearchBox = null;
    }

    private void FinishMenuRefresh(List<MenuImageRequest> images, int version)
    {
        SetScrollEnabled(_familyPrevious, _familyPage > 0);
        SetScrollEnabled(_familyNext, _familyPage < FamilyPageCount() - 1);
        SetScrollEnabled(_subfamilyPrevious, _subfamilyPage > 0);
        SetScrollEnabled(_subfamilyNext, _subfamilyPage < SubfamilyPageCount() - 1);
        SetScrollEnabled(_articlePrevious, _articlePage > 0);
        SetScrollEnabled(_articleNext, _articlePage < ArticlePageCount() - 1);
        ApplyFrontOfficeRules();
        if (images.Count > 0)
        {
            _ = ApplyMenuImagesAsync(images, version);
        }
    }

    private List<MenuImageRequest> RefreshLandscapeMenus(PosLayout layout)
    {
        var images = new List<MenuImageRequest>();

        var favoritesButton = CreateMenuButton(
            "Favoritos",
            false,
            _showFavorites,
            () =>
            {
                _showFavorites = true;
                _articlePage = 0;
                RefreshMenus();
            },
            assetImageUri: "avares://LogicPOS.App/Assets/Images/Pos/button_favorites.png",
            favorites: true);
        var familyHasSelection = _showFavorites || _catalog.Families.Any(item => item.Id == _familyId);
        DimIfNotSelected(favoritesButton, familyHasSelection);
        PlaceMenu(favoritesButton, layout.FavoritesX, layout.FavoritesY, layout.ButtonWidth, layout.ButtonHeight);

        var families = Page(_catalog.Families, _familyPage, layout.FamilyRows);
        for (var index = 0; index < families.Count; index++)
        {
            var family = families[index];
            var button = CreateMenuButton(
                family.Text,
                false,
                family.Id == _familyId && _showFavorites == false,
                () => SelectFamily(family.Id),
                photoTile: true);
            DimIfNotSelected(button, familyHasSelection);
            PlaceMenu(button, layout.FamilyX, layout.FamilyY + (index * layout.ButtonHeight), layout.ButtonWidth, layout.ButtonHeight);
            images.Add(new MenuImageRequest(button, ButtonImageKind.Family, family.Id, false));
        }

        PlaceEmptySlots(families.Count, 1, layout.FamilyRows, layout.FamilyX, layout.FamilyY);

        var subfamilyColumns = VisibleSubfamilyColumns();
        var subfamilies = Page(SubfamiliesOfSelectedFamily(), _subfamilyPage, subfamilyColumns);
        var subfamilyHasSelection = _showFavorites == false
            && SubfamiliesOfSelectedFamily().Any(item => item.Id == _subfamilyId);
        for (var index = 0; index < subfamilies.Count; index++)
        {
            var subfamily = subfamilies[index];
            var button = CreateMenuButton(
                subfamily.Text,
                false,
                subfamily.Id == _subfamilyId && _showFavorites == false,
                () => SelectSubfamily(subfamily.Id),
                subfamily: true);
            DimIfNotSelected(button, subfamilyHasSelection);
            PlaceMenu(button, layout.SubfamilyX + (index * layout.ButtonWidth), layout.SubfamilyY, layout.ButtonWidth, layout.ButtonHeight);
            images.Add(new MenuImageRequest(button, ButtonImageKind.Subfamily, subfamily.Id, false));
        }

        PlaceEmptySlots(subfamilies.Count, subfamilyColumns, 1, layout.SubfamilyX, layout.SubfamilyY);
        PlaceArticleGrid(layout, images);
        return images;
    }

    private List<MenuImageRequest> RefreshPortraitMenus(PosLayout layout)
    {
        var images = new List<MenuImageRequest>();
        PlacePortraitTabs(layout);
        PlacePortraitCategoryStrip(layout, images);
        PlacePortraitSearchBar(layout);
        PlaceArticleGrid(layout, images);
        return images;
    }

    private void PlacePortraitTabs(PosLayout layout)
    {
        var tabWidth = layout.TabBarWidth / 3;
        PlacePortraitTab(layout, "Favoritos", PortraitBrowseTab.Favorites, layout.TabBarX, tabWidth);
        PlacePortraitTab(layout, "Famílias", PortraitBrowseTab.Families, layout.TabBarX + tabWidth, tabWidth);
        PlacePortraitTab(layout, "Subfamílias", PortraitBrowseTab.Subfamilies, layout.TabBarX + (tabWidth * 2), tabWidth);
    }

    private void PlacePortraitTab(
        PosLayout layout,
        string text,
        PortraitBrowseTab tab,
        int x,
        int width)
    {
        var selected = _portraitTab == tab;
        var row = new StackPanel
        {
            Classes = { "pos_fo_tab_row" },
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        row.Children.Add(CreatePortraitTabGlyph(tab));
        row.Children.Add(new TextBlock { Classes = { "pos_fo_tab_caption" }, Text = text });

        var button = new Button
        {
            Classes = { "pos_fo_tab" },
            Content = row
        };
        if (selected)
        {
            button.Classes.Add("active");
        }

        button.Click += (_, _) => SelectPortraitTab(tab);
        PlaceMenu(button, x, layout.TabBarY, width, layout.TabBarHeight);
    }

    private static Control CreatePortraitTabGlyph(PortraitBrowseTab tab)
    {
        // Ícones vectoriais (estrela / cubos / árvore) alinhados ao mockup.
        var data = tab switch
        {
            PortraitBrowseTab.Favorites =>
                StreamGeometry.Parse(
                    "M12,2.2 14.85,8.55 21.8,9.2 16.5,13.8 18.05,20.8 12,17.2 5.95,20.8 7.5,13.8 2.2,9.2 9.15,8.55 Z"),
            PortraitBrowseTab.Families =>
                StreamGeometry.Parse(
                    "M2.5,11 H10.5 V19 H2.5 Z M8,5.5 H16 V13.5 H11.5 V11 H8 Z M13.5,11 H21.5 V19 H13.5 Z"),
            _ =>
                StreamGeometry.Parse(
                    "M12,2.5 A2.2,2.2 0 1 1 11.99,2.5 M12,6.8 V11.2 M12,11.2 L6.2,17.2 M12,11.2 L17.8,17.2 M6.2,17.2 A2,2 0 1 1 6.19,17.2 M17.8,17.2 A2,2 0 1 1 17.79,17.2")
        };

        return new Avalonia.Controls.Shapes.Path
        {
            Classes = { "pos_fo_tab_glyph" },
            Data = data
        };
    }

    private void SelectPortraitTab(PortraitBrowseTab tab)
    {
        _portraitTab = tab;
        _showFavorites = tab == PortraitBrowseTab.Favorites;
        _articlePage = 0;

        if (tab == PortraitBrowseTab.Favorites)
        {
            RefreshMenus();
            return;
        }

        if (tab == PortraitBrowseTab.Families)
        {
            if (_familyId is null)
            {
                _familyId = _catalog.Families.FirstOrDefault()?.Id;
            }

            RefreshMenus();
            return;
        }

        // Subfamílias: árvore família → filhos; se já há família, entra nos filhos.
        if (_familyId is null)
        {
            _subfamilyTreeAtRoot = true;
            _subfamilyId = null;
        }
        else
        {
            _subfamilyTreeAtRoot = false;
            if (_subfamilyId is null
                || SubfamiliesOfSelectedFamily().Any(item => item.Id == _subfamilyId) == false)
            {
                _subfamilyId = SubfamiliesOfSelectedFamily().FirstOrDefault()?.Id;
            }
        }

        RefreshMenus();
    }

    private void PlacePortraitCategoryStrip(PosLayout layout, List<MenuImageRequest> images)
    {
        // Faixa sempre visível (incluindo Favoritos) — paridade visual com a referência.
        var strip = new Border { Classes = { "pos_fo_category_strip" } };
        var scroll = new ScrollViewer
        {
            Classes = { "pos_fo_category_scroll" },
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled
        };
        var row = new StackPanel
        {
            Classes = { "pos_fo_category_row" },
            Orientation = Orientation.Horizontal,
            Spacing = 6
        };

        var tileWidth = Math.Max(72, layout.ButtonWidth);
        var tileHeight = layout.CategoryStripHeight - 4;

        if (_portraitTab == PortraitBrowseTab.Favorites
            || _portraitTab == PortraitBrowseTab.Families)
        {
            // Favoritos: famílias de topo para contexto; toque muda para Famílias.
            // Families: filter articles of the selected family.
            foreach (var family in _catalog.Families)
            {
                var selected = _portraitTab == PortraitBrowseTab.Families && family.Id == _familyId;
                var button = CreateMenuButton(
                    family.Text,
                    false,
                    selected,
                    () => SelectPortraitFamily(family.Id, openSubfamilies: false),
                    photoTile: true);
                button.Width = tileWidth;
                button.Height = tileHeight;
                row.Children.Add(button);
                images.Add(new MenuImageRequest(button, ButtonImageKind.Family, family.Id, false));
            }
        }
        else if (_subfamilyTreeAtRoot)
        {
            // Raiz da árvore: escolher família para descer aos filhos.
            foreach (var family in _catalog.Families)
            {
                var button = CreateMenuButton(
                    family.Text,
                    false,
                    false,
                    () => DrillIntoFamilySubfamilies(family.Id),
                    photoTile: true);
                button.Width = tileWidth;
                button.Height = tileHeight;
                row.Children.Add(button);
                images.Add(new MenuImageRequest(button, ButtonImageKind.Family, family.Id, false));
            }
        }
        else
        {
            // Filhos da família + voltar ao pai (raiz).
            var back = CreateMenuButton(
                "▲",
                false,
                false,
                NavigateSubfamilyTreeUp);
            back.Classes.Add("pos_fo_tree_back");
            back.Width = Math.Min(tileWidth, 56);
            back.Height = tileHeight;
            row.Children.Add(back);

            foreach (var subfamily in SubfamiliesOfSelectedFamily())
            {
                var button = CreateMenuButton(
                    subfamily.Text,
                    false,
                    subfamily.Id == _subfamilyId,
                    () => SelectSubfamily(subfamily.Id));
                button.Width = tileWidth;
                button.Height = tileHeight;
                row.Children.Add(button);
                images.Add(new MenuImageRequest(button, ButtonImageKind.Subfamily, subfamily.Id, false));
            }
        }

        scroll.Content = row;
        strip.Child = scroll;
        PlaceMenu(strip, layout.CategoryStripX, layout.CategoryStripY, layout.CategoryStripWidth, layout.CategoryStripHeight);
    }

    private void PlacePortraitSearchBar(PosLayout layout)
    {
        var nav = layout.ScrollWidth;
        var searchX = layout.SearchBarX + nav + 4;
        var searchY = layout.SearchBarY;
        var searchWidth = Math.Max(80, layout.SearchBarWidth - (nav * 2) - 8);
        var shell = new Border
        {
            Classes = { "bo_listing_search", "pos_fo_search" },
            Width = double.NaN
        };
        var dock = new DockPanel { LastChildFill = true };
        var iconButton = new Button
        {
            Classes = { "bo_listing_icon_button" },
            IsHitTestVisible = false,
            Content = new Avalonia.Svg.Skia.Svg(new Uri("avares://LogicPOS.App/"))
            {
                Classes = { "bo_listing_icon", "pos_fo_search_icon" },
                Path = "avares://LogicPOS.App/Assets/Images/Listing/botao_pesquisar_b.svg"
            }
        };
        DockPanel.SetDock(iconButton, Dock.Right);
        _articleSearchBox = new TextBox
        {
            Classes = { "bo_listing_search_box", "pos_fo_search_box" },
            PlaceholderText = "Pesquisar artigo...",
            Text = _articleSearch
        };
        _articleSearchBox.TextChanged += OnArticleSearchChanged;
        dock.Children.Add(iconButton);
        dock.Children.Add(_articleSearchBox);
        shell.Child = dock;
        PlaceMenu(shell, searchX, searchY, searchWidth, layout.SearchBarHeight);

        if (_articlePrevious is not null)
        {
            Place(_articlePrevious, layout.ArticlePreviousX, searchY, layout.ScrollWidth, layout.SearchBarHeight);
        }

        if (_articleNext is not null)
        {
            Place(_articleNext, layout.ArticleNextX, searchY, layout.ScrollWidth, layout.SearchBarHeight);
        }
    }

    private void OnArticleSearchChanged(object? sender, TextChangedEventArgs e)
    {
        var next = _articleSearchBox?.Text ?? string.Empty;
        if (string.Equals(next, _articleSearch, StringComparison.Ordinal))
        {
            return;
        }

        var caret = _articleSearchBox?.CaretIndex ?? next.Length;
        _articleSearch = next;
        _articlePage = 0;
        RefreshMenus();
        if (_articleSearchBox is null)
        {
            return;
        }

        _articleSearchBox.Focus();
        _articleSearchBox.CaretIndex = Math.Min(caret, _articleSearchBox.Text?.Length ?? 0);
    }

    private void PlaceArticleGrid(PosLayout layout, List<MenuImageRequest> images)
    {
        PlaceArticleTiles(layout, images, ArticlesForCurrentViewPage(layout));
    }

    private async Task PlaceArticleGridChunkedAsync(
        PosLayout layout,
        List<MenuImageRequest> images,
        int version)
    {
        var articles = ArticlesForCurrentViewPage(layout);
        var articleY = layout.ArticleY;
        for (var index = 0; index < articles.Count; index++)
        {
            if (version != _menuVersion)
            {
                return;
            }

            var column = index % layout.ArticleColumns;
            var row = index / layout.ArticleColumns;
            var article = articles[index];
            var button = CreateMenuButton(
                article.Text,
                true,
                false,
                () => AddArticle(article),
                priceText: MoneyFormat.Format(article.CatalogPrice));
            PlaceMenu(
                button,
                layout.ArticleX + (column * layout.ButtonWidth),
                articleY + (row * layout.ButtonHeight),
                layout.ButtonWidth,
                layout.ButtonHeight);
            images.Add(new MenuImageRequest(button, ButtonImageKind.Article, article.Id, true));

            // Cede o UI a cada linha da grelha (4 colunas).
            if (column == layout.ArticleColumns - 1)
            {
                await YieldUiAsync(paintFrame: false);
            }
        }

        PlaceEmptySlots(articles.Count, layout.ArticleColumns, layout.ArticleRows, layout.ArticleX, articleY);
    }

    private IReadOnlyList<PosArticle> ArticlesForCurrentViewPage(PosLayout layout)
    {
        var articleCount = Math.Max(1, layout.ArticleColumns * layout.ArticleRows);
        return Page(ArticlesForCurrentView(), _articlePage, articleCount);
    }

    private void PlaceArticleTiles(
        PosLayout layout,
        List<MenuImageRequest> images,
        IReadOnlyList<PosArticle> articles)
    {
        var articleY = layout.ArticleY;
        for (var index = 0; index < articles.Count; index++)
        {
            var column = index % layout.ArticleColumns;
            var row = index / layout.ArticleColumns;
            var article = articles[index];
            var button = CreateMenuButton(
                article.Text,
                true,
                false,
                () => AddArticle(article),
                priceText: MoneyFormat.Format(article.CatalogPrice));
            PlaceMenu(
                button,
                layout.ArticleX + (column * layout.ButtonWidth),
                articleY + (row * layout.ButtonHeight),
                layout.ButtonWidth,
                layout.ButtonHeight);
            images.Add(new MenuImageRequest(button, ButtonImageKind.Article, article.Id, true));
        }

        PlaceEmptySlots(articles.Count, layout.ArticleColumns, layout.ArticleRows, layout.ArticleX, articleY);
    }

    private async Task ApplyMenuImagesAsync(List<MenuImageRequest> requests, int version)
    {
        var catalogService = AppComposition.Services?.GetService<IPosCatalogService>();
        if (catalogService is null || version != _menuVersion)
        {
            return;
        }

        try
        {
            var familyIds = requests.Where(item => item.Kind == ButtonImageKind.Family).Select(item => item.Id).ToList();
            var subfamilyIds = requests.Where(item => item.Kind == ButtonImageKind.Subfamily).Select(item => item.Id).ToList();
            var articleIds = requests.Where(item => item.Kind == ButtonImageKind.Article).Select(item => item.Id).ToList();

            // Queries + decode Base64 fora do UI thread.
            var prepared = await Task.Run(async () =>
            {
                var images = await catalogService.GetButtonImagesAsync(familyIds, subfamilyIds, articleIds);
                var bitmaps = new Dictionary<(ButtonImageKind Kind, Guid Id), Bitmap?>();
                foreach (var request in requests)
                {
                    var source = request.Kind switch
                    {
                        ButtonImageKind.Family => images.Families,
                        ButtonImageKind.Subfamily => images.Subfamilies,
                        _ => images.Articles
                    };
                    if (source.TryGetValue(request.Id, out var imageBase64) == false
                        || string.IsNullOrWhiteSpace(imageBase64))
                    {
                        continue;
                    }

                    bitmaps[(request.Kind, request.Id)] = DecodeBitmapOffUi(imageBase64);
                }

                return bitmaps;
            }).ConfigureAwait(true);

            if (version != _menuVersion)
            {
                return;
            }

            const int chunk = 6;
            for (var index = 0; index < requests.Count; index++)
            {
                if (version != _menuVersion)
                {
                    return;
                }

                var request = requests[index];
                if (prepared.TryGetValue((request.Kind, request.Id), out var bitmap) == false
                    || bitmap is null)
                {
                    continue;
                }

                var label = ExtractMenuButtonLabel(request.Button);
                if (string.IsNullOrEmpty(label))
                {
                    continue;
                }

                var price = ExtractMenuPrice(request.Button);
                var imageClass = request.Fill ? "pos_menu_image_fill" : "pos_menu_image";
                var image = new Image
                {
                    Classes = { imageClass },
                    Source = bitmap,
                    ClipToBounds = true
                };
                var portraitArticle = request.Fill && _layout.IsPortrait;
                request.Button.Content = request.Button.Classes.Contains("pos_menu_subfamily")
                    ? BuildSubfamilyTileContent(label, image)
                    : BuildMenuTileContent(label, image, portraitArticle, price);

                if ((index + 1) % chunk == 0)
                {
                    await YieldUiAsync(paintFrame: false);
                }
            }
        }
        catch (Exception ex)
        {
            AppLogging.Warning(ex, "[PosWindow] Failed to load button images");
        }
    }

    private readonly record struct MenuImageRequest(Button Button, ButtonImageKind Kind, Guid Id, bool Fill);

    private void SelectPortraitFamily(Guid familyId, bool openSubfamilies)
    {
        _showFavorites = false;
        _portraitTab = openSubfamilies ? PortraitBrowseTab.Subfamilies : PortraitBrowseTab.Families;
        _familyId = familyId;
        _subfamilyPage = 0;
        _articlePage = 0;
        if (openSubfamilies)
        {
            _subfamilyTreeAtRoot = false;
        }

        _subfamilyId = SubfamiliesOfSelectedFamily().FirstOrDefault()?.Id;
        RefreshMenus();
    }

    private void DrillIntoFamilySubfamilies(Guid familyId)
    {
        _showFavorites = false;
        _portraitTab = PortraitBrowseTab.Subfamilies;
        _subfamilyTreeAtRoot = false;
        _familyId = familyId;
        _subfamilyPage = 0;
        _articlePage = 0;
        _subfamilyId = SubfamiliesOfSelectedFamily().FirstOrDefault()?.Id;
        RefreshMenus();
    }

    private void NavigateSubfamilyTreeUp()
    {
        _subfamilyTreeAtRoot = true;
        _subfamilyId = null;
        _articlePage = 0;
        RefreshMenus();
    }

    private void SelectFamily(Guid familyId)
    {
        _showFavorites = false;
        if (_layout.IsPortrait)
        {
            _portraitTab = PortraitBrowseTab.Families;
        }

        _familyId = familyId;
        _subfamilyPage = 0;
        _articlePage = 0;
        _subfamilyId = SubfamiliesOfSelectedFamily().FirstOrDefault()?.Id;
        RefreshMenus();
    }

    private void SelectSubfamily(Guid subfamilyId)
    {
        _showFavorites = false;
        if (_layout.IsPortrait)
        {
            _portraitTab = PortraitBrowseTab.Subfamilies;
            _subfamilyTreeAtRoot = false;
        }

        _subfamilyId = subfamilyId;
        _articlePage = 0;
        RefreshMenus();
    }

    private IReadOnlyList<PosMenuItem> SubfamiliesOfSelectedFamily()
    {
        if (_familyId is null)
        {
            return Array.Empty<PosMenuItem>();
        }

        return _catalog.Subfamilies.Where(item => item.ParentId == _familyId.Value).ToList();
    }

    private IReadOnlyList<PosArticle> ArticlesForCurrentView()
    {
        IEnumerable<PosArticle> articles;
        if (_showFavorites || (_layout.IsPortrait && _portraitTab == PortraitBrowseTab.Favorites))
        {
            // Artigos com tag favorito; se a BD não tiver nenhum, mostra todos (evita grelha vazia).
            var favorites = _catalog.Articles.Where(item => item.Favorite).ToList();
            articles = favorites.Count > 0 ? favorites : _catalog.Articles;
        }
        else if (_layout.IsPortrait
                 && _portraitTab == PortraitBrowseTab.Subfamilies
                 && _subfamilyTreeAtRoot)
        {
            return Array.Empty<PosArticle>();
        }
        else if (_layout.IsPortrait && _portraitTab == PortraitBrowseTab.Families && _familyId is Guid familyId)
        {
            var subIds = _catalog.Subfamilies
                .Where(item => item.ParentId == familyId)
                .Select(item => item.Id)
                .ToHashSet();
            articles = _catalog.Articles.Where(item => subIds.Contains(item.SubfamilyId));
            // Família sem match: não deixar a grelha vazia se o catálogo tem artigos.
            var matched = articles.ToList();
            if (matched.Count == 0 && _catalog.Articles.Count > 0)
            {
                articles = _catalog.Articles;
            }
            else
            {
                articles = matched;
            }
        }
        else if (_subfamilyId is null)
        {
            // Landscape sem subfamília: mostrar todos da família (via subIds) ou catálogo completo.
            if (_familyId is Guid selectedFamilyId)
            {
                var subIds = _catalog.Subfamilies
                    .Where(item => item.ParentId == selectedFamilyId)
                    .Select(item => item.Id)
                    .ToHashSet();
                var matched = _catalog.Articles.Where(item => subIds.Contains(item.SubfamilyId)).ToList();
                articles = matched.Count > 0 ? matched : _catalog.Articles;
            }
            else
            {
                articles = _catalog.Articles;
            }
        }
        else
        {
            articles = _catalog.Articles.Where(item => item.SubfamilyId == _subfamilyId.Value);
        }

        if (_layout.IsPortrait && string.IsNullOrWhiteSpace(_articleSearch) == false)
        {
            var term = _articleSearch.Trim();
            articles = articles.Where(item =>
                TextSearch.Contains(item.Text, term)
                || TextSearch.Contains(item.Code, term)
                || TextSearch.Contains(item.Barcode, term));
        }

        return articles.ToList();
    }

    private int FamilyPageCount() => PageCount(_catalog.Families.Count, _layout.FamilyRows);

    private int SubfamilyPageCount() => PageCount(SubfamiliesOfSelectedFamily().Count, VisibleSubfamilyColumns());

    private int ArticlePageCount() => PageCount(ArticlesForCurrentView().Count, _layout.ArticleColumns * _layout.ArticleRows);

    private static int PageCount(int count, int pageSize)
    {
        if (pageSize < 1)
        {
            return 1;
        }

        var pages = (int)Math.Ceiling(count / (double)pageSize);
        return pages < 1 ? 1 : pages;
    }

    private static IReadOnlyList<T> Page<T>(IReadOnlyList<T> items, int page, int pageSize)
    {
        return items.Skip(page * pageSize).Take(pageSize).ToList();
    }

    private void ChangePage(ref int page, int delta, int pageCount)
    {
        var next = page + delta;
        if (next < 0 || next >= pageCount)
        {
            return;
        }

        page = next;
        RefreshMenus();
    }

    private int VisibleSubfamilyColumns()
    {
        if (_layout.ButtonWidth < 1)
        {
            return _layout.SubfamilyColumns;
        }

        var fit = (_layout.SubfamilyPreviousX - _layout.SubfamilyX) / _layout.ButtonWidth;
        return fit < 1 ? _layout.SubfamilyColumns : Math.Min(_layout.SubfamilyColumns, fit);
    }

    private void PlaceEmptySlots(int filled, int columns, int rows, int originX, int originY)
    {
        if (columns < 1 || rows < 1)
        {
            return;
        }

        var total = columns * rows;
        for (var index = Math.Max(0, filled); index < total; index++)
        {
            var column = index % columns;
            var row = index / columns;
            PlaceMenu(
                new Border { Classes = { "pos_menu_slot" } },
                originX + (column * _layout.ButtonWidth),
                originY + (row * _layout.ButtonHeight),
                _layout.ButtonWidth,
                _layout.ButtonHeight);
        }
    }

    private Button CreateMenuButton(
        string text,
        bool article,
        bool selected,
        Action? click,
        string? imageBase64 = null,
        string? assetImageUri = null,
        bool subfamily = false,
        bool photoTile = false,
        bool favorites = false,
        string? priceText = null)
    {
        // Em portrait os artigos seguem a referência: fundo verde (não cinzento landscape).
        var colorClass = favorites
            ? "pos_menu_button_pink"
            : article && _layout.IsPortrait == false
                ? "pos_menu_button_grey"
                : "pos_menu_button_green";
        var button = new Button
        {
            Classes = { "pos_menu_button", colorClass }
        };
        if (article && _layout.IsPortrait)
        {
            button.Classes.Add("pos_fo_article");
        }
        else if (article)
        {
            button.Classes.Add("pos_menu_article");
        }

        var usePhotoTile = subfamily || photoTile;
        if (usePhotoTile)
        {
            button.Classes.Add("pos_menu_subfamily");
        }

        var image = TryLoadMenuImage(imageBase64, assetImageUri, fill: article || usePhotoTile);
        if (usePhotoTile)
        {
            button.Content = BuildSubfamilyTileContent(text, image);
        }
        else if (image is not null || (article && _layout.IsPortrait))
        {
            button.Content = BuildMenuTileContent(text, image, article && _layout.IsPortrait, priceText);
        }
        else if (string.IsNullOrEmpty(priceText))
        {
            button.Content = new TextBlock
            {
                Classes = { "pos_menu_caption" },
                Text = text,
                VerticalAlignment = VerticalAlignment.Center
            };
        }
        else
        {
            var stack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            stack.Children.Add(new TextBlock
            {
                Classes = { "pos_menu_caption" },
                Text = text,
                VerticalAlignment = VerticalAlignment.Center
            });
            stack.Children.Add(MenuPrice(priceText));
            button.Content = stack;
        }

        if (selected)
        {
            button.Classes.Add("pos_menu_button_selected");
        }

        if (article)
        {
            button.IsEnabled = ArticleButtonEnabled();
        }

        if (click is not null)
        {
            button.Click += (_, _) => click();
        }

        return button;
    }

    private static Control BuildMenuTileContent(string text, Image? image, bool portraitArticle, string? priceText = null)
    {
        var caption = new TextBlock
        {
            Classes = { portraitArticle ? "pos_fo_article_caption" : "pos_menu_caption" },
            Text = text
        };
        var content = new Grid { RowDefinitions = new RowDefinitions(string.IsNullOrEmpty(priceText) ? "*,Auto" : "*,Auto,Auto") };
        if (image is not null)
        {
            // Clip frame + Center alignment so UniformToFill crops symmetrically (not bottom-biased).
            var frame = new Border { Classes = { "pos_menu_image_clip" }, Child = image };
            Grid.SetRow(frame, 0);
            content.Children.Add(frame);
        }

        Grid.SetRow(caption, 1);
        content.Children.Add(caption);
        if (string.IsNullOrEmpty(priceText) == false)
        {
            var price = MenuPrice(priceText);
            Grid.SetRow(price, 2);
            content.Children.Add(price);
        }

        if (portraitArticle == false)
        {
            return content;
        }

        // Badge "+" canto superior direito (referência FO portrait).
        var host = new Panel();
        host.Children.Add(content);
        host.Children.Add(new Border
        {
            Classes = { "pos_fo_article_plus" },
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Child = new TextBlock { Classes = { "pos_fo_article_plus_text" }, Text = "+" }
        });
        return host;
    }

    private static void DimIfNotSelected(Button button, bool groupHasSelection)
    {
        if (groupHasSelection && button.Classes.Contains("pos_menu_button_selected") == false)
        {
            button.Classes.Add("pos_menu_dimmed");
        }
    }

    // Subfamily: image fills the button, caption overlaid at the bottom; ring/check mark the selection.
    private static Control BuildSubfamilyTileContent(string text, Image? image)
    {
        var tile = new Grid();
        if (image is not null)
        {
            tile.Children.Add(new Border { Classes = { "pos_menu_image_clip" }, Child = image });
        }

        tile.Children.Add(new Border
        {
            Classes = { image is null ? "pos_menu_subfamily_band_plain" : "pos_menu_subfamily_band" },
            Child = new TextBlock { Classes = { "pos_menu_caption" }, Text = text }
        });
        tile.Children.Add(new Border { Classes = { "pos_menu_subfamily_ring" } });
        tile.Children.Add(new Border
        {
            Classes = { "pos_menu_subfamily_check" },
            Child = new TextBlock { Classes = { "pos_menu_subfamily_check_text" }, Text = "✓" }
        });
        return new Border { Classes = { "pos_menu_subfamily_clip" }, Child = tile };
    }

    private static string ExtractMenuButtonLabel(Button button)
    {
        return button.Content switch
        {
            TextBlock text => text.Text ?? string.Empty,
            Border { Child: Panel tile } => tile.Children.OfType<Border>()
                .Where(item => item.Classes.Contains("pos_menu_subfamily_check") == false)
                .Select(item => item.Child).OfType<TextBlock>().LastOrDefault()?.Text ?? string.Empty,
            Grid grid => LastCaption(grid.Children.OfType<TextBlock>()),
            Panel panel => LastCaption(panel.Children.OfType<Grid>().SelectMany(g => g.Children.OfType<TextBlock>()))
                is { Length: > 0 } nested
                ? nested
                : LastCaption(panel.Children.OfType<TextBlock>()),
            _ => string.Empty
        };
    }

    private static string LastCaption(IEnumerable<TextBlock> blocks) =>
        blocks.Where(item => item.Classes.Contains("pos_menu_price") == false).LastOrDefault()?.Text ?? string.Empty;

    private static TextBlock MenuPrice(string price) => new()
    {
        Classes = { "pos_menu_price" },
        Text = price
    };

    private static string? ExtractMenuPrice(object? content)
    {
        switch (content)
        {
            case TextBlock text when text.Classes.Contains("pos_menu_price"):
                return text.Text;
            case Panel panel:
                foreach (var child in panel.Children)
                {
                    var found = ExtractMenuPrice(child);
                    if (found is not null)
                    {
                        return found;
                    }
                }

                break;
            case Decorator decorator:
                return ExtractMenuPrice(decorator.Child);
        }

        return null;
    }

    private Image? TryLoadMenuImage(string? imageBase64, string? assetImageUri, bool fill)
    {
        var imageClass = fill ? "pos_menu_image_fill" : "pos_menu_image";

        if (string.IsNullOrWhiteSpace(assetImageUri) == false)
        {
            return new Image
            {
                Classes = { "pos_menu_image" },
                Source = LoadBitmap(assetImageUri)
            };
        }

        var bitmap = TryLoadBitmapFromBase64(imageBase64);
        if (bitmap is null)
        {
            return null;
        }

        return new Image
        {
            Classes = { imageClass },
            Source = bitmap,
            ClipToBounds = true
        };
    }

    private Bitmap? TryLoadBitmapFromBase64(string? imageBase64)
    {
        if (string.IsNullOrWhiteSpace(imageBase64))
        {
            return null;
        }

        var payload = NormalizeImagePayload(imageBase64);
        if (_bitmaps.TryGetValue(payload, out var cached))
        {
            return cached;
        }

        var bitmap = DecodeBitmapOffUi(payload);
        if (bitmap is not null)
        {
            _bitmaps[payload] = bitmap;
        }

        return bitmap;
    }

    /// <summary>
    /// Decode Base64 / ficheiro sem tocar no cache de instância (seguro em Task.Run).
    /// </summary>
    internal static Bitmap? DecodeBitmapOffUi(string? imageBase64)
    {
        if (string.IsNullOrWhiteSpace(imageBase64))
        {
            return null;
        }

        var payload = NormalizeImagePayload(imageBase64);
        try
        {
            var bytes = Convert.FromBase64String(payload);
            // Keep the stream alive: Avalonia decodes from it while the bitmap is in use.
            return new Bitmap(new MemoryStream(bytes));
        }
        catch (FormatException)
        {
            var path = ResolveButtonImagePath(payload);
            return path is null ? null : new Bitmap(path);
        }
        catch
        {
            return null;
        }
    }

    private static string NormalizeImagePayload(string imageBase64)
    {
        var payload = imageBase64.Trim();
        var comma = payload.IndexOf(',');
        if (payload.StartsWith("data:", StringComparison.OrdinalIgnoreCase) && comma > 0)
        {
            payload = payload[(comma + 1)..];
        }

        return payload;
    }

    private static string? ResolveButtonImagePath(string value)
    {
        try
        {
            if (File.Exists(value))
            {
                return value;
            }

            var relative = value.TrimStart('\\', '/');
            var besideApp = Path.Combine(AppContext.BaseDirectory, relative);
            return File.Exists(besideApp) ? besideApp : null;
        }
        catch
        {
            return null;
        }
    }

    private enum ScrollChevron
    {
        Up,
        Down,
        Left,
        Right
    }

    private Button CreateScroll(ScrollChevron direction, Action click)
    {
        var file = direction switch
        {
            ScrollChevron.Up => "chevron_up.svg",
            ScrollChevron.Down => "chevron_down.svg",
            ScrollChevron.Left => "chevron_left.svg",
            _ => "chevron_right.svg"
        };
        var button = new Button
        {
            Classes = { "pos_scroll" },
            Content = new Avalonia.Svg.Skia.Svg(new Uri("avares://LogicPOS.App/"))
            {
                Classes = { "pos_scroll_icon" },
                Path = $"avares://LogicPOS.App/Assets/Images/Pos/{file}"
            }
        };
        button.Click += (_, _) => click();
        return button;
    }

    private void AddPadButton(string text, string iconFile, int column, int row, int columnSpan, string styleClass, Action click, int? half = null, bool forceCaption = false)
    {
        var layout = _layout;
        var iconOnly = forceCaption == false && (layout.IsPortrait || half is not null);
        var button = CreatePadButton(text, iconFile, styleClass, click, iconOnly, compact: iconOnly || half is not null);
        var width = layout.TicketButtonWidth * columnSpan;
        var x = layout.TicketPadX + PosLayout.Margin + (column * layout.TicketButtonWidth);
        if (half is int index)
        {
            width /= 2;
            x += index * width;
        }

        Place(
            button,
            x,
            layout.TicketPadY + PosLayout.Margin + (row * layout.TicketButtonHeight),
            width,
            layout.TicketButtonHeight,
            inset: 2);
    }

    private Button CreatePadButton(string text, string iconFile, string styleClass, Action click, bool iconOnly, bool compact)
    {
        var button = new Button
        {
            Classes = { "pos_pad_button", styleClass },
            Content = CreateIconContent(
                $"avares://LogicPOS.App/Assets/Images/Pos/{iconFile}",
                text,
                _layout.TicketIconSize,
                iconOnly)
        };
        ToolTip.SetTip(button, ListingLabelTips.Tooltip(text));
        if (compact)
        {
            button.Classes.Add("pos_pad_button_compact");
        }

        button.Click += (_, _) => click();
        _padButtons[text] = button;
        return button;
    }

    private Control CreateIconContent(string iconUri, string text, int iconSize, bool iconOnly = false)
    {
        var image = new Image
        {
            Classes = { "pos_button_icon" },
            Width = iconSize,
            Height = iconSize,
            Source = LoadBitmap(iconUri)
        };
        if (iconOnly)
        {
            return image;
        }

        var panel = new StackPanel
        {
            Spacing = 2,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        panel.Children.Add(image);
        panel.Children.Add(new TextBlock
        {
            Classes = { "pos_button_caption" },
            Text = text
        });
        return panel;
    }

    private static void AddStatusText(Grid grid, string text, int row, int column, string styleClass, HorizontalAlignment alignment)
    {
        var block = new TextBlock
        {
            Classes = { styleClass },
            Text = text,
            HorizontalAlignment = alignment
        };
        Grid.SetRow(block, row);
        Grid.SetColumn(block, column);
        grid.Children.Add(block);
    }

    private static void AddTicketHeader(Grid grid, string text, int column, bool right, int fontSize)
    {
        var block = new TextBlock
        {
            Classes = { right ? "pos_ticket_header_right" : "pos_ticket_header" },
            Text = text,
            FontSize = fontSize
        };
        Grid.SetColumn(block, column);
        grid.Children.Add(block);
    }

    private void PlaceMenu(Control control, int x, int y, int width, int height)
    {
        Place(control, x, y, width, height, inset: 2);
        _menuControls.Add(control);
    }

    private void Place(Control control, int x, int y, int width, int height, int inset = 0)
    {
        control.Width = width - (inset * 2);
        control.Height = height - (inset * 2);
        Canvas.SetLeft(control, x + inset);
        Canvas.SetTop(control, y + inset);
        // Reposicionar no mesmo Canvas (ex.: setas da pesquisa portrait) sem Add duplicado — evita ANR/crash.
        if (ReferenceEquals(control.Parent, Surface))
        {
            return;
        }

        if (control.Parent is Panel panel)
        {
            panel.Children.Remove(control);
        }

        Surface.Children.Add(control);
    }

    private async Task RefreshWorkSessionAsync()
    {
        var services = AppComposition.Services;
        if (services is null)
        {
            return;
        }

        try
        {
            var state = await Task.Run(async () =>
                    await services.GetRequiredService<IPosOrderService>().GetWorkSessionAsync())
                .ConfigureAwait(true);
            _dayOpen = state.DayOpen;
            _terminalOpen = state.TerminalOpen;
        }
        catch
        {
            _dayOpen = false;
            _terminalOpen = false;
        }

        ApplyFrontOfficeRules();
    }

    private async Task ReloadAccessAsync()
    {
        var services = AppComposition.Services;
        if (services is null)
        {
            _access = FrontOfficeAccess.All;
            return;
        }

        try
        {
            _access = await FrontOfficeAccess.LoadAsync(services);
        }
        catch
        {
            _access = FrontOfficeAccess.All;
        }

        await LoadVoltaRefundPreferenceAsync(services);
    }

    private async Task LoadVoltaRefundPreferenceAsync(IServiceProvider services)
    {
        try
        {
            var listing = services.GetService<IBackOfficeListingService>();
            if (listing is null)
            {
                return;
            }

            var value = await listing.GetPreferenceValueAsync(VoltaRefundPreferenceToken);
            if (string.IsNullOrWhiteSpace(value))
            {
                _voltaRefundEnabled = true;
                return;
            }

            _voltaRefundEnabled = value.Equals("true", StringComparison.OrdinalIgnoreCase)
                || value.Equals("1", StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            _voltaRefundEnabled = true;
        }
    }

    /// <summary>
    /// Day closed: the article stays clickable so the closed-day notice can show.
    /// Day open: the terminal session still gates the button.
    /// </summary>
    private bool ArticleButtonEnabled()
        => ClosedDayCommandGate.Allows(ClosedDayCommand.NewSale, _dayOpen) == false || _terminalOpen;

    private void ApplyFrontOfficeRules()
    {
        var selling = _terminalOpen;
        var editingTicket = _orderListMode == false;
        var hasLines = _ticket.HasLines;
        var hasOrder = _orderLines.Count > 0;

        foreach (var control in _menuControls)
        {
            if (control is Button button
                && (button.Classes.Contains("pos_menu_button_grey")
                    || button.Classes.Contains("pos_fo_article")))
            {
                button.IsEnabled = ArticleButtonEnabled();
            }
        }

        var canBrowse = UsesLinesScreen ? hasLines || hasOrder : editingTicket ? hasLines : hasOrder;
        var canFinish = hasLines && (editingTicket || UsesLinesScreen);
        var lineEditable = editingTicket ? hasLines : SelectedOrderLine is not null && _orderEditBusy == false;
        SetNamedButton(_padButtons, "Anterior", selling && canBrowse);
        SetNamedButton(_padButtons, "Próximo", selling && canBrowse);
        SetNamedButton(_padButtons, "Aumentar", selling && lineEditable);
        SetNamedButton(_padButtons, "Diminuir", selling && lineEditable);
        SetNamedButton(_padButtons, "Quantidade", selling && lineEditable);
        SetNamedButton(_padButtons, "Preço", selling && lineEditable && _access.AllowsChangePrice);
        SetNamedButton(_padButtons, "Peso", selling && lineEditable);
        SetNamedButton(_padButtons, "Desconto", selling && lineEditable);
        SetNamedButton(_padButtons, "Finalizar pedido", selling && canFinish);
        SetNamedButton(_padButtons, "Eliminar", selling && lineEditable && _access.AllowsDeleteTicket);
        SetNamedButton(_padButtons, "Pagamentos", selling && (hasLines || hasOrder) && _access.AllowsPayments);
        SetNamedButton(_padButtons, "Dividir", selling && hasOrder && ShowsSavedOrderOnly && _openOrderId is not null && _access.AllowsPayments);
        SetNamedButton(_padButtons, TablesPadLabel, selling);
        SetNamedButton(_padButtons, "Alternar lista", selling);
        SetNamedButton(_padButtons, "Cartão", selling);
        SetNamedButton(_padButtons, "Código de barras/Artigo", selling);
        if (_padButtons.TryGetValue("Reembolso de depósito", out var voltaRefund))
        {
            voltaRefund.IsVisible = _voltaRefundEnabled && FiscalFeatures.ShowsAtCommunication(FiscalFeatures.Current);
        }

        SetNamedButton(_padButtons, "Reembolso de depósito", selling && hasLines == false && _voltaRefundEnabled);

        var toolbarEnabled = hasLines == false;
        SetNamedButton(_toolbarButtons, "BackOffice", toolbarEnabled && _access.AllowsBackOffice);
        SetNamedButton(_toolbarButtons, "Sair da Sessão", toolbarEnabled);
        SetNamedButton(_toolbarButtons, "Utilizador", toolbarEnabled);
        SetNamedButton(_toolbarButtons, "Sessão", toolbarEnabled && _access.AllowsSession);
        SetNamedButton(_toolbarButtons, "Gaveta", toolbarEnabled && _access.AllowsCashDrawer);
        SetNamedButton(_toolbarButtons, "Relatórios", toolbarEnabled && _access.AllowsReports);
        SetNamedButton(_toolbarButtons, "Documentos", toolbarEnabled && _access.AllowsDocuments);
        SetNamedButton(_toolbarButtons, "Novo Doc.", toolbarEnabled && _access.AllowsNewDocument);
        SetNamedButton(_toolbarButtons, CreditNoteCaption, toolbarEnabled && _access.AllowsNewDocument);
        SetNamedButton(_toolbarButtons, IssueReceiptCaption, toolbarEnabled && _access.AllowsDocuments);
        SetNamedButton(_toolbarButtons, ReceiptsCaption, toolbarEnabled && _access.AllowsDocuments);

        DaySessionCaption.Text = _dayOpen ? "Fecho do dia" : "Abertura do dia";
        var dayAllowed = _dayOpen ? _access.AllowsDayClose : _access.AllowsDayOpen;
        // Close-day requires terminal closed first; open-day is always available when permitted
        DaySessionButton.IsEnabled = dayAllowed && (_dayOpen == false || _terminalOpen == false);
        // Cash drawer is only available when the day is open
        SessionMenuButton.IsEnabled = _dayOpen && _access.AllowsSession;

        if (_sessionStateLabel is not null)
        {
            var dayText = _dayOpen ? "Aberto" : "Fechado";
            var sessionText = _terminalOpen ? "Aberta" : "Fechada";
            _sessionStateLabel.Text = $"Dia: {dayText}  |  Sessão: {sessionText}";
        }
    }

    private bool RequireAccess(bool allowed, string message)
    {
        if (allowed)
        {
            return true;
        }

        ShowQuestion(TicketPrompt.Notice, "Permissão", message, question: false, confirmText: "Ok", showCancel: false);
        return false;
    }

    private static void SetNamedButton(Dictionary<string, Button> buttons, string name, bool enabled)
    {
        if (buttons.TryGetValue(name, out var button))
        {
            button.IsEnabled = enabled;
        }
    }

    private static void SetScrollEnabled(Button? button, bool enabled)
    {
        if (button is not null)
        {
            button.IsEnabled = enabled;
        }
    }
    private void UpdateClock()
    {
        if (_clockTimeLabel is null)
        {
            return;
        }

        var now = DateTime.Now;
        if (_clockDateLabel is not null)
        {
            _clockDateLabel.Text = UiDateTimeFormat.FormatLongDate(now);
        }

        _clockTimeLabel.Text = UiDateTimeFormat.FormatClockTime(now);
    }

    public Task ShowNewDocumentAsync(
        Guid? draftId = null,
        Guid? copyFromDocumentId = null,
        Guid? originFromDocumentId = null,
        string? originTargetType = null)
        => OpenNewDocumentAsync(draftId, copyFromDocumentId, originFromDocumentId, originTargetType);

    private async Task OpenNewDocumentAsync(
        Guid? draftId = null,
        Guid? copyFromDocumentId = null,
        Guid? originFromDocumentId = null,
        string? originTargetType = null,
        IReadOnlyList<PosTicketLine>? billLines = null)
    {
        if (RequireAccess(_access.AllowsNewDocument, "Não tem permissão para criar documentos.") == false)
        {
            return;
        }

        NewDocumentOverlay.IsVisible = true;
        FitHostedOverlays();
        var created = await NewDocumentHost.ShowAsync(
            draftId,
            copyFromDocumentId,
            originFromDocumentId,
            originTargetType,
            billLines,
            billLines is null ? null : _saleCustomer);
        NewDocumentOverlay.IsVisible = false;
        if (created)
        {
            if (string.IsNullOrEmpty(NewDocumentHost.CreatedPdfPath) == false)
            {
                await ShowPdfAsync(
                    NewDocumentHost.CreatedPdfPath,
                    NewDocumentHost.CreatedPdfTitle,
                    NewDocumentHost.CreatedDocumentId);
            }
        }
    }

    public async Task ShowPdfAsync(
        string path,
        string? title,
        Guid? documentId = null,
        string? preferredPrinter = null,
        LogicPOS.Core.BackOffice.BarcodeLabelPrintResult? barcode = null,
        ReportPreviewExports? exports = null)
    {
        var reportsOpen = ReportsOverlay.IsVisible;
        var newDocOpen = NewDocumentOverlay.IsVisible;
        ReportsOverlay.IsVisible = false;
        // PDF por cima do Novo documento (senão o preview fica tapado).
        NewDocumentOverlay.IsVisible = false;
        PdfOverlay.IsVisible = true;
        FitHostedOverlays();
        await PdfHost.ShowAsync(path, title, documentId, preferredPrinter, barcode, exports);
        PdfOverlay.IsVisible = false;
        NewDocumentOverlay.IsVisible = newDocOpen;
        ReportsOverlay.IsVisible = reportsOpen;
    }

    private async void ShowReports()
    {
        if (RequireAccess(_access.AllowsReports, "Não tem permissão para ver relatórios.") == false)
        {
            return;
        }

        HideListingOverlays();
        ReportsOverlay.IsVisible = true;
        FitHostedOverlays();
        try
        {
            await ReportsHost.ShowAsync();
        }
        catch (Exception exception)
        {
            App.WriteCrash("ShowReports", exception);
            ReportsOverlay.IsVisible = false;
        }
    }

    private void HideListingOverlays()
    {
        DocumentsOverlay.IsVisible = false;
        ReceiptOverlay.IsVisible = false;
        EntityOverlay.IsVisible = false;
        StockOverlay.IsVisible = false;
        NewDocumentOverlay.IsVisible = false;
        ReportsOverlay.IsVisible = false;
        PdfOverlay.IsVisible = false;
    }

    private async Task ShowDocumentsListingAsync()
    {
        HideListingOverlays();
        FoDialogChrome.ApplyHosted(DocumentsHost);
        ApplyFoListingTitleIcon(DocumentsTitleIcon, "Documentos");
        DocumentsOverlay.IsVisible = true;
        FitHostedOverlays();
        await DocumentsHost.ReloadAsync();
    }

    private async Task ShowReceiptEmissionAsync()
    {
        HideListingOverlays();
        FoDialogChrome.ApplyHosted(ReceiptHost);
        ApplyFoListingTitleIcon(ReceiptTitleIcon, "Emissão Recibos");
        ReceiptOverlay.IsVisible = true;
        FitHostedOverlays();
        await ReceiptHost.ReloadAsync();
    }

    private async Task ShowEntityListingAsync(string title)
    {
        HideListingOverlays();
        EntityTitle.Text = title;
        ApplyFoEntityTitleIcon(title);
        FoDialogChrome.ApplyHosted(EntityHost);
        EntityOverlay.IsVisible = true;
        FitHostedOverlays();
        await EntityHost.ShowAsync(title);
    }

    private async Task ShowStockOverlayAsync()
    {
        HideListingOverlays();
        StockOverlay.IsVisible = true;
        FitHostedOverlays();
        EnsureStockView();
        FoDialogChrome.ApplyHosted(_stockView);
        ApplyFoListingTitleIcon(StockTitleIcon, "Gestão de Stocks");
        if (_stockView is not null)
        {
            await _stockView.ReloadAsync();
        }
    }

    private void EnsureStockView()
    {
        if (_stockView is not null)
        {
            return;
        }

        try
        {
            _stockView = new StockManagementView();
            FoDialogChrome.ApplyHosted(_stockView);
            StockHost.Children.Clear();
            StockHost.Children.Add(_stockView);
        }
        catch (Exception exception)
        {
            App.WriteCrash("PosWindow.EnsureStockView", exception);
            StockHost.Children.Clear();
            StockHost.Children.Add(new TextBlock
            {
                Text = exception.Message,
                Classes = { "login_alert_message" }
            });
        }
    }

    private void ApplyFoEntityTitleIcon(string title)
        => ApplyFoListingTitleIcon(EntityTitleIcon, title);

    private static void ApplyFoListingTitleIcon(Image? icon, string title)
    {
        // Prefer the same BO menu SVG used for that page; FO toolbar PNGs only as fallback.
        var path = BackOfficePageIcons.UriFor(title)
                   ?? title switch
                   {
                       "Sessões de Trabalho" => "avares://LogicPOS.App/Assets/Images/Pos/icon_pos_toolbar_cashdrawer.png",
                       "Gestão de Stocks" => "avares://LogicPOS.App/Assets/Images/Pos/icon_pos_toolbar_merchandise_entry.png",
                       "Documentos" => "avares://LogicPOS.App/Assets/Images/Dialogs/icon_window_documents.png",
                       _ => "avares://LogicPOS.App/Assets/Images/Dialogs/icon_window_documents.png"
                   };

        DialogTitleIcons.Apply(icon, path);
    }

    private void OnCloseNamedOverlayClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string name })
        {
            return;
        }

        CloseNamedOverlay(name);
    }

    /// <summary>Title-bar X: hides the overlay named by the button Tag.</summary>
    private void CloseNamedOverlay(string name)
    {
        if (this.FindControl<Panel>(name) is Panel overlay)
        {
            overlay.IsVisible = false;
        }
    }

    /// <summary>
    /// Document list is the top listing dialog (PDF, new document, reports, and the other listings stay put).
    /// </summary>
    private bool IsDocumentsOverlayTop()
        => DocumentsOverlay.IsVisible
           && StockOverlay.IsVisible == false
           && EntityOverlay.IsVisible == false
           && ReceiptOverlay.IsVisible == false
           && PdfOverlay.IsVisible == false
           && NewDocumentOverlay.IsVisible == false
           && ReportsOverlay.IsVisible == false;

    private void OnTogglePopupSizeClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string frameName, Content: Panel icons })
        {
            return;
        }

        if (this.FindControl<Border>(frameName) is not Border frame || icons.Children.Count < 2)
        {
            return;
        }

        var expanded = double.IsNaN(frame.Width);
        if (expanded)
        {
            frame.Width = 1100;
            frame.Height = 700;
            frame.HorizontalAlignment = HorizontalAlignment.Center;
            frame.VerticalAlignment = VerticalAlignment.Center;
        }
        else
        {
            frame.Width = double.NaN;
            frame.Height = double.NaN;
            frame.HorizontalAlignment = HorizontalAlignment.Stretch;
            frame.VerticalAlignment = VerticalAlignment.Stretch;
        }

        icons.Children[0].IsVisible = expanded;
        icons.Children[1].IsVisible = expanded == false;
    }

    private bool TryCloseListingOverlay()
    {
        if (PdfOverlay.IsVisible || NewDocumentOverlay.IsVisible || ReportsOverlay.IsVisible)
        {
            return false;
        }

        Panel? open = StockOverlay.IsVisible ? StockOverlay
            : EntityOverlay.IsVisible ? EntityOverlay
            : ReceiptOverlay.IsVisible ? ReceiptOverlay
            : DocumentsOverlay.IsVisible ? DocumentsOverlay
            : null;
        if (open is null)
        {
            return false;
        }

        open.IsVisible = false;
        return true;
    }

    private void OnStartupOverlayPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (StartupOverlay.IsVisible == false
            || ClosedDayCommandGate.Allows(ClosedDayCommand.BackOffice, _dayOpen) == false
            || e.Source is not Control source
            || ReferenceEquals(source, StartupOverlay) == false)
        {
            return;
        }

        if (_toolbarButtons.TryGetValue("BackOffice", out var button) == false
            || button.IsEffectivelyEnabled == false
            || button.IsVisible == false)
        {
            return;
        }

        var point = e.GetPosition(button);
        var width = button.Bounds.Width;
        var height = button.Bounds.Height;
        if (width <= 0 || height <= 0 || point.X < 0 || point.Y < 0 || point.X > width || point.Y > height)
        {
            return;
        }

        e.Handled = true;
        StartupOverlay.IsVisible = false;
        ShowBackOffice();
    }

    private void ShowBackOffice() => ShowBackOffice(null);

    private BoShellWindow? _boShell;
    private Window? _frontOfficeShell;
    private bool _boShellStateWired;
    private bool _suppressBoShellWindowSync;

    /// <summary>
    /// Desktop PosShellWindow pins the FO shell so BO↔FO swaps do not rely on TopLevel while the shell is hidden (Linux).
    /// </summary>
    internal void AttachFrontOfficeShell(Window shell) => _frontOfficeShell = shell;

    private void ShowBackOffice(string? page)
    {
        if (RequireAccess(_access.AllowsBackOffice, "Não tem permissão para aceder ao BackOffice.") == false)
        {
            return;
        }

        var session = SessionCaption.Format(_terminalName, _userName);
        if (_backOffice is null)
        {
            _backOffice = new BackOfficeWindow(session);
            _backOffice.ReturnToPos += async (_, _) =>
            {
                if (OperatingSystem.IsAndroid())
                {
                    MobileHostView.SetHostedContent(this);
                }
                else
                {
                    RestoreFrontOfficeShell();
                }

                IsVisible = true;
                await ReloadCatalogAsync();
                FocusLinesEntry();
            };
            _backOffice.LoggedOut += (_, _) => Logout();
        }

        _backOffice.SetSessionLabel(session);
        _ = _backOffice.ApplyMenuAccessAsync();
        IsVisible = false;

        if (OperatingSystem.IsAndroid())
        {
            MobileHostView.SetHostedContent(_backOffice);
            _ = _backOffice.ActivateHostedAsync();
        }
        else
        {
            if (_boShell is null)
            {
                _boShell = new BoShellWindow(_backOffice);
            }

            WireBoShellWindowSync(_boShell);
            // Hide the FO shell so a full-screen black PosShell cannot sit behind a windowed BO.
            HideFrontOfficeShell();
            _boShell.Show();
            _boShell.Activate();
            _ = _backOffice.ActivateHostedAsync();
        }

        if (string.IsNullOrWhiteSpace(page) == false)
        {
            _backOffice.OpenPage(page);
        }
    }

    private Window? FrontOfficeShell
        => _frontOfficeShell ?? TopLevel.GetTopLevel(this) as Window;

    private void HideFrontOfficeShell()
    {
        if (FrontOfficeShell is not Window posShell)
        {
            return;
        }

        _suppressBoShellWindowSync = true;
        try
        {
            if (global::Avalonia.Application.Current?.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop
                && _boShell is not null)
            {
                desktop.MainWindow = _boShell;
            }

            posShell.Hide();
        }
        finally
        {
            _suppressBoShellWindowSync = false;
        }
    }

    private void RestoreFrontOfficeShell()
    {
        if (FrontOfficeShell is not Window posShell)
        {
            return;
        }

        _suppressBoShellWindowSync = true;
        try
        {
            if (global::Avalonia.Application.Current?.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop)
            {
                desktop.MainWindow = posShell;
            }

            // POS returns as the full-screen surface (BO may have been Normal/restored); the lines window as it was.
            if (UsesLinesWindow == false)
            {
                posShell.WindowDecorations = WindowDecorations.None;
                posShell.CanResize = false;
            }

            RestoreFrontOfficeState(posShell);
            posShell.Show();
            posShell.Activate();

            if (_boShell is not null)
            {
                _boShell.Hide();
            }
        }
        finally
        {
            // Defer: Hide() can raise WindowState on the next UI tick (seen on Linux) and re-hide the FO shell.
            Dispatcher.UIThread.Post(() => _suppressBoShellWindowSync = false, DispatcherPriority.Background);
        }
    }

    private void WireBoShellWindowSync(BoShellWindow boShell)
    {
        if (_boShellStateWired)
        {
            return;
        }

        _boShellStateWired = true;
        boShell.PropertyChanged += (_, args) =>
        {
            if (_suppressBoShellWindowSync
                || boShell.IsVisible == false
                || args.Property != Window.WindowStateProperty
                || FrontOfficeShell is not Window posShell
                || ReferenceEquals(posShell, boShell))
            {
                return;
            }

            // Minimize FO with BO; otherwise keep FO hidden so it never paints behind a non-maximized BO.
            if (boShell.WindowState == WindowState.Minimized)
            {
                if (posShell.WindowState != WindowState.Minimized)
                {
                    posShell.WindowState = WindowState.Minimized;
                }

                return;
            }

            if (posShell.WindowState == WindowState.Minimized)
            {
                RestoreFrontOfficeState(posShell);
            }

            if (posShell.IsVisible)
            {
                posShell.Hide();
            }
        };
    }

    private void RequestHostClose()
    {
        if (TopLevel.GetTopLevel(this) is Window window)
        {
            window.Close();
        }
    }

    private void ShowQuit()
    {
        QuitOverlay.IsVisible = true;
        FitHostedOverlays();
    }

    private void Logout()
    {
        ShowQuestion(
            TicketPrompt.Logout,
            "Sair da Sessão",
            "Confirma que deseja sair da sessão?",
            question: true,
            confirmText: "Sim",
            showCancel: true);
    }

    private async Task ConfirmLogoutAsync()
    {
        await ReleaseLicenceSeatAsync().ConfigureAwait(true);
        LoggedOut?.Invoke(this, EventArgs.Empty);
        RequestHostClose();
    }

    private async void OnQuitConfirmClick(object? sender, RoutedEventArgs e)
    {
        await ReleaseLicenceSeatAsync().ConfigureAwait(true);
        QuitOverlay.IsVisible = false;
        if (global::Avalonia.Application.Current?.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow?.Close();
            return;
        }

        // Android: sem janela — usar callback registado pelo MainActivity.
        App.ExitApplication?.Invoke();
    }

    private async Task<bool> ShowPaymentDialogAsync(PaymentWindow payment)
    {
        if (TopLevel.GetTopLevel(this) is Window owner)
        {
            return await payment.ShowDialog<bool>(owner);
        }

        Toast.Warning(this, "Pagamento ainda não está disponível neste dispositivo.");
        return false;
    }

    private static async Task ReleaseLicenceSeatAsync()
    {
        var login = AppComposition.Services?.GetService<ILoginService>();
        if (login is null)
        {
            return;
        }

        try
        {
            await login.SignOutAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Licence seat release failed: {ex}");
        }
    }

    private void OnQuitDismissClick(object? sender, RoutedEventArgs e)
    {
        QuitOverlay.IsVisible = false;
    }

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (QuitOverlay.IsVisible)
        {
            if (e.Key == Key.Enter)
            {
                OnQuitConfirmClick(this, new RoutedEventArgs());
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                QuitOverlay.IsVisible = false;
                e.Handled = true;
            }

            return;
        }

        if (HandleCustomerChoiceKey(e))
        {
            return;
        }

        // Ticket/Pedido notices and confirms: Escape dismisses (Não / Ok) and must not
        // fall through to Quantidade or other pad actions behind the overlay.
        if (TicketOverlay.IsVisible && _prompt is not TicketPrompt.None)
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                OnTicketDialogDismissClick(this, new RoutedEventArgs());
                return;
            }

            // Tab/Space/Enter must stay inside the modal (Cycle + re-focus if focus escaped).
            if (e.Key is Key.Tab or Key.Enter or Key.Space)
            {
                if (TicketOverlay.IsKeyboardFocusWithin == false)
                {
                    e.Handled = true;
                    FocusTicketDefaultButton();
                }
            }

            HandleKeypadKey(e);
            return;
        }

        if (_linesMenu is { IsOpen: true })
        {
            return;
        }

        // Document list: same close as the title-bar X, including when a filter TextBox has focus.
        // Other listings keep the TextBox guard below.
        if (e.Key == Key.Escape && IsDocumentsOverlayTop())
        {
            CloseNamedOverlay("DocumentsOverlay");
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape
            && TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is not TextBox
            && TryCloseListingOverlay())
        {
            e.Handled = true;
            return;
        }

        if (HandleOrdersListKey(e) || HandleShortcutKey(e) || HandleCellKey(e))
        {
            return;
        }

        if (CanCaptureScanner() == false)
        {
            return;
        }

        if (IsLinesEntryFocused)
        {
            OnLinesEntryKeyDown(e);
            return;
        }

        if (_scanner.TryHandleKey(e.Key, e.KeyModifiers, out var handled) && handled)
        {
            e.Handled = true;
        }
    }

    private bool CanCaptureScanner()
    {
        if (IsVisible == false || _backOffice is { IsVisible: true })
        {
            return false;
        }

        if (QuitOverlay.IsVisible
            || SessionOverlay.IsVisible
            || ListOverlay.IsVisible
            || DocumentsMenuOverlay.IsVisible
            || DocumentsOverlay.IsVisible
            || ReceiptOverlay.IsVisible
            || EntityOverlay.IsVisible
            || StockOverlay.IsVisible
            || NewDocumentOverlay.IsVisible
            || ReportsOverlay.IsVisible
            || PdfOverlay.IsVisible)
        {
            return false;
        }

        // Manual barcode/card dialog already owns the text box.
        if (_prompt is TicketPrompt.Barcode or TicketPrompt.Card)
        {
            return false;
        }

        if (TicketOverlay.IsVisible && _prompt is not TicketPrompt.None)
        {
            return false;
        }

        if (UsesLinesScreen && IsLinesDialogOpen())
        {
            return false;
        }

        // Do not steal keys while the operator types in a focused text box.
        if (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is TextBox && IsLinesEntryFocused == false)
        {
            return false;
        }

        return true;
    }

    private async void OnScannerCaptured(object? sender, ScannerCapturedEventArgs e)
    {
        if (AcceptsReading(ReferenceEquals(sender, _scanner)) == false)
        {
            return;
        }

        switch (e.Device)
        {
            case ScannerDevice.BarCodeReader:
                if (ClosedDayCommandGate.Allows(ClosedDayCommand.NewSale, _dayOpen) == false || _terminalOpen == false)
                {
                    ShowQuestion(TicketPrompt.Notice, "Sessão", "Abra o dia e a sessão antes de registar artigos.", question: false, confirmText: "Ok", showCancel: false);
                    break;
                }

                TryAddArticleByCode(e.Code);
                break;
            case ScannerDevice.CardReader:
            {
                var result = await LookupCardAsync(e.Code);
                if (result.Found == false && string.IsNullOrWhiteSpace(e.Code))
                {
                    break;
                }

                ShowQuestion(
                    TicketPrompt.Notice,
                    "Cartão",
                    result.Found ? $"Cliente: {result.Text}" : result.Text,
                    question: false,
                    confirmText: "Ok",
                    showCancel: false);
                break;
            }
        }
    }

    private Bitmap LoadBitmap(string uri)
    {
        if (_bitmaps.TryGetValue(uri, out var cached))
        {
            return cached;
        }

        var bitmap = new Bitmap(AssetLoader.Open(new Uri(uri)));
        _bitmaps[uri] = bitmap;
        return bitmap;
    }

    private void AddArticle(PosArticle article)
    {
        if (_savingLines)
        {
            _heldArticles.Add(article);
            return;
        }

        if (ClosedDayCommandGate.Allows(ClosedDayCommand.NewSale, _dayOpen) == false || _terminalOpen == false)
        {
            ShowQuestion(TicketPrompt.Notice, "Sessão", "Abra o dia e a sessão antes de registar artigos.", question: false, confirmText: "Ok", showCancel: false);
            return;
        }

        // On the lines screen a cancelled price must leave the selected line as it was
        _orderListMode = _orderListMode && UsesLinesScreen && article.RequiresPriceEntry;
        if (article.RequiresPriceEntry)
        {
            _pendingPriceArticle = article;
            ShowKeypad(TicketPrompt.Price, "Preço", 0m);
            return;
        }

        _ticket.Add(article);
        RefreshTicket();
    }

    private void SelectPreviousLine()
    {
        if (UsesLinesScreen)
        {
            MoveLinesSelection(-1);
            return;
        }

        if (_orderListMode)
        {
            _orderSelectedIndex = Math.Max(0, _orderSelectedIndex - 1);
        }
        else
        {
            _ticket.SelectPrevious();
        }

        RefreshTicket();
    }

    private void SelectNextLine()
    {
        if (UsesLinesScreen)
        {
            MoveLinesSelection(1);
            return;
        }

        if (_orderListMode)
        {
            _orderSelectedIndex = Math.Min(_orderLines.Count - 1, _orderSelectedIndex + 1);
        }
        else
        {
            _ticket.SelectNext();
        }

        RefreshTicket();
    }

    private void IncreaseSelected()
    {
        if (SelectedOrderLine is { } line)
        {
            var step = line.QuantityStep > 0m ? line.QuantityStep : 1m;
            _ = ChangeOrderLineAsync(line, line.Quantity + step, line.NetUnitPrice);
            return;
        }

        _ticket.IncreaseSelected();
        RefreshTicket();
    }

    private void DecreaseSelected()
    {
        if (SelectedOrderLine is { } line)
        {
            var step = line.QuantityStep > 0m ? line.QuantityStep : 1m;
            _ = ApplyLineEditAsync(line, PosLineField.Quantity, Math.Max(0m, line.Quantity - step));
            return;
        }

        _ticket.DecreaseSelected();
        RefreshTicket();
    }

    private PosTicketLine? SelectedOrderLine =>
        _orderListMode && _orderSelectedIndex >= 0 && _orderSelectedIndex < _orderLines.Count
            ? _orderLines[_orderSelectedIndex]
            : null;

    private async Task<bool> ChangeOrderLineAsync(PosTicketLine line, decimal quantity, decimal netUnitPrice, decimal? discount = null)
    {
        var services = AppComposition.Services;
        if (_orderEditBusy || services is null || _openOrderId is not Guid orderId)
        {
            return false;
        }

        var nextDiscount = discount ?? line.Discount;
        if (quantity == line.Quantity && netUnitPrice == line.NetUnitPrice && nextDiscount == line.Discount)
        {
            return true;
        }

        _orderEditBusy = true;
        string? error = null;
        try
        {
            var orders = services.GetRequiredService<IPosOrderService>();
            var keepOneLine = UsesLinesScreen && orders.CanReplaceLine(line, _orderLines);
            error = await PosOrderLineChange.ApplyAsync(orders, orderId, _currentTable?.Id, line, quantity, netUnitPrice, nextDiscount, keepOneLine);
        }
        catch (Exception exception)
        {
            error = exception.Message;
        }
        finally
        {
            _orderEditBusy = false;
        }

        _orderReloading = true;
        try
        {
            await ReloadCurrentTableAsync();
        }
        finally
        {
            _orderReloading = false;
        }

        SelectChangedOrderLine(line, quantity, netUnitPrice, nextDiscount, error is null);
        if (error is not null)
        {
            ShowQuestion(TicketPrompt.Notice, "Ordens", error, question: false, confirmText: "Ok", showCancel: false);
        }

        return error is null;
    }

    private void ToggleListMode()
    {
        _orderListMode = !_orderListMode;
        RefreshTicket();
    }

    private async void FinishTicket()
    {
        await FinishTicketAsync();
    }

    private async Task<bool> FinishTicketAsync()
    {
        if (_ticket.HasLines == false)
        {
            return true;
        }

        var services = AppComposition.Services;
        if (services is null)
        {
            return false;
        }

        var lines = _ticket.Lines
            .Select(line => new PosStoredLine(
                line.ArticleId,
                line.Quantity,
                line.NetUnitPrice,
                unitPrice: line.DisplayUnitPrice,
                priceWithVat: line.PriceIncludesVat,
                discount: line.Discount))
            .ToList();
        var saved = await services.GetRequiredService<IPosOrderService>().SaveAsync(_openOrderId, lines, _currentTable?.Id);
        if (saved.Succeeded == false)
        {
            ShowQuestion(TicketPrompt.Notice, "Aviso", saved.Error ?? "Não foi possível gravar o pedido.", question: false, confirmText: "Ok", showCancel: false);
            return false;
        }

        var ticketLines = _ticket.Lines.ToList();
        var tableCaption = CurrentTableCaption();
        _ticket.Clear();
        var printError = await FrontOfficePrinting.PrintOrderTicketAsync(tableCaption, ticketLines);
        await ReloadCurrentTableAsync();
        if (printError is not null)
        {
            ShowQuestion(TicketPrompt.Notice, "Pedido", $"O pedido foi gravado, mas não foi impresso: {printError}", question: false, confirmText: "Ok", showCancel: false);
        }

        return true;
    }

    private string CurrentTableCaption()
    {
        return _currentTable is null ? string.Empty : $"{TableSingularLabel} {_currentTable.Name}";
    }

    internal static bool UsesRetailOrderVocabulary()
    {
        var module = AppComposition.Services?.GetService<IConfiguration>()?["DatabaseSettings:Module"];
        return OperationModes.UsesRetailOrderVocabulary(module);
    }

    private string TablesPadLabel => UsesRetailOrderVocabulary() ? "Ordens" : "Mesas";

    private string TableSingularLabel => UsesRetailOrderVocabulary() ? "Ordem" : "Mesa";

    private string TablesDialogTitle => TablesPadLabel;

    private async Task LoadDefaultTableAsync()
    {
        var services = AppComposition.Services;
        if (services is null)
        {
            return;
        }

        try
        {
            var orderService = services.GetRequiredService<IPosOrderService>();
            var tables = await orderService.ListTablesAsync();
            var defaultId = await orderService.GetDefaultTableIdAsync();
            var table = tables.FirstOrDefault(item => item.Id == defaultId) ?? tables.FirstOrDefault();
            if (table is not null)
            {
                await SetCurrentTableAsync(table);
            }
        }
        catch
        {
            // Tables are optional: the POS keeps selling without a current table
        }
    }

    private async Task ReloadCurrentTableAsync()
    {
        var services = AppComposition.Services;
        if (services is null || _currentTable is null)
        {
            RefreshTicket();
            return;
        }

        var tables = await services.GetRequiredService<IPosOrderService>().ListTablesAsync();
        var table = tables.FirstOrDefault(item => item.Id == _currentTable.Id) ?? _currentTable;
        await SetCurrentTableAsync(table);
    }

    private async Task SetCurrentTableAsync(PosTableSlot table)
    {
        var sameOrder = _openOrderId is not null && _openOrderId == table.OrderId;
        if (_currentTable?.Id != table.Id)
        {
            _billDocumentType = null;
        }

        _currentTable = table;
        _openOrderId = table.OrderId;
        _orderLines.Clear();
        _orderTicketCount = 0;

        var services = AppComposition.Services;
        if (services is not null && table.OrderId is Guid orderId)
        {
            var stored = await services.GetRequiredService<IPosOrderService>().ReadLinesAsync(orderId);
            _orderTicketCount = stored.Select(line => line.TicketKey).Distinct().Count();
            foreach (var storedLine in stored)
            {
                var article = _catalog.Articles.FirstOrDefault(item => item.Id == storedLine.ArticleId);
                _orderLines.Add(PosTicketLine.FromStored(storedLine, article));
            }
        }

        _orderSelectedIndex = sameOrder ? Math.Min(_orderSelectedIndex, _orderLines.Count - 1) : -1;

        // GTK: selecting a table always presents the order items
        _orderListMode = true;
        if (_currentTableLabel is not null)
        {
            _currentTableLabel.Text = CurrentTableCaption();
        }

        RefreshTicket();
    }

    private void RequestSplit()
    {
        if (ShowsSavedOrderOnly == false || _openOrderId is null || _orderLines.Count == 0)
        {
            ShowQuestion(TicketPrompt.Notice, "Dividir conta", UsesRetailOrderVocabulary() ? "Mostre a ordem antes de a dividir." : "Mostre a mesa antes de a dividir.", question: false, confirmText: "Ok", showCancel: false);
            return;
        }

        _splitPeople = 0;
        ShowKeypad(TicketPrompt.Split, "Dividir conta", 2);
        TicketDialogConfirmText.Text = "Fechar";
    }

    private void OnSplitPeopleClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.Tag is not string tag || int.TryParse(tag, NumberStyles.Integer, CultureInfo.InvariantCulture, out var delta) == false)
        {
            return;
        }

        SetSplitPeople(_splitPeople + delta);
    }

    private void SetSplitPeople(int people)
    {
        if (_splitHost is null || _splitList is null || _splitNotice is null)
        {
            return;
        }

        if (_prompt != TicketPrompt.Split)
        {
            _splitHost.IsVisible = false;
            SplitPeopleButtons.IsVisible = false;
            return;
        }

        _splitHost.IsVisible = true;
        SplitPeopleButtons.IsVisible = true;
        if (people is < 2 or > 8)
        {
            _splitNotice.Text = people < 2
                ? "A divisão precisa de pelo menos 2 pessoas."
                : "O máximo é 8 pessoas.";
            UpdateSplitPeopleButtons();
            return;
        }

        if (_splitSeats.Any(seat => seat.Paid) && people != _splitPeople)
        {
            _splitNotice.Text = "O número de divisores fica bloqueado depois do primeiro pagamento.";
            UpdateSplitPeopleButtons();
            return;
        }

        if (people == _splitPeople && _splitSeats.Count == people)
        {
            _splitNotice.Text = string.Empty;
            UpdateSplitPeopleButtons();
            return;
        }

        _splitPeople = people;
        _splitNotice.Text = string.Empty;
        ClearSplitSeats();
        var total = OrderBill();
        var share = people == 0 ? 0m : MoneyRound(total / people);
        decimal used = 0;
        _splitFilling = true;
        for (var number = 1; number <= people; number++)
        {
            var amount = number == people ? MoneyRound(total - used) : share;
            used += amount;
            _splitList.Children.Add(CreateSplitSeat(number, amount));
        }

        _splitFilling = false;
        FitSplitFrame();
        UpdateSplitPeopleButtons();
    }

    private void UpdateSplitPeopleButtons()
    {
        var locked = _splitSeats.Any(seat => seat.Paid);
        SplitAddButton.IsEnabled = locked == false && _splitPeople < 8;
        SplitRemoveButton.IsEnabled = locked == false && _splitPeople > 2;
    }

    private void FitSplitFrame()
    {
        var rows = Math.Clamp(_splitSeats.Count, 2, 6);
        TicketFrame.Width = 460;
        TicketFrame.Height = 196 + (rows * 34);
        if (_splitScroll is not null)
        {
            _splitScroll.MaxHeight = rows * 34;
        }
    }

    private Control CreateSplitSeat(int number, decimal amount)
    {
        var seat = new SplitSeat { Number = number };
        var caption = new TextBlock
        {
            Text = number.ToString(CultureInfo.CurrentCulture),
            Classes = { "pos_ticket_cell" },
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        var box = new TextBox
        {
            Classes = { "pos_split_amount", "bo_touch_ready" },
            Text = amount.ToString("0.00", CultureInfo.CurrentCulture)
        };
        var keyboard = new Button
        {
            Classes = { "bo_touch_key" },
            Content = new Avalonia.Svg.Skia.Svg(new Uri("avares://LogicPOS.App/"))
            {
                Classes = { "bo_touch_key_icon" },
                Path = "avares://LogicPOS.App/Assets/Images/Listing/botao_teclado.svg"
            }
        };
        ToolTip.SetTip(keyboard, "Teclado virtual");
        keyboard.Click += (_, _) =>
        {
            if (seat.Paid)
            {
                return;
            }

            box.Focus();
            TouchKeyboard.Show(numeric: true);
        };
        var pay = new Button
        {
            Classes = { "pos_split_pay" },
            Content = "Pagar"
        };
        seat.Amount = box;
        seat.Keyboard = keyboard;
        seat.Pay = pay;
        box.LostFocus += (_, _) =>
        {
            if (_splitFilling == false && seat.Paid == false)
            {
                DistributeFrom(seat);
            }
        };
        pay.Click += async (_, _) => await PaySplitSeatAsync(seat);
        _splitSeats.Add(seat);

        var row = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("48,*,36,88"),
            Margin = new Avalonia.Thickness(0, 2)
        };
        Grid.SetColumn(box, 1);
        Grid.SetColumn(keyboard, 2);
        Grid.SetColumn(pay, 3);
        row.Children.Add(caption);
        row.Children.Add(box);
        row.Children.Add(keyboard);
        row.Children.Add(pay);
        return row;
    }

    private void DistributeFrom(SplitSeat edited)
    {
        var index = _splitSeats.IndexOf(edited);
        if (index < 0 || edited.Paid || TrySeatAmount(edited, out var value) == false || value < 0)
        {
            return;
        }

        var before = 0m;
        for (var i = 0; i < index; i++)
        {
            if (_splitSeats[i].Paid)
            {
                continue;
            }

            if (TrySeatAmount(_splitSeats[i], out var prior))
            {
                before += prior;
            }
        }

        var room = Math.Max(0m, OrderBill() - before);
        if (index == _splitSeats.Count - 1)
        {
            _splitFilling = true;
            SetSeatAmount(edited, Math.Min(value, room));
            _splitFilling = false;
            return;
        }

        var copies = Math.Max(0, _splitSeats.Count - index - 2);
        var group = copies + 1;
        decimal last;
        if (value * group > room)
        {
            value = MoneyRound(room / (group + 1));
            last = MoneyRound(room - (value * group));
        }
        else
        {
            last = MoneyRound(room - (value * group));
        }

        _splitFilling = true;
        SetSeatAmount(edited, value);
        for (var i = index + 1; i < _splitSeats.Count - 1; i++)
        {
            if (_splitSeats[i].Paid == false)
            {
                SetSeatAmount(_splitSeats[i], value);
            }
        }

        if (_splitSeats.Count > index + 1 && _splitSeats[^1].Paid == false)
        {
            SetSeatAmount(_splitSeats[^1], Math.Max(0m, last));
        }

        _splitFilling = false;
    }

    private async Task PaySplitSeatAsync(SplitSeat seat)
    {
        if (seat.Paid || _openOrderId is not Guid orderId || _splitNotice is null)
        {
            return;
        }

        if (TrySeatAmount(seat, out var amount) == false || amount <= 0)
        {
            _splitNotice.Text = "Indique o valor a pagar.";
            return;
        }

        var total = OrderBill();
        var lastSeat = _splitSeats.Count(item => item.Paid == false) == 1;
        if (lastSeat == false && amount > total + 0.009m)
        {
            _splitNotice.Text = "O valor é superior ao que falta na conta.";
            return;
        }

        var remainingTarget = lastSeat ? 0m : (total - amount).Round();
        var remaining = OrderSplitBalance.Remaining(_orderLines, remainingTarget);
        var removed = new List<PosTicketLine>();
        for (var i = 0; i < _orderLines.Count; i++)
        {
            var quantity = _orderLines[i].Quantity - remaining[i].Quantity;
            if (quantity > 0)
            {
                removed.Add(_orderLines[i].WithQuantity(quantity));
            }
        }

        var share = SplitBillShare.ForAmount(removed, amount, takeAll: true);
        var billed = PosBillTotal.Of(share.Select(item => item.Line));
        if (share.Count == 0 || billed != amount.Round())
        {
            _splitNotice.Text = "O valor não chega para igualar o pagamento à divisão.";
            return;
        }

        var services = AppComposition.Services;
        if (services is null)
        {
            return;
        }

        seat.Pay.IsEnabled = false;
        var payment = new PaymentWindow(share.Select(item => item.Line).ToList(), _saleCustomer, $"Divisor {seat.Number} de {_splitPeople}");
        var paid = await ShowPaymentDialogAsync(payment);
        if (paid != true)
        {
            seat.Pay.IsEnabled = true;
            return;
        }

        var orders = services.GetRequiredService<IPosOrderService>();
        for (var i = 0; i < _orderLines.Count; i++)
        {
            var line = _orderLines[i];
            var next = remaining[i];
            if (next.Quantity == line.Quantity && next.NetUnitPrice == line.NetUnitPrice)
            {
                continue;
            }

            var reduced = await orders.SetLineRemainingAsync(
                orderId,
                line.ArticleId,
                line.OrderNetUnitPrice,
                line.Quantity,
                next.Quantity,
                line.ToOrderNetUnitPrice(next.NetUnitPrice),
                line.OrderLineId);
            if (reduced.Succeeded == false)
            {
                _splitNotice.Text = reduced.Error ?? "Não foi possível reduzir a ordem.";
                seat.Pay.IsEnabled = true;
                await ReloadCurrentTableAsync();
                return;
            }
        }

        seat.Paid = true;
        seat.Amount.IsReadOnly = true;
        seat.Keyboard.IsEnabled = false;
        seat.Pay.Content = "Pago";
        seat.Pay.IsEnabled = false;
        _splitNotice.Text = string.Empty;
        await ReloadCurrentTableAsync();

        if (_splitSeats.All(item => item.Paid) || _orderLines.Count == 0)
        {
            try
            {
                await orders.CloseAsync(orderId);
            }
            catch (Exception exception)
            {
                _splitNotice.Text = $"Os pagamentos foram registados, mas a ordem não fechou: {exception.Message}";
                return;
            }

            _saleCustomer = null;
            CloseTicketDialog();
            await ReloadCurrentTableAsync();
        }
    }

    private void ClearSplitSeats()
    {
        _splitSeats.Clear();
        _splitList?.Children.Clear();
    }

    private decimal OrderBill() => PosBillTotal.Of(_orderLines);

    private static decimal MoneyRound(decimal value) => decimal.Round(value, 2, MidpointRounding.AwayFromZero);

    internal static string FormatQuantity(decimal quantity)
    {
        var thousandths = decimal.Round(quantity, 3, MidpointRounding.AwayFromZero);
        var cents = decimal.Round(quantity, 2, MidpointRounding.AwayFromZero);
        var format = thousandths == cents ? "0.00" : "0.000";
        return quantity.ToString(format, CultureInfo.CurrentCulture);
    }

    private static bool TrySeatAmount(SplitSeat seat, out decimal amount)
        => MoneyFormat.TryParse(seat.Amount.Text, out amount);

    private static void SetSeatAmount(SplitSeat seat, decimal amount)
    {
        var text = amount.ToString("0.00", CultureInfo.CurrentCulture);
        if (seat.Amount.Text != text)
        {
            seat.Amount.Text = text;
        }
    }

    private sealed class SplitSeat
    {
        public int Number { get; init; }

        public TextBox Amount { get; set; } = null!;

        public Button Keyboard { get; set; } = null!;

        public Button Pay { get; set; } = null!;

        public bool Paid { get; set; }
    }

    private void RequestChangeTable()
    {
        if (_openOrderId is null)
        {
            ShowQuestion(TicketPrompt.Notice, UsesRetailOrderVocabulary() ? "Mudar ordem" : "Mudar mesa", UsesRetailOrderVocabulary() ? "Não há uma ordem aberta." : "Não há um pedido aberto nesta mesa.", question: false, confirmText: "Ok", showCancel: false);
            return;
        }

        _tablePurpose = TablePurpose.ChangeOrder;
        ListTitle.Text = UsesRetailOrderVocabulary() ? "Mudar ordem" : "Mudar mesa";
    }

    private void RequestMoveLine()
    {
        if (_openOrderId is null || SelectedOrderLine is not PosTicketLine line)
        {
            ShowQuestion(TicketPrompt.Notice, "Mover linha", UsesRetailOrderVocabulary() ? "Selecione a linha da ordem." : "Selecione a linha do pedido.", question: false, confirmText: "Ok", showCancel: false);
            return;
        }

        _moveLine = line;
        _tablePurpose = TablePurpose.MoveLine;
        ListTitle.Text = "Mover linha";
    }

    private async void ShowOrders()
    {
        _tablePurpose = TablePurpose.Browse;
        _moveLine = null;
        var services = AppComposition.Services;
        if (services is null)
        {
            return;
        }

        IReadOnlyList<PosTableSlot> tables;
        try
        {
            var orderService = services.GetRequiredService<IPosOrderService>();
            var tablesTask = orderService.ListTablesAsync();
            var totalTask = orderService.SumFinalizedOpenOrdersAsync();
            await Task.WhenAll(tablesTask, totalTask);
            tables = await tablesTask;
            _tablesOrdersTotal = await totalTask;
        }
        catch (Exception exception)
        {
            ShowQuestion(TicketPrompt.Notice, "Aviso", exception.Message, question: false, confirmText: "Ok", showCancel: false);
            return;
        }

        if (tables.Count == 0)
        {
            IReadOnlyList<PosOpenOrder> orders;
            try
            {
                orders = await services.GetRequiredService<IPosOrderService>().ListOpenAsync();
            }
            catch (Exception exception)
            {
                ShowQuestion(TicketPrompt.Notice, "Aviso", exception.Message, question: false, confirmText: "Ok", showCancel: false);
                return;
            }

            ShowList("Ordens", orders.Select(order => (order.Id.ToString(), order.Label)).ToList(), "Não existem ordens abertas.");
            return;
        }

        _tableSlots = tables.ToList();
        _tableFilter = "all";
        var current = _tableSlots.FirstOrDefault(item => item.Id == _currentTable?.Id);
        _tablePlaceId = current?.PlaceId ?? _tableSlots.FirstOrDefault()?.PlaceId;
        _pickedTableKey = current?.Id.ToString();
        var placeIndex = _tableSlots.Select(item => item.PlaceId).Distinct().ToList().IndexOf(_tablePlaceId ?? Guid.Empty);
        _tablesPlacesPage = Math.Max(0, placeIndex) / TablesPlacesPerPage;
        var tableIndex = current is null ? -1 : _tableSlots.Where(MatchesTableFilter).ToList().IndexOf(current);
        _tablesPage = Math.Max(0, tableIndex) / TablesPerPage;
        ShowTableDialog();
    }

    private void ShowTableDialog()
    {
        ListTitle.Text = _tablePurpose switch
        {
            TablePurpose.ChangeOrder => UsesRetailOrderVocabulary() ? "Mudar ordem" : "Mudar mesa",
            TablePurpose.MoveLine => "Mover linha",
            _ => TablesDialogTitle
        };
        TablesChangeText.Text = UsesRetailOrderVocabulary() ? "Mudar ordem" : "Mudar mesa";
        if (TablesBar.Child is Panel tablesActions)
        {
            foreach (var child in tablesActions.Children.OfType<Control>())
            {
                child.IsVisible = true;
            }

            foreach (var filter in tablesActions.Children.OfType<Button>().Where(item => item.Tag is string))
            {
                filter.Classes.Set("selected", string.Equals(filter.Tag as string, _tableFilter, StringComparison.Ordinal));
            }
        }

        TablesChangeButton.IsVisible = _openOrderId is not null;
        TablesMoveButton.IsVisible = _orderListMode && SelectedOrderLine is not null;
        UpdateTablesActions();
        ListTitleIcon.IsVisible = true;
        ListTitleIcon.Source = LoadBitmap("avares://LogicPOS.App/Assets/Images/Dialogs/icon_window_tables_retail.png");
        ListFrame.Width = 880;
        ListFrame.Height = 520;
        ListFrame.MaxHeight = double.PositiveInfinity;
        TablesBar.IsVisible = true;
        ListActions.IsVisible = false;
        RenderTables();
        ListOverlay.IsVisible = true;
        FitHostedOverlays();
    }

    private void RestoreListChrome()
    {
        TablesBar.IsVisible = false;
        ListActions.IsVisible = true;
        TablesTotalBar.IsVisible = false;
        ListFrame.Width = 560;
        ListFrame.Height = double.NaN;
        ListFrame.MaxHeight = 360;
    }

    private void RenderTables()
    {
        ListHost.Children.Clear();
        TablesTotalText.Text = $"Total em mesas: {MoneyFormat.Format(_tablesOrdersTotal)}";
        TablesTotalBar.IsVisible = true;

        var places = _tableSlots
            .GroupBy(table => table.PlaceId)
            .Select(group => (Id: group.Key, Name: group.First().PlaceName))
            .ToList();
        if (_tablePlaceId is null || places.Any(place => place.Id == _tablePlaceId) == false)
        {
            _tablePlaceId = places.FirstOrDefault().Id;
        }

        var body = new Grid { Classes = { "pos_tables_body" } };
        body.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(TablesPlaceColumnWidth)));
        body.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        body.RowDefinitions.Add(new RowDefinition(GridLength.Star));
        body.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        var placesPanel = new StackPanel();
        var tablesPanel = new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Top
        };
        var tablesScroll = new ScrollViewer
        {
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            Content = tablesPanel
        };
        Grid.SetColumn(tablesScroll, 1);
        body.Children.Add(placesPanel);
        body.Children.Add(tablesScroll);

        var placePages = Math.Max(1, (places.Count + TablesPlacesPerPage - 1) / TablesPlacesPerPage);
        _tablesPlacesPage = Math.Clamp(_tablesPlacesPage, 0, placePages - 1);
        foreach (var place in places.Skip(_tablesPlacesPage * TablesPlacesPerPage).Take(TablesPlacesPerPage))
        {
            var placeId = place.Id;
            var button = new Button
            {
                Classes = { "pos_doc_menu", "pos_tables_place" },
                Content = new StackPanel
                {
                    Children =
                    {
                        new Image
                        {
                            Classes = { "pos_doc_menu_icon" },
                            Source = LoadBitmap("avares://LogicPOS.App/Assets/Images/BackOffice/icon_other_tables.png")
                        },
                        new TextBlock { Classes = { "pos_doc_menu_caption" }, Text = place.Name }
                    }
                }
            };
            if (placeId == _tablePlaceId)
            {
                button.Classes.Add("selected");
            }

            button.Click += (_, _) =>
            {
                _tablePlaceId = placeId;
                _tablesPage = 0;
                RenderTables();
            };
            placesPanel.Children.Add(button);
        }

        var visibleTables = _tableSlots.Where(MatchesTableFilter).ToList();
        var tablePages = Math.Max(1, (visibleTables.Count + TablesPerPage - 1) / TablesPerPage);
        _tablesPage = Math.Clamp(_tablesPage, 0, tablePages - 1);
        foreach (var table in visibleTables.Skip(_tablesPage * TablesPerPage).Take(TablesPerPage))
        {
            var key = table.Id.ToString();
            var content = new StackPanel { Classes = { "pos_table_content" } };
            content.Children.Add(new TextBlock { Classes = { "pos_table_name" }, Text = table.Name });
            content.Children.Add(new TextBlock
            {
                Classes = { "pos_table_time" },
                Text = table.State == PosTableState.Open && table.OpenedAt is DateTime openedAt
                    ? $"Aberta às {openedAt:HH:mm}"
                    : string.Empty
            });
            var status = new Border { Classes = { "pos_table_status" } };
            if (table.State == PosTableState.Open)
            {
                status.Classes.Add("pos_table_status_open");
                status.Child = new TextBlock { Classes = { "pos_table_status_text" }, Text = MoneyFormat.Format(table.Total) };
            }
            else if (table.State == PosTableState.Reserved)
            {
                status.Classes.Add("pos_table_status_reserved");
                status.Child = new TextBlock { Classes = { "pos_table_status_text" }, Text = "Reservada" };
            }

            content.Children.Add(status);
            var button = new Button
            {
                Classes = { "pos_table_button" },
                Content = content
            };
            if (_pickedTableKey == key)
            {
                button.Classes.Add("selected");
            }

            button.Click += (_, _) =>
            {
                _pickedTableKey = key;
                RenderTables();
            };
            tablesPanel.Children.Add(button);
        }

        var placeScroll = CreateTablesScroller(
            () => { _tablesPlacesPage--; RenderTables(); },
            () => { _tablesPlacesPage++; RenderTables(); },
            _tablesPlacesPage > 0,
            _tablesPlacesPage < placePages - 1);
        Grid.SetRow(placeScroll, 1);
        body.Children.Add(placeScroll);

        var tableScroll = CreateTablesScroller(
            () => { _tablesPage--; RenderTables(); },
            () => { _tablesPage++; RenderTables(); },
            _tablesPage > 0,
            _tablesPage < tablePages - 1);
        tableScroll.HorizontalAlignment = HorizontalAlignment.Right;
        Grid.SetRow(tableScroll, 1);
        Grid.SetColumn(tableScroll, 1);
        body.Children.Add(tableScroll);
        ListHost.Children.Add(body);
        UpdateTablesActions();
    }

    private StackPanel CreateTablesScroller(Action previous, Action next, bool canPrevious, bool canNext)
    {
        var previousButton = CreateScroll(ScrollChevron.Left, previous);
        var nextButton = CreateScroll(ScrollChevron.Right, next);
        previousButton.Classes.Add("pos_tables_scroll");
        nextButton.Classes.Add("pos_tables_scroll");
        previousButton.IsEnabled = canPrevious;
        nextButton.IsEnabled = canNext;
        return new StackPanel
        {
            Classes = { "pos_tables_scroller" },
            Children = { previousButton, nextButton }
        };
    }

    private bool MatchesTableFilter(PosTableSlot table)
    {
        if (_tablePlaceId is Guid placeId && table.PlaceId != placeId)
        {
            return false;
        }

        return _tableFilter switch
        {
            "free" => table.State == PosTableState.Free,
            "open" => table.State == PosTableState.Open,
            "reserved" => table.State == PosTableState.Reserved,
            _ => true
        };
    }

    private void OnTablesFilterClick(object? sender, RoutedEventArgs e)
    {
        _tableFilter = (sender as Button)?.Tag as string ?? "all";
        _tablesPage = 0;
        if (sender is Button button && button.Parent is Panel panel)
        {
            foreach (var child in panel.Children.OfType<Button>().Where(item => item.Tag is string))
            {
                child.Classes.Remove("selected");
            }

            button.Classes.Add("selected");
        }

        RenderTables();
    }

    private async void OnTablesOrdersClick(object? sender, RoutedEventArgs e)
    {
        var picked = _tableSlots.FirstOrDefault(item => item.Id.ToString() == _pickedTableKey);
        await ShowOpenOrdersAsync(picked?.Id, picked?.Name).ConfigureAwait(true);
    }

    private async Task ShowOpenOrdersAsync(Guid? tableId, string? tableName)
    {
        var services = AppComposition.Services;
        if (services is null)
        {
            return;
        }

        var orders = await services.GetRequiredService<IPosOrderService>().ListOpenAsync();
        if (tableId is Guid tid)
        {
            orders = orders.Where(order => order.TableId == tid || order.Id == _tableSlots.FirstOrDefault(t => t.Id == tid)?.OrderId)
                .ToList();
        }

        _ordersViewTableId = tableId;
        _ordersViewItems = orders;
        OrdersTitle.Text = tableId is null || string.IsNullOrWhiteSpace(tableName)
            ? TablesDialogTitle
            : $"{TablesDialogTitle} :: {TableSingularLabel} {tableName}";
        RenderOpenOrdersList();
        if (OrdersDeleteAllButton is not null)
        {
            OrdersDeleteAllButton.IsEnabled = orders.Count > 0;
            OrdersDeleteAllButton.IsVisible = tableId is not null;
        }

        OrdersOverlay.IsVisible = true;
        FitHostedOverlays();
    }

    private void RenderOpenOrdersList()
    {
        OrdersHost.Children.Clear();
        if (_ordersViewItems.Count == 0)
        {
            OrdersHost.Children.Add(new TextBlock { Classes = { "pos_list_empty" }, Text = "Não existem ordens abertas." });
            return;
        }

        foreach (var order in _ordersViewItems)
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 0, 0, 6) };
            var open = new Button { Classes = { "pos_list_item" }, Content = order.Label, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch };
            var orderId = order.Id;
            open.Click += async (_, _) =>
            {
                OrdersOverlay.IsVisible = false;
                await OpenOrderAsync(orderId.ToString());
            };
            var delete = new Button
            {
                Classes = { "login_alert_action" },
                Width = 72,
                Height = 44,
                Margin = new Thickness(8, 0, 0, 0),
                Content = new TextBlock { Classes = { "login_alert_action_text" }, Text = "Eliminar", TextWrapping = TextWrapping.NoWrap }
            };
            delete.Click += (_, _) =>
            {
                _pendingDeleteOrderId = orderId;
                ShowDeleteOrderQuestion(
                    TicketPrompt.DeleteOpenOrder,
                    "Eliminar pedido",
                    "Confirma que deseja eliminar este pedido?",
                    "Sim");
            };
            Grid.SetColumn(delete, 1);
            row.Children.Add(open);
            row.Children.Add(delete);
            OrdersHost.Children.Add(row);
        }
    }

    private void OnOrdersDeleteAllClick(object? sender, RoutedEventArgs e)
    {
        if (_ordersViewTableId is null || _ordersViewItems.Count == 0)
        {
            return;
        }

        ShowDeleteOrderQuestion(
            TicketPrompt.DeleteOpenOrdersAll,
            "Eliminar todas",
            $"Eliminar todas as {_ordersViewItems.Count} ordens abertas desta {TableSingularLabel.ToLowerInvariant()}?",
            "Eliminar");
    }

    private async Task ConfirmDeleteAllOpenOrdersAsync(string reason)
    {
        foreach (var order in _ordersViewItems.ToList())
        {
            await DeleteOpenOrderAsync(order.Id, reason, reloadUi: false).ConfigureAwait(true);
        }

        var table = _tableSlots.FirstOrDefault(item => item.Id == _ordersViewTableId);
        await ShowOpenOrdersAsync(_ordersViewTableId, table?.Name).ConfigureAwait(true);
        await ReloadTablesAfterOrderChangeAsync().ConfigureAwait(true);
    }

    private async Task DeleteOpenOrderAsync(Guid orderId, string reason, bool reloadUi = true)
    {
        var services = AppComposition.Services;
        if (services is null)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(reason))
        {
            ShowQuestion(TicketPrompt.Notice, TablesDialogTitle, "Indique o motivo da eliminação.", question: false, confirmText: "Ok", showCancel: false);
            return;
        }

        var result = await services.GetRequiredService<IPosOrderService>().DeleteOpenOrderAsync(orderId, reason.Trim());
        if (result.Succeeded == false)
        {
            ShowQuestion(TicketPrompt.Notice, TablesDialogTitle, result.Error ?? "Não foi possível eliminar a ordem.", question: false, confirmText: "Ok", showCancel: false);
            return;
        }

        if (reloadUi == false)
        {
            return;
        }

        var table = _tableSlots.FirstOrDefault(item => item.Id == _ordersViewTableId);
        await ShowOpenOrdersAsync(_ordersViewTableId, table?.Name).ConfigureAwait(true);
        await ReloadTablesAfterOrderChangeAsync().ConfigureAwait(true);
    }

    private async Task ReloadTablesAfterOrderChangeAsync()
    {
        var services = AppComposition.Services;
        if (services is null)
        {
            return;
        }

        try
        {
            var orderService = services.GetRequiredService<IPosOrderService>();
            var tablesTask = orderService.ListTablesAsync();
            var totalTask = orderService.SumFinalizedOpenOrdersAsync();
            await Task.WhenAll(tablesTask, totalTask);
            _tableSlots = (await tablesTask).ToList();
            _tablesOrdersTotal = await totalTask;
            if (TablesBar.IsVisible)
            {
                RenderTables();
            }
        }
        catch
        {
            // Best-effort refresh after delete.
        }
    }

    private void OnOrdersDismissClick(object? sender, RoutedEventArgs e)
    {
        OrdersOverlay.IsVisible = false;
        _ordersViewItems = Array.Empty<PosOpenOrder>();
        _ordersViewTableId = null;
    }

    private const string VoltaTitleBase = "Talão de reembolso de depósito";
    private const string VoltaArticleCode = "SDRVDEP";
    private const string VoltaPaymentToken = "OU";
    private PosArticle? _voltaArticle;
    private PosCustomer? _voltaCustomer;

    private async void ShowVoltaRefund()
    {
        _voltaArticle = _catalog.Articles.FirstOrDefault(item =>
            string.Equals(item.Code, VoltaArticleCode, StringComparison.OrdinalIgnoreCase));
        if (_voltaArticle is null)
        {
            ShowQuestion(TicketPrompt.Notice, VoltaTitleBase, "Crie o artigo de depósito de vasilhame antes de emitir o talão de reembolso de depósito.", question: false, confirmText: "Ok", showCancel: false);
            return;
        }

        var services = AppComposition.Services;
        try
        {
            _voltaCustomer = await services.GetRequiredService<IPosCustomerService>().GetFinalConsumerAsync();
            var documents = await services.GetRequiredService<IPosDocumentService>().ListSourceDocumentsAsync();
            VoltaOrigin.ItemsSource = documents
                .Where(item => IsVoltaOriginLabel(item.Label))
                .Select(item => new ComboBoxItem { Content = item.Label, Tag = item.Id })
                .Prepend(new ComboBoxItem { Content = string.Empty, Tag = null })
                .ToList();
            VoltaOrigin.SelectedIndex = 0;
        }
        catch (Exception exception)
        {
            ShowQuestion(TicketPrompt.Notice, VoltaTitleBase, exception.Message, question: false, confirmText: "Ok", showCancel: false);
            return;
        }

        VoltaCustomer.Text = _voltaCustomer?.Name ?? string.Empty;
        VoltaCustomerMatches.Children.Clear();
        VoltaQuantity.Text = "1";
        VoltaPaymentMethod.Text = "Outros (OU)";
        VoltaNotice.Text = string.Empty;
        UpdateVoltaTitle();
        VoltaOverlay.IsVisible = true;
        FitHostedOverlays();
        VoltaQuantity.Focus();
    }

    private static bool IsVoltaOriginLabel(string label)
    {
        var text = label.TrimStart();
        return text.StartsWith("FS ", StringComparison.OrdinalIgnoreCase)
            || text.StartsWith("FR ", StringComparison.OrdinalIgnoreCase);
    }

    private decimal VoltaNetUnitPrice()
    {
        if (_voltaArticle is null)
        {
            return 0m;
        }

        return _voltaArticle.PriceIncludesVat
            ? _voltaArticle.CatalogPrice / (1m + _voltaArticle.VatPercentage / 100m)
            : _voltaArticle.CatalogPrice;
    }

    private bool TryGetVoltaQuantity(out decimal quantity)
    {
        return QuantityFormat.TryParse(VoltaQuantity.Text, out quantity) && quantity > 0;
    }

    private void UpdateVoltaTitle()
    {
        var total = 0m;
        if (_voltaArticle is not null && TryGetVoltaQuantity(out var quantity))
        {
            total = DocumentLineCalculator
                .Calculate(VoltaNetUnitPrice(), quantity, 0, _voltaArticle.VatPercentage, useAgtRounding: false)
                .TotalFinal
                .Round();
        }

        VoltaTitle.Text = $"{VoltaTitleBase} - Total a reembolsar: {MoneyFormat.Format(total)}";
    }

    private void OnVoltaQuantityChanged(object? sender, TextChangedEventArgs e)
    {
        if (VoltaTitle is not null)
        {
            UpdateVoltaTitle();
        }
    }

    private void OnVoltaCustomerKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            _ = SearchVoltaCustomerAsync();
        }
    }

    private void OnVoltaCustomerLostFocus(object? sender, RoutedEventArgs e)
    {
        if (string.Equals(VoltaCustomer.Text, _voltaCustomer?.Name, StringComparison.Ordinal) == false)
        {
            _ = SearchVoltaCustomerAsync();
        }
    }

    private async Task SearchVoltaCustomerAsync()
    {
        var text = (VoltaCustomer.Text ?? string.Empty).Trim();
        VoltaCustomerMatches.Children.Clear();
        if (text.Length == 0)
        {
            _voltaCustomer = null;
            return;
        }

        IReadOnlyList<PosCustomer> customers;
        try
        {
            customers = await AppComposition.Services.GetRequiredService<IPosCustomerService>().SearchAsync(text);
        }
        catch (Exception exception)
        {
            VoltaNotice.Text = exception.Message;
            return;
        }

        if (customers.Count == 1)
        {
            SelectVoltaCustomer(customers[0]);
            return;
        }

        _voltaCustomer = null;
        if (customers.Count == 0)
        {
            VoltaNotice.Text = "Cliente não encontrado.";
            return;
        }

        foreach (var customer in customers.Take(4))
        {
            var button = new Button { Classes = { "pos_list_item" }, Content = $"{customer.Name} ({customer.FiscalNumber})" };
            button.Click += (_, _) => SelectVoltaCustomer(customer);
            VoltaCustomerMatches.Children.Add(button);
        }
    }

    private void SelectVoltaCustomer(PosCustomer customer)
    {
        _voltaCustomer = customer;
        VoltaCustomer.Text = customer.Name;
        VoltaCustomerMatches.Children.Clear();
        VoltaNotice.Text = string.Empty;
    }

    private void OnVoltaDismissClick(object? sender, RoutedEventArgs e)
    {
        VoltaOverlay.IsVisible = false;
    }

    private async void OnVoltaConfirmClick(object? sender, RoutedEventArgs e)
    {
        if (_voltaArticle is null)
        {
            VoltaNotice.Text = "Crie o artigo de depósito de vasilhame antes de emitir o talão de reembolso de depósito.";
            return;
        }

        if (_voltaCustomer is null)
        {
            VoltaNotice.Text = "Selecione o cliente.";
            return;
        }

        if (TryGetVoltaQuantity(out var quantity) == false)
        {
            VoltaNotice.Text = "Indique uma quantidade válida.";
            return;
        }

        var originId = (VoltaOrigin.SelectedItem as ComboBoxItem)?.Tag as Guid?;
        var line = new PosSaleLine(_voltaArticle.Id, quantity, VoltaNetUnitPrice(), 0m, _voltaArticle.VatRateId);
        var header = new PosDocumentHeader { PaymentToken = VoltaPaymentToken, ParentDocumentId = originId };

        VoltaConfirm.IsEnabled = false;
        try
        {
            var result = await AppComposition.Services.GetRequiredService<IPosDocumentService>()
                .IssueDocumentAsync("TRV", _voltaCustomer.Id, [line], header);
            if (result.Succeeded == false)
            {
                VoltaNotice.Text = result.Error ?? "Não foi possível emitir o talão de reembolso de depósito.";
                return;
            }

            DocumentListingRefresh.NotifyChanged(this);
            VoltaOverlay.IsVisible = false;
            var printError = await FrontOfficePrinting.PrintInvoiceAsync(result.DocumentId);
            var message = printError is null
                ? $"Documento {result.Number} emitido."
                : $"Documento {result.Number} emitido.{Environment.NewLine}Não foi possível imprimir: {printError}";
            ShowQuestion(TicketPrompt.Notice, VoltaTitleBase, message, question: false, confirmText: "Ok", showCancel: false);
        }
        catch (Exception exception)
        {
            VoltaNotice.Text = exception.Message;
        }
        finally
        {
            VoltaConfirm.IsEnabled = true;
        }
    }

    private void OnChangeTableClick(object? sender, RoutedEventArgs e) => RequestChangeTable();

    private void OnMoveLineClick(object? sender, RoutedEventArgs e) => RequestMoveLine();

    private async void OnTablesReserveClick(object? sender, RoutedEventArgs e)
    {
        var services = AppComposition.Services;
        var table = _tableSlots.FirstOrDefault(item => item.Id.ToString() == _pickedTableKey);
        if (services is null || table is null)
        {
            return;
        }

        if (table.State is not (PosTableState.Free or PosTableState.Reserved))
        {
            ShowQuestion(
                TicketPrompt.Notice,
                TablesDialogTitle,
                "Só pode reservar uma mesa livre ou libertar uma mesa reservada.",
                question: false,
                confirmText: "Ok",
                showCancel: false);
            return;
        }

        var orderService = services.GetRequiredService<IPosOrderService>();
        PosDocumentResult result;
        try
        {
            // 1.4 / GTK: free → reserve; reserved → release. Works on any selected table, including current.
            result = table.State == PosTableState.Free
                ? await orderService.ReserveTableAsync(table.Id)
                : await orderService.FreeTableAsync(table.Id);
            if (result.Succeeded)
            {
                var tablesTask = orderService.ListTablesAsync();
                var totalTask = orderService.SumFinalizedOpenOrdersAsync();
                await Task.WhenAll(tablesTask, totalTask);
                _tableSlots = (await tablesTask).ToList();
                _tablesOrdersTotal = await totalTask;
            }
        }
        catch (Exception exception)
        {
            result = PosDocumentResult.Fail(exception.Message);
        }

        RenderTables();
        if (result.Succeeded == false)
        {
            ShowQuestion(TicketPrompt.Notice, TablesDialogTitle, result.Error ?? "Não foi possível alterar a reserva.", question: false, confirmText: "Ok", showCancel: false);
        }
    }

    private void UpdateTablesActions()
    {
        var table = _tableSlots.FirstOrDefault(item => item.Id.ToString() == _pickedTableKey);
        var canReserveOrFree = table is not null
            && table.State is PosTableState.Free or PosTableState.Reserved;
        TablesReserveButton.IsEnabled = canReserveOrFree;
        if (TablesReserveText is not null)
        {
            TablesReserveText.Text = table?.State == PosTableState.Reserved ? "Libertar" : "Reservar";
        }

        TablesOkButton.IsEnabled = table is not null && table.State != PosTableState.Reserved;
    }

    private async Task ApplyChangeTableAsync(PosTableSlot table)
    {
        if (_openOrderId is not Guid orderId)
        {
            return;
        }

        if (table.State != PosTableState.Free)
        {
            ShowQuestion(TicketPrompt.Notice, "Mudar mesa", "Escolha uma mesa livre.", question: false, confirmText: "Ok", showCancel: false);
            return;
        }

        var services = AppComposition.Services;
        if (services is null)
        {
            return;
        }

        var result = await services.GetRequiredService<IPosOrderService>().ChangeTableAsync(orderId, table.Id);
        if (result.Succeeded == false)
        {
            ShowQuestion(TicketPrompt.Notice, "Mudar mesa", result.Error ?? "Não foi possível mudar a ordem de mesa.", question: false, confirmText: "Ok", showCancel: false);
            return;
        }

        ListOverlay.IsVisible = false;
        RestoreListChrome();
        _tablePurpose = TablePurpose.Browse;
        await SetCurrentTableAsync(table);
    }

    private async Task ApplyMoveLineAsync(PosTableSlot table)
    {
        if (_openOrderId is not Guid orderId || _moveLine is not PosTicketLine line)
        {
            ShowQuestion(TicketPrompt.Notice, "Mover linha", UsesRetailOrderVocabulary() ? "Selecione a linha da ordem." : "Selecione a linha do pedido.", question: false, confirmText: "Ok", showCancel: false);
            return;
        }

        if (table.Id == _currentTable?.Id)
        {
            ShowQuestion(TicketPrompt.Notice, "Mover linha", "Escolha outra mesa.", question: false, confirmText: "Ok", showCancel: false);
            return;
        }

        if (table.State == PosTableState.Reserved)
        {
            ShowQuestion(TicketPrompt.Notice, "Mover linha", "Mesa reservada.", question: false, confirmText: "Ok", showCancel: false);
            return;
        }

        var services = AppComposition.Services;
        if (services is null)
        {
            return;
        }

        var result = await services.GetRequiredService<IPosOrderService>().MoveLineAsync(orderId, table.Id, line.ArticleId, line.OrderNetUnitPrice);
        if (result.Succeeded == false)
        {
            ShowQuestion(TicketPrompt.Notice, "Mover linha", result.Error ?? "Não foi possível mover a linha.", question: false, confirmText: "Ok", showCancel: false);
            return;
        }

        ListOverlay.IsVisible = false;
        RestoreListChrome();
        _tablePurpose = TablePurpose.Browse;
        _moveLine = null;
        await ReloadCurrentTableAsync();
    }

    private async void OnTablesOkClick(object? sender, RoutedEventArgs e)
    {
        if (_pickedTableKey is null)
        {
            ShowQuestion(TicketPrompt.Notice, TablesDialogTitle, "Selecione uma mesa.", question: false, confirmText: "Ok", showCancel: false);
            return;
        }

        var table = _tableSlots.First(item => item.Id.ToString() == _pickedTableKey);
        if (table.State == PosTableState.Reserved)
        {
            ShowQuestion(TicketPrompt.Notice, TablesDialogTitle, "Mesa reservada.", question: false, confirmText: "Ok", showCancel: false);
            return;
        }

        if (_ticket.HasLines && table.Id != _currentTable?.Id)
        {
            ShowQuestion(TicketPrompt.Notice, "Aviso", "Finalize ou cancele o pedido atual antes de mudar de mesa.", question: false, confirmText: "Ok", showCancel: false);
            return;
        }

        if (_tablePurpose == TablePurpose.ChangeOrder)
        {
            await ApplyChangeTableAsync(table);
            return;
        }

        if (_tablePurpose == TablePurpose.MoveLine)
        {
            await ApplyMoveLineAsync(table);
            return;
        }

        ListOverlay.IsVisible = false;
        RestoreListChrome();
        if (table.Id != _currentTable?.Id || _ticket.HasLines == false)
        {
            await SetCurrentTableAsync(table);
        }
    }

    private void ShowDocuments()
    {
        if (RequireAccess(_access.AllowsDocuments, "Não tem permissão para ver documentos.") == false)
        {
            return;
        }

        DocumentsMenuOverlay.IsVisible = true;
        FitHostedOverlays();
    }

    private void OnDocumentsMenuCloseClick(object? sender, RoutedEventArgs e)
    {
        DocumentsMenuOverlay.IsVisible = false;
    }

    private async void OnDocumentsMenuClick(object? sender, RoutedEventArgs e)
    {
        DocumentsMenuOverlay.IsVisible = false;
        var choice = (sender as Button)?.Tag as string;
        switch (choice)
        {
            case "documents":
                await ShowDocumentsListingAsync();
                return;
            case "receipts-emission":
                await ShowReceiptEmissionAsync();
                return;
            case "receipts":
                await ShowEntityListingAsync("Recibos");
                return;
            case "current-account":
                await ShowEntityListingAsync("Conta corrente");
                return;
            case "sessions":
                await ShowEntityListingAsync("Sessões de Trabalho");
                return;
            case "stock":
                await ShowStockOverlayAsync();
                return;
            default:
                ShowInDevelopment();
                return;
        }
    }

    private void ShowList(string title, IReadOnlyList<(string Key, string Text)> items, string emptyText)
    {
        RestoreListChrome();
        ListTitle.Text = title;
        if (title == "Ordens")
        {
            ListTitleIcon.IsVisible = true;
            ListTitleIcon.Source = LoadBitmap("avares://LogicPOS.App/Assets/Images/Dialogs/icon_window_orders.png");
        }

        ListHost.Children.Clear();
        if (items.Count == 0)
        {
            ListHost.Children.Add(new TextBlock { Classes = { "pos_list_empty" }, Text = emptyText });
        }

        foreach (var item in items)
        {
            var key = item.Key;
            var button = new Button
            {
                Classes = { "pos_list_item" },
                Content = item.Text
            };
            if (title == "Ordens")
            {
                button.Click += async (_, _) => await OpenOrderAsync(key);
            }
            else if (title == "Utilizadores")
            {
                button.Click += (_, _) => BeginUserPin(key, item.Text);
            }

            ListHost.Children.Add(button);
        }

        ListOverlay.IsVisible = true;
    }

    private void ShowTiles(string title, IReadOnlyList<(string Key, string Text, bool Marked)> items, Func<string, Task> onClick)
    {
        RestoreListChrome();
        ListTitle.Text = title;
        ListTitleIcon.IsVisible = true;
        ListTitleIcon.Source = LoadBitmap("avares://LogicPOS.App/Assets/Images/Dialogs/icon_window_tables.png");
        ListDismissText.Text = "Fechar";
        ListHost.Children.Clear();
        if (items.Count == 0)
        {
            ListHost.Children.Add(new TextBlock { Classes = { "pos_list_empty" }, Text = "Não existem registos." });
            ListOverlay.IsVisible = true;
            return;
        }

        var wrap = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var item in items)
        {
            var key = item.Key;
            var button = new Button { Classes = { "login_user" } };
            if (item.Marked)
            {
                button.Classes.Add("selected");
            }

            var panel = new StackPanel
            {
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                Spacing = 2
            };
            panel.Children.Add(new Image
            {
                Classes = { "login_user_icon" },
                Source = LoadBitmap(title == "Mesas"
                    ? "avares://LogicPOS.App/Assets/Images/BackOffice/icon_other_tables.png"
                    : "avares://LogicPOS.App/Assets/Images/icon_user_default.png")
            });
            panel.Children.Add(new TextBlock
            {
                Classes = { "login_user_name" },
                Text = item.Text
            });
            button.Content = panel;
            button.Click += async (_, _) => await onClick(key);
            wrap.Children.Add(button);
        }

        ListHost.Children.Add(wrap);
        ListOverlay.IsVisible = true;
    }

    private async Task OpenOrderAsync(string key)
    {
        if (Guid.TryParse(key, out var orderId) == false)
        {
            return;
        }

        if (_ticket.HasLines)
        {
            ListOverlay.IsVisible = false;
            ShowQuestion(TicketPrompt.Notice, "Aviso", $"Finalize ou cancele o pedido atual antes de abrir {(UsesRetailOrderVocabulary() ? "uma ordem" : "uma mesa")}.", question: false, confirmText: "Ok", showCancel: false);
            return;
        }

        var services = AppComposition.Services;
        if (services is null)
        {
            return;
        }

        ListOverlay.IsVisible = false;
        RestoreListChrome();
        var tables = await services.GetRequiredService<IPosOrderService>().ListTablesAsync();
        var table = tables.FirstOrDefault(item => item.OrderId == orderId)
            ?? new PosTableSlot(_currentTable?.Id ?? Guid.Empty, _currentTable?.Name ?? string.Empty, PosTableState.Open, orderId, _currentTable?.PlaceId ?? Guid.Empty, _currentTable?.PlaceName ?? string.Empty);
        await SetCurrentTableAsync(table);
    }

    private void OnListDismissClick(object? sender, RoutedEventArgs e)
    {
        ListOverlay.IsVisible = false;
    }

    private void RequestDeleteTicket()
    {
        if (RequireAccess(_access.AllowsDeleteTicket, "Não tem permissão para eliminar linhas.") == false)
        {
            return;
        }

        if (SelectedOrderLine is { } orderLine)
        {
            _prompt = TicketPrompt.DeleteOrderLine;
            TicketBarcode.Text = string.Empty;
            TicketBarcode.Watermark = $"Motivo para remover \"{orderLine.Designation}\"";
            ShowDialogChrome(
                "Remover linha",
                question: true,
                confirmText: "Remover",
                showCancel: true,
                cancelText: "Cancelar");
            TicketQuestionBody.IsVisible = false;
            TicketKeypad.IsVisible = false;
            PricePad.IsVisible = false;
            TicketBarcode.IsVisible = true;
            TicketBarcode.Focus();
            return;
        }

        if (_ticket.HasLines == false)
        {
            return;
        }

        if (UsesLinesScreen)
        {
            RequestDeleteNewLine();
            return;
        }

        ShowQuestion(
            TicketPrompt.Delete,
            "Aviso",
            "Tem a certeza que deseja cancelar o pedido atual?",
            question: true,
            confirmText: "Sim",
            showCancel: true);
    }

    private void RequestQuantity()
    {
        var line = _orderListMode ? SelectedOrderLine : _ticket.Selected;
        if (line is null)
        {
            return;
        }

        ShowKeypad(TicketPrompt.Quantity, "Quantidade", line.Quantity);
    }

    private void RequestWeight()
    {
        var line = _orderListMode ? SelectedOrderLine : _ticket.Selected;
        if (line is null)
        {
            return;
        }

        ShowKeypad(TicketPrompt.Weight, "Peso", line.Quantity);
    }

    private void RequestDiscount()
    {
        var line = _orderListMode ? SelectedOrderLine : _ticket.Selected;
        if (line is null)
        {
            return;
        }

        ShowKeypad(TicketPrompt.Discount, "Desconto %", line.Discount);
    }

    private void OpenCashDrawer()
    {
        if (RequireAccess(_access.AllowsCashDrawer, "Não tem permissão para abrir a gaveta.") == false)
        {
            return;
        }

        var userId = AppComposition.Services?.GetService<IAuditingInformationService>()?.GetUserId();
        if (userId is not Guid id || id == Guid.Empty)
        {
            ShowQuestion(TicketPrompt.Notice, "Gaveta", "Não há utilizador autenticado.", question: false, confirmText: "Ok", showCancel: false);
            return;
        }

        _pendingUserId = id;
        ShowKeypad(TicketPrompt.OpenDrawer, "Gaveta", 0);
    }

    private async Task<string?> VerifyDrawerPinAsync()
    {
        if (_pendingUserId is not Guid userId)
        {
            return "Não há utilizador autenticado.";
        }

        var services = AppComposition.Services;
        if (services is null)
        {
            return "A aplicação não está pronta.";
        }

        var result = await services.GetRequiredService<ILoginService>().VerifyPinAsync(userId, _pinEntry?.Text ?? string.Empty);
        if (result.Succeeded)
        {
            return null;
        }

        if (_pinEntry is not null)
        {
            _pinEntry.Text = string.Empty;
        }

        return string.IsNullOrWhiteSpace(result.Message) ? "PIN inválido" : result.Message;
    }

    private void RequestPrice()
    {
        if (RequireAccess(_access.AllowsChangePrice, "Não tem permissão para alterar o preço.") == false)
        {
            return;
        }

        var line = _orderListMode ? SelectedOrderLine : _ticket.Selected;
        if (line is null)
        {
            return;
        }

        ShowKeypad(TicketPrompt.Price, "Preço", line.DisplayUnitPrice);
    }

    private void RequestCard()
    {
        _prompt = TicketPrompt.Card;
        TicketBarcode.Text = string.Empty;
        ShowDialogChrome("Cartão de Cliente", question: true, confirmText: "Ok", showCancel: true, cancelText: "Cancelar");
        TicketQuestionBody.IsVisible = false;
        TicketKeypad.IsVisible = false;
        TicketBarcode.IsVisible = true;
        TicketBarcode.Focus();
    }

    private async Task<(bool Found, string Text)> LookupCardAsync(string? card)
    {
        if (string.IsNullOrWhiteSpace(card))
        {
            return (false, "Indique o número do cartão.");
        }

        var services = AppComposition.Services;
        if (services is null)
        {
            return (false, "A aplicação não está pronta.");
        }

        var customer = await services.GetRequiredService<IPosCustomerService>().FindByCardAsync(card.Trim());
        if (customer is null)
        {
            return (false, "Cartão não encontrado.");
        }

        _saleCustomer = customer;
        RefreshLinesCustomer();
        return (true, customer.Name);
    }

    private async void ShowChangeUser()
    {
        var services = AppComposition.Services;
        if (services is null)
        {
            return;
        }

        var users = await services.GetRequiredService<ILoginService>().GetUsersAsync();
        ShowUserButtons(users.Select(user => (user.Id.ToString(), user.Name)).ToList(), key =>
        {
            var user = users.First(item => item.Id.ToString() == key);
            BeginUserPin(key, user.Name);
        });
    }

    private void ShowUserButtons(IReadOnlyList<(string Key, string Name)> users, Action<string> onClick)
    {
        RestoreListChrome();
        ListTitle.Text = "Mudar de utilizador";
        ListTitleIcon.IsVisible = true;
        ListTitleIcon.Source = LoadBitmap("avares://LogicPOS.App/Assets/Images/Pos/icon_pos_toolbar_show_change_user_dialog.png");
        ListDismissText.Text = "Cancelar";
        ListHost.Children.Clear();
        var wrap = new WrapPanel { Orientation = Orientation.Horizontal };
        foreach (var user in users)
        {
            var key = user.Key;
            var button = new Button
            {
                Classes = { "pos_list_item" },
                Content = user.Name,
                Width = 124,
                MinHeight = 72,
                Margin = new Avalonia.Thickness(6),
                HorizontalAlignment = HorizontalAlignment.Left,
                HorizontalContentAlignment = HorizontalAlignment.Center
            };
            button.Click += (_, _) => onClick(key);
            wrap.Children.Add(button);
        }

        ListHost.Children.Add(wrap);
        ListOverlay.IsVisible = true;
    }

    private void BeginUserPin(string key, string name)
    {
        if (Guid.TryParse(key, out var userId) == false)
        {
            return;
        }

        _pendingUserId = userId;
        _pendingUserName = name;
        ListOverlay.IsVisible = false;
        ShowKeypad(TicketPrompt.ChangeUser, name, 0);
    }

    private async Task<string?> ApplyUserPinAsync()
    {
        if (_pendingUserId is not Guid userId)
        {
            return "Selecione um utilizador.";
        }

        var pin = (_pinEntry?.Text ?? string.Empty).Trim();
        var services = AppComposition.Services;
        if (services is null)
        {
            return "A aplicação não está pronta.";
        }

        var result = await services.GetRequiredService<ILoginService>().SignInAsync(userId, pin);
        if (result.Succeeded == false)
        {
            if (_pinEntry is not null)
            {
                _pinEntry.Text = string.Empty;
            }

            return result.Message;
        }

        _userName = _pendingUserName;
        if (_terminalLabel is not null)
        {
            _terminalLabel.Text = SessionCaption.Format(_terminalName, _userName);
        }

        await ReloadAccessAsync();
        ApplyFrontOfficeRules();
        if (_backOffice is not null)
        {
            await _backOffice.ApplyMenuAccessAsync();
        }

        return null;
    }

    private void ShowSession()
    {
        if (RequireAccess(_access.AllowsSession, "Não tem permissão para a sessão de trabalho.") == false)
        {
            return;
        }

        SessionOverlay.IsVisible = true;
        SessionNotice.Text = string.Empty;
        SessionHome.IsVisible = true;
        SessionCash.IsVisible = false;
        SessionTitle.Text = "Sessão de Trabalho";
        SessionFrame.Width = 428;
        SessionFrame.Height = 165;
        _sessionAction = null;
        FitHostedOverlays();
    }

    private async void OnDaySessionClick(object? sender, RoutedEventArgs e)
    {
        if (_dayOpen)
        {
            if (RequireAccess(_access.AllowsDayClose, "Não tem permissão para fechar o dia.") == false)
            {
                return;
            }

            ShowQuestion(
                TicketPrompt.CloseDay,
                "Fecho do dia",
                "Confirma que deseja fechar o dia?",
                question: true,
                confirmText: "Sim",
                showCancel: true);
            return;
        }

        if (RequireAccess(_access.AllowsDayOpen, "Não tem permissão para abrir o dia.") == false)
        {
            return;
        }

        // Only open the day; then show cash drawer so user can choose opening amount
        var result = await RunSessionAsync("open-day", null);
        if (result.Succeeded)
        {
            OnShowCashDrawerClick(sender, e);
        }
        else
        {
            var message = result.Error ?? result.Message ?? string.Empty;
            if (string.IsNullOrWhiteSpace(message) == false)
            {
                ShowQuestion(TicketPrompt.Notice, "Sessão de Trabalho", message, question: false, confirmText: "Ok", showCancel: false);
            }
        }
    }

    private async Task ConfirmCloseDayAsync()
    {
        var result = await RunSessionAsync("close-day", null);
        string? printError = null;
        if (result.Succeeded)
        {
            SessionOverlay.IsVisible = false;
            printError = await PrintDayReportAsync();
        }

        var message = result.Error ?? result.Message ?? string.Empty;
        if (string.IsNullOrWhiteSpace(printError) == false)
        {
            message = string.IsNullOrWhiteSpace(message) ? printError : message + " " + printError;
        }

        if (string.IsNullOrWhiteSpace(message) == false)
        {
            ShowQuestion(TicketPrompt.Notice, "Sessão de Trabalho", message, question: false, confirmText: "Ok", showCancel: false);
        }
    }

    private async void OnShowCashDrawerClick(object? sender, RoutedEventArgs e)
    {
        if (RequireAccess(_access.AllowsSession, "Não tem permissão para a sessão de trabalho.") == false)
        {
            return;
        }

        _cashTotal = await LoadCashTotalAsync();

        SessionHome.IsVisible = false;
        SessionCash.IsVisible = true;
        SessionTitle.Text = $"Caixa :: Total em Caixa: {MoneyFormat.Format(_cashTotal)}";
        SessionFrame.Width = 680;
        SessionFrame.Height = 360;
        SessionAmount.IsVisible = true;
        SessionConfirm.IsVisible = true;
        SessionNotice.Text = string.Empty;
        FitHostedOverlays();

        // GTK: button enable state and initial selection depend on terminal session state
        if (_terminalOpen)
        {
            // Terminal open: can close, cash-in, cash-out. Cannot open again.
            SessionOpen.IsEnabled = false;
            SessionClose.IsEnabled = _access.AllowsTerminalClose;
            SessionIn.IsEnabled = _access.AllowsCashDrawer || _access.AllowsSession;
            SessionOut.IsEnabled = _access.AllowsCashDrawer || _access.AllowsSession;
            if (SessionClose.IsEnabled)
            {
                ActivateCashButton(SessionClose, "close-session");
            }
        }
        else
        {
            // Terminal closed: only open is available
            SessionOpen.IsEnabled = _access.AllowsTerminalOpen;
            SessionClose.IsEnabled = false;
            SessionIn.IsEnabled = false;
            SessionOut.IsEnabled = false;
            if (SessionOpen.IsEnabled)
            {
                ActivateCashButton(SessionOpen, "open-session");
            }
        }
    }

    /// <summary>
    /// Select a cash drawer button and configure fields to match GTK behaviour.
    /// Clears values when switching between buttons (GTK ActivateButton).
    /// </summary>
    private void ActivateCashButton(Button target, string action)
    {
        // Unmark all and mark the new selection
        foreach (var button in new[] { SessionOpen, SessionClose, SessionIn, SessionOut })
        {
            button.Classes.Remove("selected");
        }

        target.Classes.Add("selected");
        _sessionAction = action;
        SessionNotice.Text = string.Empty;

        var totalText = _cashTotal.ToString("0.00", CultureInfo.CurrentCulture);
        if (action == "open-session")
        {
            // Opening float: start from current drawer total, editable so the user can set the initial value.
            SessionAmount.Text = totalText;
            SessionAmount.IsReadOnly = false;
            SessionNote.Text = string.Empty;
            SessionDescLabel.Text = "Valor inicial";
            SessionAmount.Focus();
        }
        else if (action == "close-session")
        {
            // GTK: closing starts from the drawer total and lets the user adjust it
            SessionAmount.Text = totalText;
            SessionAmount.IsReadOnly = false;
            SessionNote.Text = string.Empty;
            SessionDescLabel.Text = "Descrição";
            SessionAmount.Focus();
        }
        else
        {
            // cash-in / cash-out: amount editable, description is required (GTK)
            SessionAmount.Text = string.Empty;
            SessionAmount.IsReadOnly = false;
            SessionNote.Text = string.Empty;
            SessionDescLabel.Text = "Descrição *";
            SessionAmount.Focus();
        }

        ValidateCashDialog();
    }

    /// <summary>
    /// Enable/disable Ok based on current field state, matching GTK ValidateDialog.
    /// </summary>
    private void ValidateCashDialog()
    {
        if (_sessionAction is null)
        {
            SessionConfirm.IsEnabled = false;
            return;
        }

        // Parse the amount
        var hasAmount = MoneyFormat.TryParse(SessionAmount.Text, out var amount) && amount >= 0;

        // Open allows zero, but the amount field must be filled.
        if (_sessionAction == "open-session")
        {
            SessionConfirm.IsEnabled = hasAmount;
            return;
        }

        if (_sessionAction == "close-session")
        {
            // Close needs a valid amount >= 0
            SessionConfirm.IsEnabled = hasAmount;
            return;
        }

        // cash-in / cash-out: amount > 0 and description required (GTK)
        var hasDesc = string.IsNullOrWhiteSpace(SessionNote.Text) == false;
        SessionConfirm.IsEnabled = hasAmount && amount > 0 && hasDesc;
    }

    private void OnOpenSessionClick(object? sender, RoutedEventArgs e)
    {
        ActivateCashButton(SessionOpen, "open-session");
    }

    private void OnCloseSessionClick(object? sender, RoutedEventArgs e)
    {
        ActivateCashButton(SessionClose, "close-session");
    }

    private void OnCashInClick(object? sender, RoutedEventArgs e)
    {
        ActivateCashButton(SessionIn, "cash-in");
    }

    private void OnCashOutClick(object? sender, RoutedEventArgs e)
    {
        ActivateCashButton(SessionOut, "cash-out");
    }

    private async void OnSessionAmountClick(object? sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_sessionAction))
        {
            SessionNotice.Text = "Selecione o movimento.";
            return;
        }

        var action = _sessionAction;
        var payload = action is "cash-in" or "cash-out"
            ? $"{SessionAmount.Text}|{SessionNote.Text}"
            : SessionAmount.Text;

        var result = await RunSessionAsync(action, payload);
        if (result.Succeeded)
        {
            SessionOverlay.IsVisible = false;
            var printError = await PrintSessionMovementAsync(action);
            if (string.IsNullOrWhiteSpace(printError) == false)
            {
                ShowQuestion(TicketPrompt.Notice, "Caixa", printError, question: false, confirmText: "Ok", showCancel: false);
            }

            if (action == "open-session")
            {
                ShowFirstSaleTipIfNeeded();
            }
        }
    }

    private async void OnSessionPrintClick(object? sender, RoutedEventArgs e)
    {
        var error = await PrintSessionReportAsync(preferDay: false);
        if (string.IsNullOrWhiteSpace(error) == false)
        {
            ShowQuestion(TicketPrompt.Notice, "Caixa", error, question: false, confirmText: "Ok", showCancel: false);
        }
    }

    private void OnSessionCloseClick(object? sender, RoutedEventArgs e) => SessionOverlay.IsVisible = false;

    private void OnSessionFieldChanged(object? sender, TextChangedEventArgs e)
    {
        ValidateCashDialog();
    }

    private async Task<decimal> LoadCashTotalAsync()
    {
        var services = AppComposition.Services;
        if (services is null)
        {
            return 0;
        }

        var result = await services.GetRequiredService<IBackOfficeListingService>().RunActionAsync("cash-total", null, null);
        if (result.Succeeded && MoneyFormat.TryParse(result.Message, out var amount))
        {
            return amount;
        }

        return 0;
    }

    private async Task<string?> PrintSessionMovementAsync(string action)
    {
        var drawerError = await FrontOfficePrinting.OpenDrawerAsync();
        if (action is "cash-in" or "cash-out")
        {
            MoneyFormat.TryParse(SessionAmount.Text, out var amount);
            var total = await LoadCashTotalAsync();
            var title = action == "cash-in" ? "Entrada de caixa" : "Saída de caixa";
            var printError = await FrontOfficePrinting.PrintCashMovementAsync(title, amount, SessionNote.Text, total);
            return printError ?? drawerError;
        }

        if (action is "open-session" or "close-session")
        {
            var printError = await PrintSessionReportAsync(preferDay: false);
            return printError ?? drawerError;
        }

        return drawerError;
    }

    private Task<string?> PrintDayReportAsync() => PrintSessionReportAsync(preferDay: true);

    private async Task<string?> PrintSessionReportAsync(bool preferDay)
    {
        var services = AppComposition.Services;
        if (services is null)
        {
            return "A aplicação não está pronta.";
        }

        var orders = services.GetRequiredService<IPosOrderService>();
        var report = preferDay
            ? await orders.GetDayCashReportAsync()
            : await orders.GetTerminalCashReportAsync() ?? await orders.GetDayCashReportAsync();
        if (report is null)
        {
            return "Não há movimento de caixa para imprimir.";
        }

        return await FrontOfficePrinting.PrintCashReportAsync(report);
    }

    private async Task<ListingSaveResult> RunSessionAsync(string action, string? amount)
    {
        var services = AppComposition.Services;
        if (services is null)
        {
            return ListingSaveResult.Fail("A aplicação não está pronta.");
        }

        var result = await services.GetRequiredService<IBackOfficeListingService>().RunActionAsync(action, null, amount);
        SessionNotice.Text = result.Error ?? result.Message ?? string.Empty;
        await RefreshWorkSessionAsync();
        return result;
    }

    private void RequestBarcode()
    {
        _prompt = TicketPrompt.Barcode;
        TicketBarcode.Text = string.Empty;
        ShowDialogChrome("Código Barras / Código Artigo", question: true, confirmText: "Ok", showCancel: true, cancelText: "Cancelar");
        TicketQuestionBody.IsVisible = false;
        TicketKeypad.IsVisible = false;
        TicketBarcode.IsVisible = true;
        TicketBarcode.Focus();
    }

    private async void RequestPayments() => await RequestPaymentsAsync();

    private async Task RequestPaymentsAsync()
    {
        if (RequireAccess(_access.AllowsPayments, "Não tem permissão para pagamentos.") == false)
        {
            return;
        }

        if (_ticket.HasLines == false && _orderLines.Count == 0)
        {
            return;
        }

        var issueOnly = UsesLinesWindow && _billDocumentType is { } picked && PosDocumentRules.IsPaidOnIssue(picked) == false
            ? _billDocumentTypes.FirstOrDefault(item => item.Acronym == picked)
            : null;
        if (issueOnly is not null && PosDocumentRules.InvoicesTheBill(issueOnly.Acronym) == false)
        {
            // Not a sale: the bill stays as it is, and nothing goes to the kitchen
            if (PosDocumentRules.IsWayBill(issueOnly.Acronym))
            {
                await IssueBillGuideAsync(issueOnly);
                return;
            }

            if (await ShowPaymentDialogAsync(new PaymentWindow(_orderLines.Concat(_ticket.Lines).ToList(), _saleCustomer, issueOnly: issueOnly)))
            {
                _billDocumentType = null;
                RefreshLinesDesk();
            }

            FocusLinesEntry();
            return;
        }

        // GTK: an open ticket is finished into the table order before paying the order
        if (_ticket.HasLines && await SaveBeforePaymentAsync() == false)
        {
            return;
        }

        if (_orderLines.Count == 0)
        {
            return;
        }

        var payment = new PaymentWindow(_orderLines.ToList(), _saleCustomer, issueOnly: issueOnly);
        if (UsesLinesWindow && issueOnly is null)
        {
            payment.UseDocumentType(_billDocumentType);
        }

        var paid = await ShowPaymentDialogAsync(payment);
        if (paid == false)
        {
            FocusLinesEntry();
            return;
        }

        _billDocumentType = null;
        if (payment.SavedDraft)
        {
            RefreshLinesDesk();
            AskToCloseBill("Quer fechar a conta? Acabe depois a fatura a partir do rascunho.");
            return;
        }

        if (payment.PartialPayment)
        {
            if (_openOrderId is Guid partialOrderId)
            {
                var orders = AppComposition.Services?.GetService<IPosOrderService>();
                if (orders is not null)
                {
                    foreach (var paidLine in payment.PaidLines)
                    {
                        if (paidLine.Index < 0 || paidLine.Index >= _orderLines.Count)
                        {
                            continue;
                        }

                        var line = _orderLines[paidLine.Index];
                        var reduced = await orders.ReduceLineAsync(partialOrderId, line.ArticleId, line.OrderNetUnitPrice, paidLine.Quantity, line.OrderLineId);
                        if (reduced.Succeeded == false)
                        {
                            await ReloadCurrentTableAsync();
                            ShowQuestion(TicketPrompt.Notice, "Pagamento", reduced.Error ?? "Não foi possível reduzir a ordem.", question: false, confirmText: "Ok", showCancel: false);
                            return;
                        }
                    }

                    await ReloadCurrentTableAsync();
                    if (_orderLines.Count == 0)
                    {
                        try
                        {
                            await orders.CloseAsync(partialOrderId);
                        }
                        catch (Exception exception)
                        {
                            ShowQuestion(TicketPrompt.Notice, "Ordens", $"O pagamento foi registado, mas não foi possível fechar a ordem: {exception.Message}", question: false, confirmText: "Ok", showCancel: false);
                        }

                        if (UsesLinesScreen)
                        {
                            _saleCustomer = null;
                        }

                        await ReloadCurrentTableAsync();
                    }

                    return;
                }
            }

            foreach (var paidLine in payment.PaidLines.OrderByDescending(item => item.Index))
            {
                if (paidLine.Index < 0 || paidLine.Index >= _orderLines.Count)
                {
                    continue;
                }

                var line = _orderLines[paidLine.Index];
                if (paidLine.Quantity >= line.Quantity)
                {
                    _orderLines.RemoveAt(paidLine.Index);
                }
                else
                {
                    line.Quantity -= paidLine.Quantity;
                }
            }

            RefreshTicket();
            return;
        }

        if (_openOrderId is Guid orderId)
        {
            var orderService = AppComposition.Services?.GetService<IPosOrderService>();
            if (orderService is not null)
            {
                try
                {
                    await orderService.CloseAsync(orderId);
                }
                catch (Exception exception)
                {
                    _saleCustomer = null;
                    await ReloadCurrentTableAsync();
                    ShowQuestion(TicketPrompt.Notice, "Ordens", $"O pagamento foi registado, mas não foi possível fechar a ordem: {exception.Message}", question: false, confirmText: "Ok", showCancel: false);
                    return;
                }
            }
        }

        _saleCustomer = null;
        await ReloadCurrentTableAsync();
    }

    private void ShowInDevelopment()
    {
        ShowQuestion(
            TicketPrompt.Notice,
            "Desenvolvimento",
            "Esta funcionalidade está em Desenvolvimento",
            question: false,
            confirmText: "Ok",
            showCancel: false);
    }

    private void ShowQuestion(TicketPrompt prompt, string title, string message, bool question, string confirmText, bool showCancel)
    {
        _prompt = prompt;
        ShowDialogChrome(title, question, confirmText, showCancel);
        TicketDialogMessage.Text = message;
        TicketQuestionBody.IsVisible = true;
        TicketKeypad.IsVisible = false;
        SplitPeopleButtons.IsVisible = false;
        PricePad.IsVisible = false;
        TicketFrame.Classes.Set("pos_ticket_money", false);
        TicketBarcode.IsVisible = false;
        HideDeleteReason();
    }

    private void ShowDeleteOrderQuestion(TicketPrompt prompt, string title, string message, string confirmText)
    {
        ShowQuestion(prompt, title, message, question: true, confirmText: confirmText, showCancel: true);
        TicketDeleteReason.Text = string.Empty;
        TicketDeleteReason.IsVisible = true;
        TicketDialogConfirm.IsEnabled = false;
        TicketDeleteReason.Focus();
    }

    private void HideDeleteReason()
    {
        TicketDeleteReason.IsVisible = false;
        TicketDeleteReason.Text = string.Empty;
        TicketDialogConfirm.IsEnabled = true;
    }

    private void OnTicketDeleteReasonChanged(object? sender, TextChangedEventArgs e)
    {
        if (_prompt is not (TicketPrompt.DeleteOpenOrder or TicketPrompt.DeleteOpenOrdersAll))
        {
            return;
        }

        TicketDialogConfirm.IsEnabled = string.IsNullOrWhiteSpace(TicketDeleteReason.Text) == false;
    }

    private bool TryReadDeleteReason(out string reason)
    {
        reason = (TicketDeleteReason.Text ?? string.Empty).Trim();
        if (reason.Length > 0)
        {
            return true;
        }

        TicketDialogMessage.Text = "Indique o motivo da eliminação.";
        TicketDialogConfirm.IsEnabled = false;
        TicketDeleteReason.Focus();
        return false;
    }

    private void ShowKeypad(TicketPrompt prompt, string title, decimal value)
    {
        _prompt = prompt;
        _replaceKeypad = true;
        _keypadValue!.Text = value.ToString("0.00", CultureInfo.CurrentCulture);
        ShowDialogChrome(title, question: true, confirmText: "Ok", showCancel: true, cancelText: "Cancelar");
        TicketQuestionBody.IsVisible = false;
        TicketBarcode.IsVisible = false;
        HideDeleteReason();
        TicketDialogCancelText.Text = "Cancelar";
        HidePinPad();

        if (prompt == TicketPrompt.Price)
        {
            _priceTyping = false;
            _priceMoney = 0;
            PriceEntry.Text = value > 0 ? value.ToString("0.00", CultureInfo.CurrentCulture) : string.Empty;
            TicketKeypad.IsVisible = false;
            PricePad.IsVisible = true;
            TicketFrame.Classes.Set("pos_ticket_money", true);
            TicketDialogCancelText.Text = "Cancelar";
            TicketDialogIcon.Source = LoadBitmap("avares://LogicPOS.App/Assets/Images/Pos/Payments/icon_window_payments.png");
            // ShowDialogChrome fitted before PricePad was visible — re-fit to the price layout.
            FitHostedOverlays();
            return;
        }

        PricePad.IsVisible = false;
        TicketFrame.Classes.Set("pos_ticket_money", false);
        TicketKeypad.IsVisible = true;
        if (prompt is TicketPrompt.ChangeUser or TicketPrompt.OpenDrawer)
        {
            ShowPinPad();
            if (prompt == TicketPrompt.OpenDrawer)
            {
                TicketDialogConfirmText.Text = "Ok";
            }

            FitHostedOverlays();
            return;
        }

        if (prompt == TicketPrompt.Split)
        {
            if (_keypadValue is not null)
            {
                _keypadValue.IsVisible = false;
            }

            if (_quantityPad is not null)
            {
                _quantityPad.IsVisible = false;
            }

            SetSplitPeople(2);
            FitHostedOverlays();
            return;
        }

        if (_keypadValue is not null)
        {
            _keypadValue.IsVisible = true;
        }

        if (_quantityPad is not null)
        {
            _quantityPad.IsVisible = true;
        }

        SplitPeopleButtons.IsVisible = false;
        if (_splitHost is not null)
        {
            _splitHost.IsVisible = false;
        }

        TicketDialogIcon.Source = LoadBitmap("avares://LogicPOS.App/Assets/Images/Pos/icon_pos_ticketpad_change_quantity.png");
        FitHostedOverlays();
    }

    private void ShowPinPad()
    {
        if (_keypadValue is not null)
        {
            _keypadValue.IsVisible = false;
        }

        if (_quantityPad is not null)
        {
            _quantityPad.IsVisible = false;
        }

        if (_splitHost is not null)
        {
            _splitHost.IsVisible = false;
        }

        SplitPeopleButtons.IsVisible = false;
        if (_pinEntry is not null)
        {
            _pinEntry.Text = string.Empty;
            _pinEntry.IsVisible = true;
        }

        if (_pinPad is not null)
        {
            _pinPad.IsVisible = true;
        }

        TicketDialogCancelText.Text = "Cancelar";
        TicketDialogConfirmText.Text = "Entrar";
    }

    private void HidePinPad()
    {
        if (_pinEntry is not null)
        {
            _pinEntry.Text = string.Empty;
            _pinEntry.IsVisible = false;
        }

        if (_pinPad is not null)
        {
            _pinPad.IsVisible = false;
        }
    }

    private void ShowDialogChrome(string title, bool question, string confirmText, bool showCancel, string cancelText = "Não")
    {
        TicketDialogTitle.Text = title;
        TicketDialogConfirmText.Text = confirmText;
        TicketDialogCancelText.Text = cancelText;
        TicketDialogCancel.IsVisible = showCancel;
        var icon = question ? "question" : "info";
        TicketDialogIcon.Source = LoadBitmap($"avares://LogicPOS.App/Assets/Images/Dialogs/icon_pos_dialog_{icon}_window.png");
        TicketDialogSymbol.Source = LoadBitmap($"avares://LogicPOS.App/Assets/Images/Dialogs/icon_pos_dialog_{icon}.png");
        TicketDialogConfirmIcon.Source = LoadBitmap(showCancel
            ? "avares://LogicPOS.App/Assets/Images/Dialogs/icon_pos_dialog_action_yes.png"
            : "avares://LogicPOS.App/Assets/Images/Dialogs/icon_pos_dialog_action_ok.png");
        TicketDialogActions.IsVisible = true;
        TicketOverlay.IsVisible = true;
        // Block pointer and accidental activation of the POS pad under the modal.
        Surface.IsHitTestVisible = false;
        FloatingToolbarHost.IsHitTestVisible = false;

        // Destructive Sim/Não: Não is default + cancel so Enter/Escape never confirm by mistake.
        // Ok-only notices and Ok/Cancel keypads keep confirm as the default action.
        var cancelIsSafeDefault = TicketDialogDefaults.PreferCancelAsDefault(showCancel, confirmText);
        TicketDialogCancel.IsDefault = cancelIsSafeDefault;
        TicketDialogCancel.IsCancel = showCancel;
        TicketDialogConfirm.IsDefault = cancelIsSafeDefault == false;
        TicketDialogConfirm.IsCancel = false;
        // Match chrome to the safe choice: Não filled primary, Sim outlined secondary.
        var cancelPrimary = TicketDialogDefaults.CancelUsesPrimaryStyle(showCancel, confirmText);
        TicketDialogCancel.Classes.Set("action_secondary", cancelPrimary == false);
        TicketDialogConfirm.Classes.Set("action_secondary", cancelPrimary);

        FitHostedOverlays();
        Dispatcher.UIThread.Post(FocusTicketDefaultButton, DispatcherPriority.Input);
    }

    private void FocusTicketDefaultButton()
    {
        if (TicketOverlay.IsVisible == false)
        {
            return;
        }

        // NavigationMethod.Tab shows the focus adorner (:focus-visible) so the default is visible.
        var target = TicketDialogCancel.IsDefault ? (IInputElement)TicketDialogCancel : TicketDialogConfirm;
        target.Focus(NavigationMethod.Tab);
    }

    private void OnTicketOverlayKeyDown(object? sender, KeyEventArgs e)
    {
        if (TicketOverlay.IsVisible == false)
        {
            return;
        }

        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            OnTicketDialogDismissClick(this, new RoutedEventArgs());
            return;
        }

        if (e.Key is Key.Tab or Key.Enter or Key.Space)
        {
            if (TicketOverlay.IsKeyboardFocusWithin == false)
            {
                e.Handled = true;
                FocusTicketDefaultButton();
            }
        }
    }

    private void BuildKeypad()
    {
        _keypadValue = new TextBlock { Classes = { "pos_qty_value" } };

        _splitNotice = new TextBlock
        {
            Classes = { "pos_ticket_cell" },
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Avalonia.Thickness(8, 0, 8, 2)
        };
        ListingNotice.BindToast(_splitNotice, this);
        _splitList = new StackPanel();
        _splitScroll = new ScrollViewer
        {
            MaxHeight = 68,
            Content = _splitList
        };
        var splitScroll = _splitScroll;
        var splitHeader = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("48,*,88"),
            Margin = new Avalonia.Thickness(0, 2, 0, 0)
        };
        splitHeader.Children.Add(new TextBlock { Text = "Nº", Classes = { "pos_ticket_cell" }, HorizontalAlignment = HorizontalAlignment.Center });
        var valueHeader = new TextBlock { Text = "Valor", Classes = { "pos_ticket_cell" }, HorizontalAlignment = HorizontalAlignment.Center };
        Grid.SetColumn(valueHeader, 1);
        splitHeader.Children.Add(valueHeader);
        _splitHost = new StackPanel { IsVisible = false, Width = 400 };
        _splitHost.Children.Add(splitHeader);
        _splitHost.Children.Add(splitScroll);
        _splitHost.Children.Add(_splitNotice);
        TicketKeypad.Children.Add(_splitHost);

        _quantityPad = new Grid
        {
            Classes = { "pos_qty_pad" },
            ColumnDefinitions = new ColumnDefinitions("*,*,*,*"),
            RowDefinitions = new RowDefinitions("Auto,*,*,*,*"),
            Width = 372,
            Height = 364,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        var pad = _quantityPad;

        var display = new Border { Classes = { "pos_qty_display" }, Child = _keypadValue };
        Grid.SetColumnSpan(display, 4);
        pad.Children.Add(display);

        AddQuantityDigit(pad, "7", 1, 0);
        AddQuantityDigit(pad, "8", 1, 1);
        AddQuantityDigit(pad, "9", 1, 2);
        AddQuantityDigit(pad, "4", 2, 0);
        AddQuantityDigit(pad, "5", 2, 1);
        AddQuantityDigit(pad, "6", 2, 2);
        AddQuantityDigit(pad, "1", 3, 0);
        AddQuantityDigit(pad, "2", 3, 1);
        AddQuantityDigit(pad, "3", 3, 2);
        AddQuantityDigit(pad, "0", 4, 0);
        Grid.SetColumnSpan(pad.Children[^1], 2);
        AddQuantityDigit(pad, ",", 4, 2);

        var backspace = new Button
        {
            Classes = { "pos_price_digit" },
            Content = new PathIcon { Classes = { "pos_qty_backspace" } }
        };
        backspace.Click += (_, _) => RemoveKeypadDigit();
        Grid.SetRow(backspace, 1);
        Grid.SetColumn(backspace, 3);
        Grid.SetRowSpan(backspace, 2);
        pad.Children.Add(backspace);

        var clear = new Button
        {
            Classes = { "pos_price_money", "pos_qty_clear" },
            Content = "CE"
        };
        clear.Click += (_, _) =>
        {
            if (_keypadValue is not null)
            {
                _keypadValue.Text = "0";
            }

            _replaceKeypad = true;
        };
        Grid.SetRow(clear, 3);
        Grid.SetColumn(clear, 3);
        Grid.SetRowSpan(clear, 2);
        pad.Children.Add(clear);
        TicketKeypad.Children.Add(pad);
        BuildPinPad();
    }

    private void BuildPinPad()
    {
        _pinEntry = new TextBox
        {
            Classes = { "pos_price_entry" },
            IsReadOnly = true,
            PasswordChar = '*',
            Watermark = "Introduza o PIN",
            HorizontalContentAlignment = HorizontalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            Margin = new Avalonia.Thickness(8, 4, 8, 8),
            IsVisible = false
        };
        TicketKeypad.Children.Add(_pinEntry);

        _pinPad = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,*,*"),
            RowDefinitions = new RowDefinitions("*,*,*,*"),
            Width = 280,
            Height = 280,
            HorizontalAlignment = HorizontalAlignment.Center,
            IsVisible = false
        };

        AddPinDigit(_pinPad, "7", 0, 0);
        AddPinDigit(_pinPad, "8", 0, 1);
        AddPinDigit(_pinPad, "9", 0, 2);
        AddPinDigit(_pinPad, "4", 1, 0);
        AddPinDigit(_pinPad, "5", 1, 1);
        AddPinDigit(_pinPad, "6", 1, 2);
        AddPinDigit(_pinPad, "1", 2, 0);
        AddPinDigit(_pinPad, "2", 2, 1);
        AddPinDigit(_pinPad, "3", 2, 2);

        var clear = new Button
        {
            Classes = { "pos_price_money", "pos_qty_clear" },
            Content = "CE"
        };
        clear.Click += (_, _) =>
        {
            if (_pinEntry is not null)
            {
                _pinEntry.Text = string.Empty;
            }
        };
        Grid.SetRow(clear, 3);
        Grid.SetColumn(clear, 0);
        _pinPad.Children.Add(clear);

        AddPinDigit(_pinPad, "0", 3, 1);
        TicketKeypad.Children.Add(_pinPad);
    }

    private void AddPinDigit(Grid pad, string caption, int row, int column)
    {
        var button = new Button
        {
            Classes = { "pos_price_money" },
            Content = caption
        };
        button.Click += (_, _) =>
        {
            if (_pinEntry is null || caption.Length != 1 || char.IsDigit(caption[0]) == false)
            {
                return;
            }

            _pinEntry.Text = (_pinEntry.Text ?? string.Empty) + caption;
        };
        Grid.SetRow(button, row);
        Grid.SetColumn(button, column);
        pad.Children.Add(button);
    }

    private void AddQuantityDigit(Grid keys, string caption, int row, int column)
    {
        var button = new Button
        {
            Classes = { "pos_price_digit" },
            Content = caption
        };
        button.Click += (_, _) => AppendKey(caption);
        Grid.SetRow(button, row);
        Grid.SetColumn(button, column);
        keys.Children.Add(button);
    }

    private void AppendKey(string caption)
    {
        if (_keypadValue is null)
        {
            return;
        }

        if (_replaceKeypad)
        {
            _keypadValue.Text = caption == "," ? "0," : caption;
            _replaceKeypad = false;
            return;
        }

        var current = _keypadValue.Text ?? string.Empty;
        if (caption == "," && current.Contains(','))
        {
            return;
        }

        _keypadValue.Text = current == "0" && caption != "," ? caption : current + caption;
    }

    private void RemoveKeypadDigit()
    {
        if (_keypadValue is null)
        {
            return;
        }

        var current = _keypadValue.Text ?? string.Empty;
        _keypadValue.Text = current.Length <= 1 ? "0" : current[..^1];
        _replaceKeypad = false;
    }

    private async void OnTicketDialogConfirmClick(object? sender, RoutedEventArgs e)
    {
        switch (_prompt)
        {
            case TicketPrompt.Delete:
                _ticket.Clear();
                _orderListMode = true;
                RefreshTicket();
                break;
            case TicketPrompt.DeleteNewLine:
                DeleteNewLine();
                break;
            case TicketPrompt.CloseBill:
                CloseTicketDialog();
                await CloseBillAsync();
                return;
            case TicketPrompt.DeleteOpenOrder:
                if (TryReadDeleteReason(out var deleteReason) == false)
                {
                    return;
                }

                CloseTicketDialog();
                if (_pendingDeleteOrderId is Guid orderId)
                {
                    _pendingDeleteOrderId = null;
                    await DeleteOpenOrderAsync(orderId, deleteReason).ConfigureAwait(true);
                }

                return;
            case TicketPrompt.DeleteOpenOrdersAll:
                if (TryReadDeleteReason(out var deleteAllReason) == false)
                {
                    return;
                }

                CloseTicketDialog();
                await ConfirmDeleteAllOpenOrdersAsync(deleteAllReason);
                return;
            case TicketPrompt.CloseDay:
                CloseTicketDialog();
                await ConfirmCloseDayAsync();
                return;
            case TicketPrompt.Logout:
                CloseTicketDialog();
                await ConfirmLogoutAsync();
                return;
            case TicketPrompt.DeleteOrderLine:
                if (SelectedOrderLine is { } removedLine)
                {
                    if (string.IsNullOrWhiteSpace(TicketBarcode.Text))
                    {
                        TicketBarcode.Focus();
                        return;
                    }

                    CloseTicketDialog();
                    await ChangeOrderLineAsync(removedLine, 0m, removedLine.NetUnitPrice);
                    return;
                }

                break;
            case TicketPrompt.Split:
                CloseTicketDialog();
                return;
            case TicketPrompt.Quantity:
            case TicketPrompt.Weight:
                if (PosLineEdit.TryRead(PosLineField.Quantity, _keypadValue?.Text, SelectedOrderLine is not null, out var quantity))
                {
                    CloseTicketDialog();
                    await ApplyLineEditAsync(SelectedOrderLine, PosLineField.Quantity, quantity);
                    return;
                }

                break;
            case TicketPrompt.Discount:
                if (PosLineEdit.TryRead(PosLineField.Discount, _keypadValue?.Text, SelectedOrderLine is not null, out var discount) == false)
                {
                    return;
                }

                CloseTicketDialog();
                await ApplyLineEditAsync(SelectedOrderLine, PosLineField.Discount, discount);
                return;
            case TicketPrompt.Price:
                if (PosLineEdit.TryRead(PosLineField.Price, PriceEntry.Text, SelectedOrderLine is not null, out var price) == false)
                {
                    return;
                }

                if (_pendingPriceArticle is { } pendingPriceArticle)
                {
                    _pendingPriceArticle = null;
                    CloseTicketDialog();
                    _orderListMode = false;
                    _ticket.Add(pendingPriceArticle, price);
                    RefreshTicket();
                    return;
                }

                CloseTicketDialog();
                await ApplyLineEditAsync(SelectedOrderLine, PosLineField.Price, price);
                return;
            case TicketPrompt.Barcode:
                if (TryAddArticleByCode(TicketBarcode.Text) == false)
                {
                    return;
                }

                break;
            case TicketPrompt.Card:
                var cardMessage = await LookupCardAsync(TicketBarcode.Text);
                CloseTicketDialog();
                ShowQuestion(TicketPrompt.Notice, cardMessage.Found ? "Cliente" : "Aviso", cardMessage.Text, question: false, confirmText: "Ok", showCancel: false);
                return;
            case TicketPrompt.ChangeUser:
                var userMessage = await ApplyUserPinAsync();
                CloseTicketDialog();
                if (userMessage is not null)
                {
                    ShowQuestion(TicketPrompt.Notice, "Aviso", userMessage, question: false, confirmText: "Ok", showCancel: false);
                }

                return;
            case TicketPrompt.OpenDrawer:
                var pinError = await VerifyDrawerPinAsync();
                if (pinError is not null)
                {
                    ShowQuestion(TicketPrompt.Notice, "Gaveta", pinError, question: false, confirmText: "Ok", showCancel: false);
                    return;
                }

                CloseTicketDialog();
                var drawerError = await FrontOfficePrinting.OpenDrawerAsync();
                if (string.IsNullOrWhiteSpace(drawerError) == false)
                {
                    ShowQuestion(TicketPrompt.Notice, "Gaveta", drawerError, question: false, confirmText: "Ok", showCancel: false);
                }

                return;
        }

        CloseTicketDialog();
    }

    private void OnTicketDialogDismissClick(object? sender, RoutedEventArgs e)
    {
        _pendingPriceArticle = null;
        CloseTicketDialog();
    }

    private void CloseTicketDialog()
    {
        _prompt = TicketPrompt.None;
        _pendingUserId = null;
        _pendingUserName = string.Empty;
        TicketOverlay.IsVisible = false;
        Surface.IsHitTestVisible = true;
        FloatingToolbarHost.IsHitTestVisible = true;
        TicketKeypad.IsVisible = false;
        SplitPeopleButtons.IsVisible = false;
        HidePinPad();
        if (_keypadValue is not null)
        {
            _keypadValue.IsVisible = true;
        }

        if (_quantityPad is not null)
        {
            _quantityPad.IsVisible = true;
        }

        if (_splitHost is not null)
        {
            _splitHost.IsVisible = false;
        }

        ClearSplitSeats();
        _splitPeople = 0;
        PricePad.IsVisible = false;
        TicketFrame.Classes.Set("pos_ticket_money", false);
        TicketBarcode.IsVisible = false;
        TicketBarcode.Watermark = null;
        HideDeleteReason();
        TicketQuestionBody.IsVisible = true;
        TicketDialogCancelText.Text = "Não";
        // Restore non-destructive chrome for the next open.
        TicketDialogCancel.Classes.Set("action_secondary", true);
        TicketDialogConfirm.Classes.Set("action_secondary", false);
        FitHostedOverlays();
    }

    private void OnPriceMoneyClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button button || button.Tag is not string tag)
        {
            return;
        }

        if (MoneyFormat.TryParse(tag, out var amount) == false)
        {
            return;
        }

        if (_priceTyping)
        {
            if (MoneyFormat.TryParse(PriceEntry.Text, out var typed))
            {
                _priceMoney = typed;
            }
            else
            {
                _priceMoney = 0;
            }

            _priceTyping = false;
        }
        else
        {
            _priceMoney = 0;
        }

        _priceMoney += amount;
        PriceEntry.Text = _priceMoney.ToString("0.00", CultureInfo.CurrentCulture);
    }

    private void OnPriceDigitClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button button)
        {
            return;
        }

        AppendPriceKey(button.Tag as string ?? button.Content as string ?? string.Empty);
    }

    private void AppendPriceKey(string caption)
    {
        if (_priceTyping == false)
        {
            PriceEntry.Text = caption == "," ? "0," : caption;
            _priceTyping = true;
            return;
        }

        var current = PriceEntry.Text ?? string.Empty;
        if (caption == "," && current.Contains(','))
        {
            return;
        }

        PriceEntry.Text = current.Length == 0 && caption != "," ? caption : current + caption;
    }

    private void OnPriceClearClick(object? sender, RoutedEventArgs e)
    {
        var current = PriceEntry.Text ?? string.Empty;
        PriceEntry.Text = current.Length <= 1 ? string.Empty : current[..^1];
        _priceTyping = true;
        _priceMoney = 0;
    }

    private bool TryAddArticleByCode(string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return false;
        }

        var article = _catalog.FindByCode(code);
        if (article is null)
        {
            ShowQuestion(TicketPrompt.Notice, "Aviso", "Artigo não encontrado", question: false, confirmText: "Ok", showCancel: false);
            return false;
        }

        AddArticle(article);
        return true;
    }

    private void RefreshTicket()
    {
        if (UsesLinesScreen)
        {
            RefreshLines();
            return;
        }

        if (_ticketRows is null || _ticketLines is null)
        {
            ApplyFrontOfficeRules();
            return;
        }

        _ticketRows.Children.Clear();
        if (_orderListMode)
        {
            _ticketLines.Classes.Add("order");
        }
        else
        {
            _ticketLines.Classes.Remove("order");
        }

        Border? selectedRow = null;
        var visibleLines = _orderListMode ? (IReadOnlyList<PosTicketLine>)_orderLines : _ticket.Lines;
        for (var index = 0; index < visibleLines.Count; index++)
        {
            var line = visibleLines[index];
            var rowIndex = index;
            var row = new Border { Classes = { "pos_ticket_row" } };
            if (index == (_orderListMode ? _orderSelectedIndex : _ticket.SelectedIndex))
            {
                row.Classes.Add("selected");
                selectedRow = row;
            }

            var columns = new Grid();
            columns.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(_layout.DesignationColumnWidth)));
            columns.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(_layout.PriceColumnWidth)));
            columns.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(_layout.QuantityColumnWidth)));
            columns.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(_layout.TotalColumnWidth)));
            AddTicketCell(columns, line.Designation, 0, false);
            AddTicketCell(columns, line.DisplayUnitPrice.ToString("0.00"), 1, true);
            AddTicketCell(columns, FormatQuantity(line.Quantity), 2, true);
            AddTicketCell(columns, line.Total.ToString("0.00"), 3, true);
            row.Child = columns;
            row.PointerPressed += (_, args) =>
            {
                if (_orderListMode)
                {
                    _orderSelectedIndex = rowIndex;
                }
                else
                {
                    _ticket.Select(rowIndex);
                }

                RefreshTicket();
                args.Handled = true;
            };

            _ticketRows.Children.Add(row);
        }

        var orderTotal = OrderBill();
        if (_ticketTotal is not null)
        {
            _ticketTotal.Text = MoneyFormat.Format(_orderListMode ? orderTotal : _ticket.Total);
        }

        if (_amountDue is not null)
        {
            var ticketCount = _orderTicketCount + (_ticket.HasLines ? 1 : 0);
            var due = MoneyFormat.Format(new PosBill(_orderLines, _ticket).Total);
            var pedidos = ticketCount == 1 ? "1 pedido" : $"{ticketCount} pedidos";
            _amountDue.Text = $"{due} ({pedidos})";
        }

        selectedRow?.BringIntoView();
        ApplyFrontOfficeRules();
        var shown = _orderListMode
            ? (_orderSelectedIndex >= 0 && _orderSelectedIndex < _orderLines.Count ? _orderLines[_orderSelectedIndex] : null)
            : _ticket.Selected;
        var shownTotal = _orderListMode ? orderTotal : _ticket.Total;
        CustomerDisplay.Show(shown, shownTotal, shown is null);
    }

    private void AddTicketCell(Grid grid, string text, int column, bool right)
    {
        var block = new TextBlock
        {
            Classes = { right ? "pos_ticket_cell_right" : "pos_ticket_cell" },
            Text = text,
            FontSize = _layout.TicketFontSize
        };
        Grid.SetColumn(block, column);
        grid.Children.Add(block);
    }
}
