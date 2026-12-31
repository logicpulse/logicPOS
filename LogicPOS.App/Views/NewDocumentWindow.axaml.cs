using System.Collections.Concurrent;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using LogicPOS.App;
using LogicPOS.Core;
using LogicPOS.Application.Features.System;
using LogicPOS.Core.BackOffice;
using LogicPOS.Core.Finance.Postal;
using LogicPOS.Core.Fiscal;
using LogicPOS.Core.FrontOffice;
using LogicPOS.Domain.Entities.Finance.Calculations;
using Microsoft.Extensions.DependencyInjection;

namespace LogicPOS.App.Views;

public partial class NewDocumentWindow : UserControl
{
    private const double DocumentMinWidth = 1100;
    private const double DocumentMinHeight = 520;
    private const double DocumentDefaultWidth = 1280;
    private const double DocumentDefaultHeight = 820;

    // Último tamanho/posição entre aberturas (mesma sessão da app).
    private static double _savedLeft;
    private static double _savedTop;
    private static double _savedWidth;
    private static double _savedHeight;
    private static bool _hasSavedShell;

    private UiViewport _viewport;
    private bool _portrait;
    private bool _draggingDocument;
    private bool _resizingDocument;
    private bool _documentPlaced;
    private string? _resizeEdge;
    private Point _dragStart;
    private double _shellLeft;
    private double _shellTop;
    private double _shellWidth;
    private double _shellHeight;
    private double _resizeStartLeft;
    private double _resizeStartTop;
    private double _resizeStartWidth;
    private double _resizeStartHeight;
    private readonly List<PosDocumentTypeOption> _types = new();
    private readonly List<NewDocumentLine> _lines = new();
    private readonly List<CatalogChoice> _catalog = new();
    private readonly List<CatalogChoice> _matches = new();
    private readonly List<StockSerialChoice> _serialMatches = new();
    private int _articleSearch;
    private readonly List<PosCustomer> _customerMatches = new();
    private int _customerSearch;
    private CompanyFiscalMarkState _companyMarks = CompanyFiscalMarkState.None;
    private int _serialSearch;
    private PosCatalog _posCatalog = PosCatalog.Empty;
    private Guid? _padFamilyId;
    private Guid? _padSubfamilyId;
    private readonly List<PosLookupItem> _conditions = new();
    private readonly List<PosLookupItem> _paymentMethods = new();
    private readonly List<PaymentMethodEntry> _paymentEntries = new();
    private readonly List<PosLookupItem> _currencies = new();
    private readonly List<PosLookupItem> _documents = new();
    private readonly List<PosVatOption> _vatRates = new();
    private readonly List<PosLookupItem> _vatExemptions = new();
    private CancellationTokenSource? _sourceSearchDelay;
    private string _loadedSourceSearch = string.Empty;
    private TaskCompletionSource<bool>? _closed;
    private bool _filling;
    private int _customerLock;
    private bool _editorOpen;
    private NewDocumentLine? _editing;
    private LineSnapshot? _editSnapshot;
    private CancellationTokenSource? _editImageLoad;
    private readonly ArticleThumbs _thumbs = new();

    public string? CreatedPdfPath { get; private set; }

    public string? CreatedPdfTitle { get; private set; }

    public Guid? CreatedDocumentId { get; private set; }

    /// <summary>Null when the window closed without issuing, or kept a draft.</summary>
    public string? CreatedDocumentType { get; private set; }

    public event Func<string, string?, Guid?, Task>? PreviewRequested;

    private Guid? _previewDraftId;
    private Guid? _seedDraftId;
    private Guid? _copyFromDocumentId;
    private Guid? _originFromDocumentId;
    private string? _originTargetType;
    private IReadOnlyList<PosTicketLine>? _billLines;
    private PosCustomer? _billCustomer;
    private Guid? _customerId;
    private bool _customerIsFinal;
    private PosCustomer? _customer;
    private PosCompanyAddress _company = new();
    private Guid? _editorCustomerId;
    private readonly List<LookupOption> _customerTypes = new();
    private readonly List<LookupOption> _priceTypes = new();
    private readonly List<LookupOption> _countries = new();
    private bool _vatBusy;
    private bool? _vatAutocomplete;

    private ListingLoad _load = null!;

    public NewDocumentWindow()
    {
        InitializeComponent();
        CultureDatePicker.Apply(ToDate);
        CultureDatePicker.Apply(FromDate);
        EnglishUi.Apply(this);
        InstallLineImageColumn();
        VatCorrections.Changed += RefreshTotal;
        CustomerSuggest.PlacementTarget = CustomerName;
        ArticleSuggest.PropertyChanged += (_, args) =>
        {
            if (args.Property == IsVisibleProperty)
            {
                RefreshLinesEmpty();
            }
        };
        if (EditorZip.Parent is Control zipParent && zipParent.Parent is Panel zipHost)
        {
            PostalZipSuggest.Attach(EditorZip, zipHost, SearchEditorPostalAsync, ApplyEditorPostal);
        }

        if (EditorAddress.Parent is Panel addressHost)
        {
            PostalZipSuggest.Attach(EditorAddress, addressHost, SearchEditorPostalAsync, ApplyEditorPostal);
        }

        if (EditorLocality.Parent is Panel localityHost)
        {
            PostalZipSuggest.Attach(EditorLocality, localityHost, SearchEditorPostalAsync, ApplyEditorPostal);
        }

        if (EditorCity.Parent is Panel cityHost)
        {
            PostalZipSuggest.Attach(EditorCity, cityHost, SearchEditorPostalAsync, ApplyEditorPostal);
        }

        AttachCompanyPostal(FromPostal, FromAddress, FromCity, FromRegion);
        AttachCompanyPostal(ToPostal, ToAddress, ToCity, ToRegion);
        TouchFields.Attach(this);
        Busy.UseTransparentScrim();
        _load = new ListingLoad(Busy);
        ListingNotice.BindToast(SerialNotice, this);
        ListingNotice.BindToast(EditorError, this);
        ListingNotice.BindToast(NewArticleError, this);
        ListingNotice.BindToast(TransportDateError, this);
        AttachedToVisualTree += (_, _) =>
        {
            RelayoutForViewport();
            LayoutUpdated += OnNewDocLayoutUpdated;
        };
        DetachedFromVisualTree += (_, _) => LayoutUpdated -= OnNewDocLayoutUpdated;
    }

    /// <param name="billLines">Lines of the sale on screen, to issue <paramref name="originTargetType"/> from them.</param>
    public Task<bool> ShowAsync(
        Guid? draftId = null,
        Guid? copyFromDocumentId = null,
        Guid? originFromDocumentId = null,
        string? originTargetType = null,
        IReadOnlyList<PosTicketLine>? billLines = null,
        PosCustomer? billCustomer = null)
    {
        _billLines = billLines;
        _billCustomer = billCustomer;
        _draggingDocument = false;
        _resizingDocument = false;
        _resizeEdge = null;
        _documentPlaced = false;
        RestoreOrPlaceDocumentShell();
        _seedDraftId = draftId;
        _copyFromDocumentId = copyFromDocumentId;
        _originFromDocumentId = originFromDocumentId;
        _originTargetType = string.IsNullOrWhiteSpace(originTargetType)
            ? null
            : originTargetType.Trim().ToUpperInvariant();
        _lines.Clear();
        LinesGrid.ItemsSource = null;
        ArticleSearch.Text = string.Empty;
        RefreshArticleSearchClear();
        NotesBox.Text = string.Empty;
        ClearDocumentError();
        LineEditor.IsVisible = false;
        _editorOpen = false;
        _editing = null;
        _previewDraftId = null;
        DraftBox.IsChecked = false;
        RefreshIssueLabel();
        TransportBox.IsChecked = false;
        TransportOverlay.IsVisible = false;
        TransportButton.IsVisible = false;
        CustomerOverlay.IsVisible = false;
        CustomerEditor.IsVisible = false;
        ArticlePad.IsVisible = false;
        NewArticleOverlay.IsVisible = false;
        SerialOverlay.IsVisible = false;
        ArticleSuggest.IsVisible = false;
        CustomerSuggest.IsOpen = false;
        CustomerEditButton.IsVisible = false;
        _customerId = null;
        _customer = null;
        CustomerName.Text = string.Empty;
        CustomerFiscal.Text = string.Empty;
        _ = LoadCompanyMarksAsync();
        DateLabel.Text = UiDateTimeFormat.FormatShortDate(DateTime.Now);
        RefreshTotal();
        CreatedPdfPath = null;
        CreatedPdfTitle = null;
        CreatedDocumentId = null;
        CreatedDocumentType = null;
        _closed = new TaskCompletionSource<bool>();
        _ = LoadAsync();
        FocusArticleSearch();
        return _closed.Task;
    }

    private void OnNewDocLayoutUpdated(object? sender, EventArgs e) => RelayoutForViewport();

    /// <summary>Erros do documento: toast estilo sweet-alert (sem texto vermelho em baixo).</summary>
    private void ShowDocumentError(string? message)
    {
        var text = message?.Trim() ?? string.Empty;
        ErrorLabel.Text = text;
        ErrorLabel.IsVisible = false;
        if (text.Length > 0)
        {
            Toast.Error(this, text);
        }
    }

    private void ClearDocumentError()
    {
        ErrorLabel.Text = string.Empty;
        ErrorLabel.IsVisible = false;
    }

    private void ShowEditError(string? message)
    {
        EditError.Text = string.Empty;
        EditError.IsVisible = false;
        var text = message?.Trim() ?? string.Empty;
        if (text.Length > 0)
        {
            Toast.Error(this, text);
        }
    }

    private void ClearEditError()
    {
        EditError.Text = string.Empty;
        EditError.IsVisible = false;
    }

    private void OnDocumentTitlePointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(DocumentTitlebar).Properties.IsLeftButtonPressed == false)
        {
            return;
        }

        _draggingDocument = true;
        _dragStart = e.GetPosition(this);
        _resizeStartLeft = _shellLeft;
        _resizeStartTop = _shellTop;
        e.Pointer.Capture(DocumentTitlebar);
        e.Handled = true;
    }

    private void OnDocumentTitlePointerMoved(object? sender, PointerEventArgs e)
    {
        if (_draggingDocument == false)
        {
            return;
        }

        var current = e.GetPosition(this);
        PlaceDocumentShell(
            _resizeStartLeft + (current.X - _dragStart.X),
            _resizeStartTop + (current.Y - _dragStart.Y),
            _shellWidth,
            _shellHeight,
            persist: false);
        e.Handled = true;
    }

    private void OnDocumentTitlePointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        EndDocumentDrag();
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    private void OnDocumentTitlePointerCaptureLost(object? sender, PointerCaptureLostEventArgs e)
        => EndDocumentDrag();

    private void EndDocumentDrag()
    {
        if (_draggingDocument == false)
        {
            return;
        }

        _draggingDocument = false;
        PersistDocumentShell();
    }

    private void OnDocumentResizePointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Border { Tag: string edge })
        {
            return;
        }

        if (e.GetCurrentPoint(sender as Control).Properties.IsLeftButtonPressed == false)
        {
            return;
        }

        _resizingDocument = true;
        _resizeEdge = edge;
        _dragStart = e.GetPosition(this);
        _resizeStartLeft = _shellLeft;
        _resizeStartTop = _shellTop;
        _resizeStartWidth = _shellWidth;
        _resizeStartHeight = _shellHeight;
        e.Pointer.Capture(sender as IInputElement);
        e.Handled = true;
    }

    private void OnDocumentResizePointerMoved(object? sender, PointerEventArgs e)
    {
        if (_resizingDocument == false || string.IsNullOrEmpty(_resizeEdge))
        {
            return;
        }

        var current = e.GetPosition(this);
        var dx = current.X - _dragStart.X;
        var dy = current.Y - _dragStart.Y;
        var left = _resizeStartLeft;
        var top = _resizeStartTop;
        var width = _resizeStartWidth;
        var height = _resizeStartHeight;
        var edge = _resizeEdge;

        if (edge.Contains('E', StringComparison.Ordinal))
        {
            width = Math.Max(DocumentMinWidth, _resizeStartWidth + dx);
        }

        if (edge.Contains('S', StringComparison.Ordinal))
        {
            height = Math.Max(DocumentMinHeight, _resizeStartHeight + dy);
        }

        if (edge.Contains('W', StringComparison.Ordinal))
        {
            width = Math.Max(DocumentMinWidth, _resizeStartWidth - dx);
            left = _resizeStartLeft + (_resizeStartWidth - width);
        }

        if (edge.Contains('N', StringComparison.Ordinal))
        {
            height = Math.Max(DocumentMinHeight, _resizeStartHeight - dy);
            top = _resizeStartTop + (_resizeStartHeight - height);
        }

        PlaceDocumentShell(left, top, width, height, persist: false);
        e.Handled = true;
    }

    private void OnDocumentResizePointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        EndDocumentResize();
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    private void OnDocumentResizePointerCaptureLost(object? sender, PointerCaptureLostEventArgs e)
        => EndDocumentResize();

    private void EndDocumentResize()
    {
        if (_resizingDocument == false)
        {
            return;
        }

        _resizingDocument = false;
        _resizeEdge = null;
        PersistDocumentShell();
    }

    private void PersistDocumentShell()
    {
        if (_shellWidth < DocumentMinWidth || _shellHeight < DocumentMinHeight)
        {
            return;
        }

        _savedLeft = _shellLeft;
        _savedTop = _shellTop;
        _savedWidth = _shellWidth;
        _savedHeight = _shellHeight;
        _hasSavedShell = true;
    }

    private void RestoreOrPlaceDocumentShell()
    {
        PortraitChrome.TryUpdate(this, ref _viewport, out _portrait);
        if (_hasSavedShell)
        {
            PlaceDocumentShell(_savedLeft, _savedTop, _savedWidth, _savedHeight, persist: false);
            return;
        }

        PlaceDefaultDocumentShell();
    }

    private void PlaceDefaultDocumentShell()
    {
        var docW = OperatingSystem.IsAndroid() ? 1180 : DocumentDefaultWidth;
        var docH = OperatingSystem.IsAndroid() ? 860 : DocumentDefaultHeight;
        var bounds = MeasureShellHost();
        var margin = PortraitChrome.DefaultMargin;
        var width = Math.Min(docW, Math.Max(DocumentMinWidth, bounds.Width - (margin * 2)));
        var height = Math.Min(docH, Math.Max(DocumentMinHeight, bounds.Height - (margin * 2)));
        var left = margin + Math.Max(0, (bounds.Width - (margin * 2) - width) / 2);
        var top = margin + Math.Max(0, (bounds.Height - (margin * 2) - height) / 2);
        PlaceDocumentShell(left, top, width, height, persist: false);
    }

    private Rect MeasureShellHost()
    {
        // Margin é relativo ao NewDocumentWindow (preenche o overlay) — não ao TopLevel.
        if (Bounds.Width >= 280 && Bounds.Height >= 280)
        {
            return Bounds;
        }

        if (_viewport.Width >= 280 && _viewport.Height >= 280)
        {
            return new Rect(0, 0, _viewport.Width, _viewport.Height);
        }

        var top = TopLevel.GetTopLevel(this) as Control;
        if (top is not null && top.Bounds.Width >= 280 && top.Bounds.Height >= 280)
        {
            return top.Bounds;
        }

        return new Rect(0, 0, 1280, 800);
    }

    private void PlaceDocumentShell(double left, double top, double width, double height, bool persist)
    {
        var bounds = MeasureShellHost();
        var margin = PortraitChrome.DefaultMargin;
        var maxW = Math.Max(DocumentMinWidth, bounds.Width - (margin * 2));
        var maxH = Math.Max(DocumentMinHeight, bounds.Height - (margin * 2));
        width = Math.Clamp(width, DocumentMinWidth, maxW);
        height = Math.Clamp(height, DocumentMinHeight, maxH);
        left = Math.Clamp(left, margin, Math.Max(margin, bounds.Width - margin - width));
        top = Math.Clamp(top, margin, Math.Max(margin, bounds.Height - margin - height));

        _shellLeft = left;
        _shellTop = top;
        _shellWidth = width;
        _shellHeight = height;
        _documentPlaced = true;

        DocumentShell.Width = width;
        DocumentShell.Height = height;
        DocumentShell.Margin = new Thickness(left, top, 0, 0);
        DocumentShell.HorizontalAlignment = HorizontalAlignment.Left;
        DocumentShell.VerticalAlignment = VerticalAlignment.Top;
        DocumentShell.ClearValue(MaxWidthProperty);
        DocumentShell.ClearValue(MaxHeightProperty);
        DocumentFrame.ClearValue(WidthProperty);
        DocumentFrame.ClearValue(HeightProperty);
        DocumentFrame.ClearValue(MarginProperty);
        DocumentFrame.ClearValue(MaxWidthProperty);
        DocumentFrame.ClearValue(MaxHeightProperty);
        DocumentFrame.HorizontalAlignment = HorizontalAlignment.Stretch;
        DocumentFrame.VerticalAlignment = VerticalAlignment.Stretch;

        if (persist)
        {
            PersistDocumentShell();
        }
    }

    private void RelayoutForViewport()
    {
        var viewportChanged = PortraitChrome.TryUpdate(this, ref _viewport, out _portrait);
        if (_draggingDocument || _resizingDocument)
        {
            return;
        }

        if (viewportChanged == false && _documentPlaced && LineEditorFrame.Bounds.Width > 0)
        {
            return;
        }

        // Só reposicionar o shell se o viewport mudou ou ainda não foi colocado.
        if (viewportChanged || _documentPlaced == false)
        {
            if (_hasSavedShell)
            {
                PlaceDocumentShell(_savedLeft, _savedTop, _savedWidth, _savedHeight, persist: false);
            }
            else if (_shellWidth > 0 && _shellHeight > 0)
            {
                PlaceDocumentShell(_shellLeft, _shellTop, _shellWidth, _shellHeight, persist: false);
            }
            else
            {
                PlaceDefaultDocumentShell();
            }
        }

        // Reserva inferior em portrait FO para o dock flutuante não tapar Emitir/Pré-visualizar.
        var bottomReserve = _portrait ? PortraitChrome.FloatingToolbarReserve : 0;
        var host = this;
        PortraitChrome.FitOverlay(LineEditorFrame, host, 980, 720, lockHeight: false, bottomReserve: bottomReserve);
        PortraitChrome.FitOverlay(CustomerEditorFrame, host, 820, 640, lockHeight: false, bottomReserve: bottomReserve);
        PortraitChrome.FitOverlay(ArticlePadFrame, host, 980, 680, lockHeight: false, bottomReserve: bottomReserve);
        PortraitChrome.FitToContent(CustomerListFrame, host, 480, minWidth: 360, bottomReserve: bottomReserve);
        PortraitChrome.FitOverlay(TransportFrame, host, 980, 520, lockHeight: false, bottomReserve: bottomReserve);
        PortraitChrome.FitToContent(NewArticleFrame, host, 480, minWidth: 420, bottomReserve: bottomReserve, lockWidth: true);
        PortraitChrome.FitOverlay(SerialFrame, host, 560, 480, lockHeight: false, bottomReserve: bottomReserve);

        // Portrait: keep header compact so the lines grid still has room.
        HeaderScroll.MaxHeight = _portrait ? Math.Max(160, _viewport.Height * 0.32) : double.PositiveInfinity;
        HeaderScroll.Classes.Set("bo_new_doc_header_compact", _portrait);
        DocumentActions.Orientation = _portrait ? Orientation.Vertical : Orientation.Horizontal;
        LineEditorActions.Orientation = _portrait ? Orientation.Vertical : Orientation.Horizontal;
        LinesGrid.Classes.Set("bo_line_grid_compact", _portrait);
    }

    private async Task LoadAsync()
    {
        var services = AppComposition.Services;
        if (services is null)
        {
            return;
        }

        var loadingDraft = _seedDraftId is not null;
        var loadingCopy = _copyFromDocumentId is not null;
        var loadingOrigin = _originFromDocumentId is not null;
        Busy.Show(loadingDraft
            ? "A carregar rascunho..."
            : loadingCopy || loadingOrigin
                ? "A carregar documento..."
                : "A carregar...");

        try
        {
            await _load.RunAsync(() => LoadContentAsync(services));
        }
        finally
        {
            Busy.Hide();
            if (PicksOrigin)
            {
                Dispatcher.UIThread.Post(() => ListingFilters.FocusAutoComplete(OriginBox), DispatcherPriority.Input);
            }
            else
            {
                FocusArticleSearch();
            }
        }
    }

    /// <summary>Opened for a type, such as a credit note, whose source document is still to be picked.</summary>
    private bool PicksOrigin => _originTargetType is not null && _originFromDocumentId is null && _billLines is null;

    private async Task LoadContentAsync(IServiceProvider services)
    {
        var documents = services.GetRequiredService<IPosDocumentService>();
        var customers = services.GetRequiredService<IPosCustomerService>();
        var errors = new ConcurrentQueue<string>();

        PosCatalog? catalog = null;
        IReadOnlyList<PosDocumentTypeOption>? types = null;
        IReadOnlyList<PosLookupItem>? conditions = null;
        IReadOnlyList<PosLookupItem>? paymentMethods = null;
        IReadOnlyList<PosLookupItem>? currencies = null;
        IReadOnlyList<PosLookupItem>? sourceDocs = null;
        IReadOnlyList<PosVatOption>? vatRates = null;
        IReadOnlyList<PosLookupItem>? vatExemptions = null;
        PosCompanyAddress? companyAddress = null;

        var tasks = new List<Task>
        {
            Task.Run(async () =>
            {
                try { catalog = await services.GetRequiredService<IPosCatalogService>().LoadAsync(); }
                catch (Exception ex) { LogLookupError("catálogo", ex, errors); }
            }),
            Task.Run(async () =>
            {
                try { types = await documents.ListDocumentTypesAsync(); }
                catch (Exception ex) { LogLookupError("tipos de documento", ex, errors); }
            }),
            Task.Run(async () =>
            {
                try { conditions = await documents.ListPaymentConditionsAsync(); }
                catch (Exception ex) { LogLookupError("condições de pagamento", ex, errors); }
            }),
            Task.Run(async () =>
            {
                try { paymentMethods = await documents.ListPaymentMethodsAsync(); }
                catch (Exception ex) { LogLookupError("métodos de pagamento", ex, errors); }
            }),
            Task.Run(async () =>
            {
                try { currencies = await documents.ListCurrenciesAsync(); }
                catch (Exception ex) { LogLookupError("moedas", ex, errors); }
            }),
            Task.Run(async () =>
            {
                try { sourceDocs = await documents.ListSourceDocumentsAsync(); }
                catch (Exception ex) { LogLookupError("documentos de origem", ex, errors); }
            }),
            Task.Run(async () =>
            {
                try { vatRates = await documents.ListVatRatesAsync(); }
                catch (Exception ex) { LogLookupError("taxas de IVA", ex, errors); }
            }),
            Task.Run(async () =>
            {
                try { vatExemptions = await documents.ListVatExemptionReasonsAsync(); }
                catch (Exception ex) { LogLookupError("motivos de isenção", ex, errors); }
            }),
            Task.Run(async () =>
            {
                try { companyAddress = await documents.GetCompanyAddressAsync(); }
                catch (Exception ex) { LogLookupError("morada da empresa", ex, errors); }
            })
        };

        await Task.WhenAll(tasks);

        if (catalog is not null)
        {
            _posCatalog = catalog;
            _searchSubfamily = null;
            SearchFamilyFilter.Content = new ArticleSubfamilyPicker(
                DocumentSubfamilies(),
                "",
                false,
                option =>
                {
                    _searchSubfamily = option?.Id;
                    _ = ApplyFilterAsync();
                },
                showFamilyIcon: true);
            _catalog.Clear();
            _catalog.AddRange(_posCatalog.Articles.Select(article => new CatalogChoice(article, FamilyName(_posCatalog, article))));
            _ = ApplyFilterAsync();
        }

        if (companyAddress is not null)
        {
            _company = companyAddress;
        }
        ApplyPortugalAddressesOnUiThread();

        var stock = services.GetService<IStockManagementService>();
        if (stock is not null)
        {
            try
            {
                var access = await stock.GetModuleAccessAsync();
                _hasSerialModule = access.HasModule;
                SerialButton.IsVisible = _hasSerialModule && IsVatOnlyNote == false;
            }
            catch
            {
                _hasSerialModule = false;
                SerialButton.IsVisible = false;
            }
        }

        _filling = true;

        if (types is not null)
        {
            _types.Clear();
            _types.AddRange(types);
            TypeBox.ItemsSource = _types.Select(type => type.Designation).ToList();
            var preferred = PicksOrigin || _billLines is not null ? _originTargetType : DocumentDefaultStore.Read();
            if (SelectDocumentType(preferred) == false)
            {
                SelectDocumentType("FS");
            }

            RefreshCustomerPlaceholder();
        }

        if (conditions is not null)
        {
            _conditions.Clear();
            _conditions.AddRange(conditions);
            PaymentBox.ItemsSource = Optional(_conditions);
            ApplyPaymentConditionForType(SelectedType()?.Acronym);
        }

        if (paymentMethods is not null)
        {
            _paymentMethods.Clear();
            _paymentMethods.AddRange(paymentMethods);
        }

        ResetPaymentMethodsForDocumentType();

        if (currencies is not null)
        {
            _currencies.Clear();
            _currencies.AddRange(currencies);
            CurrencyBox.ItemsSource = Optional(_currencies);
            SelectCode(CurrencyBox, "EUR");
        }

        if (sourceDocs is not null)
        {
            _documents.Clear();
            _documents.AddRange(sourceDocs);
            _loadedSourceSearch = string.Empty;
            var choices = Optional(_documents);
            OriginBox.ItemsSource = choices;
            CopyBox.ItemsSource = choices;
            ListingFilters.EnableDocumentSearch(OriginBox);
            ListingFilters.EnableDocumentSearch(CopyBox);
            ListingFilters.SelectDocument(OriginBox, choices[0]);
            ListingFilters.SelectDocument(CopyBox, choices[0]);
            RefreshDocumentClearButtons();
        }

        if (vatRates is not null)
        {
            _vatRates.Clear();
            _vatRates.AddRange(vatRates);
            EditVat.ItemsSource = _vatRates.ToList();
        }

        if (vatExemptions is not null)
        {
            _vatExemptions.Clear();
            _vatExemptions.AddRange(vatExemptions);
            EditExemption.ItemsSource = OptionalExemptions(_vatExemptions);
        }

        string? lookupErrors = null;
        if (errors.IsEmpty == false)
        {
            lookupErrors = string.Join("; ", errors);
            ShowDocumentError(lookupErrors);
        }

        await FillPreservingErrors(lookupErrors, async () => await SeedDraftAsync(documents, customers));
        await FillPreservingErrors(lookupErrors, async () => await ApplyCopyFromAsync(documents, customers));
        await FillPreservingErrors(lookupErrors, async () => await ApplyOriginFromAsync(documents, customers));
        ApplyBill();
        await FillPreservingErrors(lookupErrors, async () =>
        {
            await ApplyDefaultCustomerAsync(customers);
        });
        _filling = false;
        RefreshOriginPickerState();
        UpdateTransport(openPopup: PosDocumentRules.IsWayBill(SelectedType()?.Acronym));
    }

    private static void LogLookupError(string lookupName, Exception ex, ConcurrentQueue<string> errors)
    {
        var message = $"Erro ao carregar {lookupName}";
        errors.Enqueue(message);
        AppLogging.Warning(ex, "[NewDocumentWindow] {LookupName}: {Message}", lookupName, ex.Message);
    }

    private void ApplyPortugalAddressesOnUiThread()
    {
        var dispatch = DateTime.Now.AddMinutes(10);
        FillShip(ToAddress, ToRegion, ToPostal, ToCity, ToCountry, PosDocumentRules.Unknown, PosDocumentRules.Unknown, "0000-000", PosDocumentRules.Unknown, "Portugal");
        SetWhen(ToDate, ToTime, dispatch.AddHours(1));
        FillShip(
            FromAddress,
            FromRegion,
            FromPostal,
            FromCity,
            FromCountry,
            string.IsNullOrWhiteSpace(_company.Address) ? PosDocumentRules.Unknown : _company.Address,
            PosDocumentRules.Unknown,
            string.IsNullOrWhiteSpace(_company.PostalCode) ? "0000-000" : _company.PostalCode,
            string.IsNullOrWhiteSpace(_company.City) ? PosDocumentRules.Unknown : _company.City,
            string.IsNullOrWhiteSpace(_company.Country) ? "Portugal" : _company.Country);
        SetWhen(FromDate, FromTime, dispatch);
    }

    private void ApplyBill()
    {
        if (_billLines is null)
        {
            return;
        }

        if (_billCustomer is not null)
        {
            ShowCustomer(_billCustomer);
        }

        foreach (var line in _billLines)
        {
            var article = _catalog.FirstOrDefault(item => item.Article.Id == line.ArticleId)?.Article;
            _lines.Add(NewDocumentLine.FromBill(
                line,
                article is null ? string.Empty : FamilyNameOf(article),
                _billCustomer?.Discount ?? 0m,
                article?.VatExemptionReasonId));
        }

        RefreshLines();
    }

    private async Task ApplyCopyFromAsync(IPosDocumentService documents, IPosCustomerService customers)
    {
        if (_copyFromDocumentId is not Guid documentId || documentId == Guid.Empty)
        {
            return;
        }

        // Ensure the source appears in the Copy list even outside the recent list.
        if (_documents.Any(item => item.Id == documentId) == false)
        {
            var lookup = await documents.GetDocumentLookupAsync(documentId)
                ?? new PosLookupItem(documentId, "Documento");
            _documents.Insert(0, lookup);
            var choices = Optional(_documents);
            OriginBox.ItemsSource = choices;
            CopyBox.ItemsSource = choices;
        }

        SelectDocumentId(CopyBox, documentId);
        RefreshDocumentClearButtons();
        await ApplyDocumentCopyAsync(documentId, documents, customers);
    }

    /// <summary>
    /// GTK Documento de origem path (not Copiar outro documento): set OriginBox, keep/select a
    /// compatible target type, then fill customer + lines from the parent document.
    /// </summary>
    private async Task ApplyOriginFromAsync(IPosDocumentService documents, IPosCustomerService customers)
    {
        if (_originFromDocumentId is not Guid documentId || documentId == Guid.Empty)
        {
            return;
        }

        var source = await documents.LoadDocumentForCopyAsync(documentId);
        if (source is null)
        {
            return;
        }

        if (PosDocumentRules.CanUseAsSourceDocument(source.Type, statusCode: "N", isDraft: false) == false)
        {
            ShowDocumentError("Este documento não pode ser usado como documento de origem.");
            return;
        }

        var preferred = _originTargetType is not null
            && PosDocumentRules.IsValidSourceForTarget(source.Type, _originTargetType)
            ? _originTargetType
            : PosDocumentRules.PreferredTargetTypeForSource(source.Type);
        if (preferred is not null)
        {
            SelectDocumentType(preferred);
        }
        else if (PosDocumentRules.IsValidSourceForTarget(source.Type, SelectedType()?.Acronym) == false)
        {
            ShowDocumentError("Não existe um tipo de documento compatível com este documento de origem.");
            return;
        }

        if (_documents.Any(item => item.Id == documentId) == false)
        {
            var lookup = await documents.GetDocumentLookupAsync(documentId)
                ?? new PosLookupItem(documentId, "Documento", source.Type);
            _documents.Insert(0, lookup);
        }

        var choices = Optional(_documents);
        OriginBox.ItemsSource = choices;
        CopyBox.ItemsSource = choices;
        SelectDocumentId(OriginBox, documentId);
        RefreshDocumentClearButtons();
        await ApplyDocumentOriginAsync(documentId, documents, customers, source);
        RefreshOriginPickerState();
    }

    private async Task ApplyDocumentCopyAsync(
        Guid documentId,
        IPosDocumentService documents,
        IPosCustomerService? customers)
    {
        var source = await documents.LoadDocumentForCopyAsync(documentId);
        if (source is null)
        {
            return;
        }

        var wasFilling = _filling;
        _filling = true;
        try
        {
            SelectDocumentType(source.Type);

            NotesBox.Text = source.Notes ?? string.Empty;
            SelectId(PaymentBox, source.PaymentConditionId);
            SelectId(CurrencyBox, source.CurrencyId);

            _lines.Clear();
            foreach (var line in source.Lines)
            {
                var article = _catalog.FirstOrDefault(item => item.Article.Id == line.ArticleId)?.Article;
                _lines.Add(NewDocumentLine.FromCopy(
                    line,
                    article is null ? string.Empty : FamilyNameOf(article),
                    source.DocumentDiscount,
                    article?.VatExemptionReasonId));
            }

            RefreshLines();

            // A ficha do cliente preenche o destino. A morada gravada no documento fica por cima.
            if (customers is not null && source.CustomerId != Guid.Empty)
            {
                await RestoreCustomerAsync(customers, source.CustomerId, customerName: null, fiscalNumber: null);
            }

            if (source.ShipTo is not null || source.ShipFrom is not null)
            {
                TransportBox.IsChecked = true;
                ApplyStoredShip(source.ShipTo, ToAddress, ToRegion, ToPostal, ToCity, ToCountry, ToDate, ToTime);
                ApplyStoredShip(source.ShipFrom, FromAddress, FromRegion, FromPostal, FromCity, FromCountry, FromDate, FromTime);
            }
        }
        finally
        {
            _filling = wasFilling;
        }

        UpdateTransport(openPopup: PosDocumentRules.IsWayBill(SelectedType()?.Acronym));
    }

    /// <summary>
    /// GTK UpdateFromDocumentSource: currency, customer and lines — does not clone type/notes/payment.
    /// </summary>
    private async Task ApplyDocumentOriginAsync(
        Guid documentId,
        IPosDocumentService documents,
        IPosCustomerService? customers,
        PosDocumentCopySource? loaded = null)
    {
        var source = loaded ?? await documents.LoadDocumentForCopyAsync(documentId);
        if (source is null)
        {
            return;
        }

        var target = SelectedType()?.Acronym;
        if (PosDocumentRules.IsValidSourceForTarget(source.Type, target) == false)
        {
            ShowDocumentError("O documento de origem não é compatível com o tipo selecionado.");
            return;
        }

        var wasFilling = _filling;
        _filling = true;
        try
        {
            SelectId(CurrencyBox, source.CurrencyId);

            _lines.Clear();
            foreach (var line in source.Lines)
            {
                var article = _catalog.FirstOrDefault(item => item.Article.Id == line.ArticleId)?.Article;
                _lines.Add(NewDocumentLine.FromCopy(
                    line,
                    article is null ? string.Empty : FamilyNameOf(article),
                    source.DocumentDiscount,
                    article?.VatExemptionReasonId));
            }

            VatCorrections.Load(VatOnlyNoteDraft.FromSource(source.Lines), _vatRates, _vatExemptions);
            RefreshVatOnly();
            RefreshLines();

            if (customers is not null && source.CustomerId != Guid.Empty)
            {
                await RestoreCustomerAsync(customers, source.CustomerId, customerName: null, fiscalNumber: null);
            }
        }
        finally
        {
            _filling = wasFilling;
        }

        UpdateTransport(openPopup: PosDocumentRules.IsWayBill(SelectedType()?.Acronym));
        RefreshIssueLabel();
    }

    private static void SelectCode(ComboBox box, string code)
    {
        if (box.ItemsSource is not IEnumerable<PosLookupItem> items)
        {
            return;
        }

        var match = items.FirstOrDefault(item => string.Equals(item.Code, code, StringComparison.OrdinalIgnoreCase));
        box.SelectedItem = match ?? items.FirstOrDefault();
    }

    /// <summary>
    /// Avalonia ComboBox often ignores SelectedIndex when it already has a value; clear then set SelectedItem.
    /// </summary>
    private bool SelectDocumentType(string? typeKey)
    {
        if (string.IsNullOrWhiteSpace(typeKey) || _types.Count == 0)
        {
            return false;
        }

        var key = typeKey.Trim();
        var typeIndex = _types.FindIndex(type =>
            string.Equals(type.Acronym, key, StringComparison.OrdinalIgnoreCase)
            || string.Equals(type.Designation, key, StringComparison.OrdinalIgnoreCase)
            || (type.Acronym.Length >= 2
                && key.StartsWith(type.Acronym, StringComparison.OrdinalIgnoreCase)
                && (key.Length == type.Acronym.Length || char.IsDigit(key[type.Acronym.Length]))));
        if (typeIndex < 0)
        {
            return false;
        }

        if (TypeBox.ItemsSource is not System.Collections.IList { Count: > 0 } items
            || typeIndex >= items.Count)
        {
            TypeBox.ItemsSource = _types.Select(type => type.Designation).ToList();
            items = (System.Collections.IList)TypeBox.ItemsSource!;
        }

        // Clear first so the displayed designation always refreshes when opening a draft/copy.
        TypeBox.SelectedIndex = -1;
        TypeBox.SelectedItem = items[typeIndex];
        if (TypeBox.SelectedIndex != typeIndex)
        {
            TypeBox.SelectedIndex = typeIndex;
        }

        return TypeBox.SelectedIndex == typeIndex
            || string.Equals(TypeBox.SelectedItem as string, _types[typeIndex].Designation, StringComparison.OrdinalIgnoreCase);
    }


    private async Task SeedDraftAsync(IPosDocumentService documents, IPosCustomerService customers)
    {
        if (_seedDraftId is not Guid documentId)
        {
            return;
        }

        _previewDraftId = documentId;
        DraftBox.IsChecked = true;
        // Cloud/DB drafts are not in local-drafts.json; reuse the copy loader for header+lines+customer.
        await ApplyDocumentCopyAsync(documentId, documents, customers);
        if (_customerId is not null)
        {
            return;
        }

        var stored = LocalDraftStore.Find(documentId);
        if (stored is null)
        {
            return;
        }

        await RestoreCustomerAsync(customers, stored.CustomerId, stored.CustomerName, stored.FiscalNumber);
    }

    private async Task RestoreCustomerAsync(
        IPosCustomerService customers,
        Guid customerId,
        string? customerName,
        string? fiscalNumber)
    {
        if (customerId != Guid.Empty)
        {
            var byId = await customers.FindAsync(customerId);
            if (byId is not null)
            {
                ShowCustomer(byId);
                return;
            }
        }

        var term = string.IsNullOrWhiteSpace(fiscalNumber) ? customerName : fiscalNumber;
        if (string.IsNullOrWhiteSpace(term))
        {
            return;
        }

        var matches = await customers.SearchAsync(term.Trim());
        var match = matches.FirstOrDefault(item =>
                string.Equals(item.FiscalNumber, fiscalNumber?.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? matches.FirstOrDefault(item =>
                string.Equals(item.Name, customerName?.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? matches.FirstOrDefault();
        if (match is not null)
        {
            ShowCustomer(match);
        }
    }

    private async Task Fill(Func<Task> load)
    {
        try
        {
            await load();
        }
        catch (Exception exception)
        {
            ShowDocumentError(exception.Message);
        }
    }

    private async Task FillPreservingErrors(string? lookupErrors, Func<Task> load)
    {
        try
        {
            await load();
        }
        catch (Exception exception)
        {
            ShowDocumentError(string.IsNullOrEmpty(lookupErrors)
                ? exception.Message
                : $"{lookupErrors}; {exception.Message}");
            return;
        }

        if (string.IsNullOrWhiteSpace(ErrorLabel.Text) && lookupErrors is not null)
        {
            ShowDocumentError(lookupErrors);
        }
    }

    private static List<PosLookupItem> Optional(IEnumerable<PosLookupItem> items)
    {
        // Blank label: field shows PlaceholderText + chevron (not an em-dash glyph).
        var list = new List<PosLookupItem> { new(Guid.Empty, string.Empty) };
        list.AddRange(items);
        return list;
    }

    private async void OnCopyChanged(object? sender, SelectionChangedEventArgs e)
    {
        RefreshCopyClear();
        if (_filling || ListingFilters.SelectedDocumentId(CopyBox) is not Guid documentId)
        {
            return;
        }

        var services = AppComposition.Services;
        var documents = services?.GetService<IPosDocumentService>();
        if (documents is null)
        {
            return;
        }

        await ApplyDocumentCopyAsync(
            documentId,
            documents,
            services?.GetService<IPosCustomerService>());
    }

    private async void OnOriginChanged(object? sender, SelectionChangedEventArgs e)
    {
        RefreshOriginClear();
        if (_filling || ListingFilters.SelectedDocumentId(OriginBox) is not Guid documentId)
        {
            return;
        }

        var services = AppComposition.Services;
        var documents = services?.GetService<IPosDocumentService>();
        if (documents is null)
        {
            return;
        }

        var lookup = _documents.FirstOrDefault(item => item.Id == documentId);
        var sourceType = lookup?.Code;
        if (string.IsNullOrWhiteSpace(sourceType) == false
            && PosDocumentRules.IsValidSourceForTarget(sourceType, SelectedType()?.Acronym) == false)
        {
            ShowDocumentError("O documento de origem não é compatível com o tipo selecionado.");
            _filling = true;
            try
            {
                SelectDocumentId(OriginBox, null);
            }
            finally
            {
                _filling = false;
            }

            RefreshOriginClear();
            return;
        }

        await ApplyDocumentOriginAsync(
            documentId,
            documents,
            services?.GetService<IPosCustomerService>());
    }

    private void OnOriginTextChanged(object? sender, TextChangedEventArgs e)
    {
        RefreshOriginClear();
        QueueSourceDocumentSearch(OriginBox);
    }

    private void OnCopyTextChanged(object? sender, TextChangedEventArgs e)
    {
        RefreshCopyClear();
        QueueSourceDocumentSearch(CopyBox);
    }

    private void QueueSourceDocumentSearch(AutoCompleteBox box)
    {
        if (_filling)
        {
            return;
        }

        _sourceSearchDelay?.Cancel();
        _sourceSearchDelay = new CancellationTokenSource();
        _ = SearchSourceDocumentsAfterPauseAsync(box, _sourceSearchDelay.Token);
    }

    private async Task SearchSourceDocumentsAfterPauseAsync(AutoCompleteBox box, CancellationToken token)
    {
        try
        {
            await Task.Delay(350, token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        var text = (box.Text ?? string.Empty).Trim();
        var selectedLabel = (box.SelectedItem as PosLookupItem)?.Label;
        // Empty / placeholder / current selection: restore the recent window if we had narrowed.
        if (string.IsNullOrEmpty(text)
            || text == "—"
            || string.Equals(text, selectedLabel, StringComparison.CurrentCultureIgnoreCase))
        {
            if (_loadedSourceSearch.Length == 0)
            {
                return;
            }

            await ReloadSourceDocumentsAsync(search: null, preserveTypedText: false, token);
            return;
        }

        if (string.Equals(text, _loadedSourceSearch, StringComparison.CurrentCultureIgnoreCase))
        {
            return;
        }

        await ReloadSourceDocumentsAsync(text, preserveTypedText: true, token);
    }

    private async Task ReloadSourceDocumentsAsync(string? search, bool preserveTypedText, CancellationToken token)
    {
        var documents = AppComposition.Services?.GetService<IPosDocumentService>();
        if (documents is null)
        {
            return;
        }

        IReadOnlyList<PosLookupItem> sourceDocs;
        try
        {
            sourceDocs = await documents.ListSourceDocumentsAsync(search, token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception)
        {
            return;
        }

        if (token.IsCancellationRequested)
        {
            return;
        }

        var originId = ListingFilters.SelectedDocumentId(OriginBox);
        var copyId = ListingFilters.SelectedDocumentId(CopyBox);
        var originText = OriginBox.Text;
        var copyText = CopyBox.Text;

        _documents.Clear();
        _documents.AddRange(sourceDocs);
        EnsureDocumentInList(originId);
        EnsureDocumentInList(copyId);

        var choices = Optional(_documents);
        var wasFilling = _filling;
        _filling = true;
        try
        {
            OriginBox.ItemsSource = choices;
            CopyBox.ItemsSource = choices;
            if (originId is Guid origin)
            {
                SelectDocumentId(OriginBox, origin);
            }
            else if (preserveTypedText == false)
            {
                ListingFilters.SelectDocument(OriginBox, choices[0]);
            }

            if (copyId is Guid copy)
            {
                SelectDocumentId(CopyBox, copy);
            }
            else if (preserveTypedText == false)
            {
                ListingFilters.SelectDocument(CopyBox, choices[0]);
            }

            if (preserveTypedText)
            {
                if (originId is null)
                {
                    OriginBox.Text = originText;
                }

                if (copyId is null)
                {
                    CopyBox.Text = copyText;
                }
            }
        }
        finally
        {
            _filling = wasFilling;
        }

        _loadedSourceSearch = search ?? string.Empty;
        RefreshDocumentClearButtons();
    }

    private void EnsureDocumentInList(Guid? id)
    {
        if (id is null || id == Guid.Empty || _documents.Any(item => item.Id == id))
        {
            return;
        }

        // Keep a previously selected origin/copy visible even when the search result set changed.
        var previous = OriginBox.ItemsSource as IEnumerable<PosLookupItem>
            ?? CopyBox.ItemsSource as IEnumerable<PosLookupItem>;
        var match = previous?.FirstOrDefault(item => item.Id == id);
        if (match is not null)
        {
            _documents.Insert(0, match);
        }
    }

    private void OnClearOriginClick(object? sender, RoutedEventArgs e)
    {
        SelectDocumentId(OriginBox, null);
        RefreshOriginClear();
        RefreshIssueLabel();
    }

    private void OnClearCopyClick(object? sender, RoutedEventArgs e)
    {
        SelectDocumentId(CopyBox, null);
        RefreshCopyClear();
    }

    private void RefreshDocumentClearButtons()
    {
        RefreshOriginClear();
        RefreshCopyClear();
    }

    private void RefreshOriginClear()
    {
        OriginClearButton.IsVisible = ListingFilters.SelectedDocumentId(OriginBox) is not null;
        RefreshVatOnly();
    }

    private void RefreshCopyClear()
        => CopyClearButton.IsVisible = ListingFilters.SelectedDocumentId(CopyBox) is not null;

    private async void OnTypeChanged(object? sender, SelectionChangedEventArgs e)
    {
        var type = SelectedType();
        if (type is null)
        {
            SeriesLabel.Text = string.Empty;
            RefreshOriginPickerState();
            return;
        }

        var service = AppComposition.Services?.GetService<IPosDocumentService>();
        SeriesLabel.Text = service is null ? string.Empty : await service.GetSeriesLabelAsync(type.Acronym);
        if (_filling == false)
        {
            ApplyPaymentConditionForType(type.Acronym);
            ResetPaymentMethodsForDocumentType();
            // GTK: changing document type always clears Documento de origem.
            if (ListingFilters.SelectedDocumentId(OriginBox) is not null)
            {
                SelectDocumentId(OriginBox, null);
                RefreshOriginClear();
            }
        }

        RefreshOriginPickerState();
        RefreshVatOnly();
        RefreshCustomerPlaceholder();
        UpdateTransport(openPopup: _filling == false && PosDocumentRules.IsWayBill(type.Acronym));
        if (_filling)
        {
            return;
        }

        if (PosDocumentRules.RequiresNamedCustomer(type.Acronym) && ShowsFinalConsumer())
        {
            var invoiceRefusal = PosDocumentRules.RefuseFinalConsumerInvoice(
                type.Acronym,
                _customerIsFinal ? PosDocumentRules.FinalConsumerName : CustomerName.Text,
                CustomerFiscal.Text);
            ClearCustomer();
            ShowDocumentError(invoiceRefusal is null
                ? "Escolha um cliente para este documento."
                : FinalConsumerInvoiceMessage());
            return;
        }

        if (PosDocumentRules.DefaultsToFinalConsumer(type.Acronym) && _customerId is null && string.IsNullOrWhiteSpace(CustomerName.Text))
        {
            var customers = AppComposition.Services?.GetService<IPosCustomerService>();
            if (customers is not null)
            {
                await ApplyDefaultCustomerAsync(customers);
            }
        }
    }

    private void RefreshCustomerPlaceholder()
    {
        CustomerName.PlaceholderText = PosDocumentRules.DefaultsToFinalConsumer(SelectedType()?.Acronym)
            ? "Consumidor Final"
            : "Nome ou NIF";
    }

    private async Task ApplyDefaultCustomerAsync(IPosCustomerService customers)
    {
        if (_customerId is not null || string.IsNullOrWhiteSpace(CustomerName.Text) == false)
        {
            return;
        }

        if (PosDocumentRules.DefaultsToFinalConsumer(SelectedType()?.Acronym) == false)
        {
            return;
        }

        var customer = await customers.GetFinalConsumerAsync();
        if (customer is not null)
        {
            ShowCustomer(customer);
        }
    }

    /// <summary>GTK: Budget/Proforma disable the source-document picker.</summary>
    private void RefreshOriginPickerState()
    {
        var allowed = PosDocumentRules.AllowsSourceDocumentPicker(SelectedType()?.Acronym);
        OriginBox.IsEnabled = allowed;
        OriginClearButton.IsEnabled = allowed;
        if (allowed == false && ListingFilters.SelectedDocumentId(OriginBox) is not null)
        {
            var wasFilling = _filling;
            _filling = true;
            try
            {
                SelectDocumentId(OriginBox, null);
            }
            finally
            {
                _filling = wasFilling;
            }

            RefreshOriginClear();
        }
    }

    /// <summary>
    /// FT (e afins): condições em branco para o utilizador escolher. FS/FR: Pronto Pagamento por defeito.
    /// </summary>
    private void ApplyPaymentConditionForType(string? acronym)
    {
        PaymentBox.IsEnabled = true;
        if (PosDocumentRules.RequiresPaymentCondition(acronym))
        {
            SelectBlank(PaymentBox);
            return;
        }

        SelectCode(PaymentBox, "PP");
    }

    /// <summary>Silent default payment line for FS/FR/VD/TRV — no UI (mirrors web Novo Documento).</summary>
    private void ResetPaymentMethodsForDocumentType()
    {
        _paymentEntries.Clear();
        if (PosDocumentRules.RequiresPaymentMethods(SelectedType()?.Acronym) == false)
        {
            return;
        }

        _paymentEntries.Add(new PaymentMethodEntry
        {
            PaymentMethodId = DefaultPaymentMethodId(),
            Amount = DocumentGrossTotal()
        });
    }

    private Guid? DefaultPaymentMethodId()
    {
        var money = _paymentMethods.FirstOrDefault(item =>
            string.Equals(item.Code, "MONEY", StringComparison.OrdinalIgnoreCase)
            || string.Equals(item.Code, "NU", StringComparison.OrdinalIgnoreCase));
        return money?.Id ?? _paymentMethods.FirstOrDefault()?.Id;
    }

    private decimal DocumentGrossTotal()
        => _lines.Sum(line => line.DocumentTotals.TotalFinal).Round();

    private void SyncSinglePaymentEntryAmountWithTotal()
    {
        if (PosDocumentRules.RequiresPaymentMethods(SelectedType()?.Acronym) == false
            || _paymentEntries.Count != 1)
        {
            return;
        }

        _paymentEntries[0].Amount = DocumentGrossTotal();
    }

    private string? ValidatePaymentMethodsForIssue()
    {
        if (PosDocumentRules.RequiresPaymentMethods(SelectedType()?.Acronym) == false)
        {
            return null;
        }

        if (_paymentEntries.Count == 0)
        {
            return "Não há método de pagamento predefinido. Configure métodos de pagamento.";
        }

        foreach (var entry in _paymentEntries)
        {
            if (entry.PaymentMethodId is null || entry.PaymentMethodId == Guid.Empty)
            {
                return "Não há método de pagamento predefinido. Configure métodos de pagamento.";
            }

            if (entry.Amount <= 0)
            {
                return "O total do documento deve ser superior a zero para emitir com pagamento.";
            }
        }

        var sum = _paymentEntries.Sum(item => item.Amount).Round();
        var total = DocumentGrossTotal();
        if (Math.Abs(sum - total) > 0.01m)
        {
            return $"A soma dos pagamentos ({Money(sum)}) deve ser igual ao total do documento ({Money(total)}).";
        }

        return null;
    }

    private IReadOnlyList<PosDocumentPaymentMethod> BuildPaymentMethods()
    {
        if (PosDocumentRules.RequiresPaymentMethods(SelectedType()?.Acronym) == false)
        {
            return Array.Empty<PosDocumentPaymentMethod>();
        }

        return _paymentEntries
            .Where(item => item.PaymentMethodId is Guid id && id != Guid.Empty && item.Amount > 0)
            .Select(item => new PosDocumentPaymentMethod(item.PaymentMethodId!.Value, item.Amount.Round()))
            .ToList();
    }

    private sealed class PaymentMethodEntry
    {
        public Guid? PaymentMethodId { get; set; }

        public decimal Amount { get; set; }
    }

    private static void SelectBlank(ComboBox box)
    {
        if (box.ItemsSource is not IEnumerable<PosLookupItem> items)
        {
            box.SelectedIndex = -1;
            box.SelectedItem = null;
            return;
        }

        var blank = items.FirstOrDefault(item => item.Id == Guid.Empty) ?? items.FirstOrDefault();
        box.SelectedIndex = -1;
        box.SelectedItem = blank;
    }

    private void OnTransportChanged(object? sender, RoutedEventArgs e)
    {
        if (_filling)
        {
            return;
        }

        UpdateTransport(openPopup: TransportBox.IsChecked == true);
    }

    private void OnOpenTransportClick(object? sender, RoutedEventArgs e)
    {
        if (PosDocumentRules.SupportsOptionalTransport(SelectedType()?.Acronym) && TransportBox.IsChecked != true)
        {
            TransportBox.IsChecked = true;
            return;
        }

        TransportOverlay.IsVisible = true;
    }

    private void OnOpenFromDate(object? sender, RoutedEventArgs e)
    {
        FromDate.IsDropDownOpen = true;
    }

    private void OnOpenToDate(object? sender, RoutedEventArgs e)
    {
        ToDate.IsDropDownOpen = true;
    }

    private void OnCloseTransportClick(object? sender, RoutedEventArgs e)
    {
        TransportOverlay.IsVisible = false;
    }

    private void UpdateTransport(bool openPopup)
    {
        var acronym = SelectedType()?.Acronym;
        var optional = PosDocumentRules.SupportsOptionalTransport(acronym);
        var waybill = PosDocumentRules.IsWayBill(acronym);
        TransportBox.IsVisible = optional;
        TransportButton.IsVisible = waybill || optional;
        if (optional == false && waybill == false)
        {
            TransportBox.IsChecked = false;
        }

        var active = waybill || (optional && TransportBox.IsChecked == true);
        if (active == false)
        {
            TransportOverlay.IsVisible = false;
            ClearTransportDateFeedback();
            return;
        }

        if (openPopup)
        {
            TransportOverlay.IsVisible = true;
        }

        RefreshTransportDates();
    }

    private void OnTransportDateChanged(object? sender, SelectionChangedEventArgs e)
    {
        RefreshTransportDates();
    }

    private void OnTransportTimeChanged(object? sender, TimePickerSelectedValueChangedEventArgs e)
    {
        RefreshTransportDates();
    }

    private void RefreshTransportDates(bool notify = true)
    {
        // Carga de rascunho / checkbox desligado: não validar nem toastar datas de transporte.
        if (_filling || RequiresTransport() == false)
        {
            ClearTransportDateFeedback();
            return;
        }

        var check = PosDocumentRules.CheckTransportDates(CombineWhen(FromDate, FromTime), CombineWhen(ToDate, ToTime));
        SetDateState(FromDate, check.DispatchValid);
        SetDateState(ToDate, check.ArrivalValid);
        TransportDateError.Text = notify ? check.Message ?? string.Empty : string.Empty;
    }

    private void ClearTransportDateFeedback()
    {
        SetDateState(FromDate, valid: true);
        SetDateState(ToDate, valid: true);
        TransportDateError.Text = string.Empty;
    }

    private static DateTime? CombineWhen(CalendarDatePicker date, TimePicker time)
    {
        if (date.SelectedDate is null)
        {
            return null;
        }

        var clock = time.SelectedTime ?? TimeSpan.Zero;
        return date.SelectedDate.Value.Date.Add(clock);
    }

    private static void SetDateState(CalendarDatePicker picker, bool valid)
    {
        if (valid)
        {
            picker.Classes.Remove("bo_new_doc_date_invalid");
            return;
        }

        if (picker.Classes.Contains("bo_new_doc_date_invalid") == false)
        {
            picker.Classes.Add("bo_new_doc_date_invalid");
        }
    }

    private void OnSearchChanged(object? sender, TextChangedEventArgs e)
    {
        RefreshArticleSearchClear();
        _ = ApplyFilterAsync();
    }

    private void OnArticleSearchClearClick(object? sender, RoutedEventArgs e)
    {
        ArticleSearch.Text = string.Empty;
        RefreshArticleSearchClear();
        FocusArticleSearch();
    }

    private void RefreshArticleSearchClear()
        => ArticleSearchClear.IsVisible = string.IsNullOrEmpty(ArticleSearch.Text) == false;

    private void FocusArticleSearch()
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (IsEffectivelyVisible == false || LineEditor.IsVisible || ArticlePad.IsVisible
                || NewArticleOverlay.IsVisible || SerialOverlay.IsVisible
                || CustomerOverlay.IsVisible || CustomerEditor.IsVisible
                || TransportOverlay.IsVisible)
            {
                return;
            }

            ArticleSearch.Focus();
            ArticleSearch.CaretIndex = ArticleSearch.Text?.Length ?? 0;
        }, DispatcherPriority.Input);
    }

    private void OnSearchKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
        {
            return;
        }

        if (_matches.Count > 0)
        {
            AddChoice(_matches[0]);
            return;
        }

        if (_serialMatches.Count > 0)
        {
            AddSerial(_serialMatches[0]);
            ArticleSearch.Text = string.Empty;
            RefreshArticleSearchClear();
            FocusArticleSearch();
        }
    }

    private void OnEditRowClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: NewDocumentLine line })
        {
            OpenEditor(line);
        }
    }

    private void OnRemoveRowClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: NewDocumentLine line })
        {
            RemoveLine(line);
        }
    }

    private void RemoveLine(NewDocumentLine line)
    {
        _lines.Remove(line);
        ClearDocumentError();
        RefreshLines();
    }

    private void OnLineOpen(object? sender, TappedEventArgs e)
    {
        if (_editorOpen == false && LinesGrid.SelectedItem is NewDocumentLine line)
        {
            OpenEditor(line);
        }
    }

    private void AddChoice(CatalogChoice choice)
    {
        var article = choice.Article;
        var existing = _lines.FirstOrDefault(line =>
            CanAccumulateInto(line.ArticleId, line.SerialNumber, line.Notes, article.Id));
        if (existing is not null)
        {
            existing.IncreaseQuantity(article.QuantityStep);
        }
        else
        {
            _lines.Add(new NewDocumentLine(article, choice.Family));
        }

        ClearDocumentError();
        ArticleSearch.Text = string.Empty;
        RefreshArticleSearchClear();
        RefreshLines();
        FocusArticleSearch();
    }

    /// <summary>
    /// Um artigo acrescentado acumula quantidade numa linha do mesmo artigo sem número de série e sem notas:
    /// o mesmo artigo pode repetir-se em linhas com notas diferentes.
    /// </summary>
    internal static bool CanAccumulateInto(Guid lineArticleId, string? lineSerialNumber, string? lineNotes, Guid incomingArticleId) =>
        lineArticleId == incomingArticleId
        && string.IsNullOrWhiteSpace(lineSerialNumber)
        && string.IsNullOrWhiteSpace(lineNotes);

    private async void OnNewArticleClick(object? sender, RoutedEventArgs e)
    {
        NewArticleError.Text = string.Empty;
        NewArticleCode.Text = string.Empty;
        NewArticleName.Text = string.Empty;
        NewArticlePrice.Text = "0";
        NewArticleUnique.IsChecked = false;
        var families = DocumentSubfamilies();
        NewArticleFamily.Content = new ArticleSubfamilyPicker(families, families.FirstOrDefault()?.Id.ToString() ?? "", false);
        NewArticleVat.ItemsSource = _vatRates;
        NewArticleVat.SelectedItem = _vatRates.FirstOrDefault(item => item.Percentage == 23m) ?? _vatRates.FirstOrDefault();
        NewArticleOverlay.IsVisible = true;
        await Task.CompletedTask;
    }

    private void OnNewArticleCloseClick(object? sender, RoutedEventArgs e)
    {
        NewArticleOverlay.IsVisible = false;
    }

    private async void OnNewArticleSaveClick(object? sender, RoutedEventArgs e)
    {
        var services = AppComposition.Services;
        var listing = services?.GetService<IBackOfficeListingService>();
        if (listing is null)
        {
            NewArticleError.Text = "Não foi possível criar o artigo.";
            return;
        }

        var designation = NewArticleName.Text?.Trim() ?? string.Empty;
        if (designation.Length == 0)
        {
            NewArticleError.Text = "Indique a designação.";
            return;
        }

        var family = (NewArticleFamily.Content as ArticleSubfamilyPicker)?.Selected;
        if (family is null)
        {
            NewArticleError.Text = "Escolha a subfamília.";
            return;
        }

        if (NewArticleVat.SelectedItem is not PosVatOption vat)
        {
            NewArticleError.Text = "Escolha o IVA.";
            return;
        }

        var code = NewArticleCode.Text?.Trim();
        if (string.IsNullOrWhiteSpace(code))
        {
            code = "N" + DateTime.Now.ToString("HHmmss");
        }

        Guid typeId;
        Guid classId;
        Guid measureId;
        Guid sizeId;
        try
        {
            typeId = (await listing.LookupAsync("Tipo de artigos")).FirstOrDefault()?.Id ?? Guid.Empty;
            classId = (await listing.LookupAsync("Classe do artigo")).FirstOrDefault()?.Id ?? Guid.Empty;
            measureId = (await listing.LookupAsync("Unidades de medida")).FirstOrDefault()?.Id ?? Guid.Empty;
            sizeId = (await listing.LookupAsync("Unidades de tamanho")).FirstOrDefault()?.Id ?? Guid.Empty;
        }
        catch (Exception exception)
        {
            NewArticleError.Text = exception.Message;
            return;
        }

        if (typeId == Guid.Empty || classId == Guid.Empty || measureId == Guid.Empty || sizeId == Guid.Empty)
        {
            NewArticleError.Text = "Falta configurar tipo, classe ou unidade de medida.";
            return;
        }

        var price = ParseDecimal(NewArticlePrice.Text).ToString("0.####", CultureInfo.CurrentCulture);
        var button = designation.Length <= 35 ? designation : designation[..35];
        var fields = new Dictionary<string, string>
        {
            ["Code"] = code,
            ["Designation"] = designation,
            ["ButtonLabel"] = button.Length < 2 ? code : button,
            ["Price1"] = price,
            ["PriceWithVat"] = "false",
            ["DefaultQuantity"] = "1",
            ["SubfamilyId"] = family.Id.ToString(),
            ["TypeId"] = typeId.ToString(),
            ["ClassId"] = classId.ToString(),
            ["MeasurementUnitId"] = measureId.ToString(),
            ["SizeUnitId"] = sizeId.ToString(),
            ["VatDirectSellingId"] = vat.Id.ToString(),
            ["VatOnTableId"] = vat.Id.ToString(),
            ["UniqueArticles"] = NewArticleUnique.IsChecked == true ? "true" : "false"
        };
        var saved = await listing.SaveAsync("Artigos", null, fields);
        if (saved.Succeeded == false || saved.Id == Guid.Empty)
        {
            NewArticleError.Text = saved.Error ?? "Não foi possível criar o artigo.";
            return;
        }

        var article = new PosArticle(
            saved.Id,
            family.Id,
            designation,
            designation,
            code,
            null,
            false,
            ParseDecimal(price),
            false,
            vat.Percentage,
            1,
            0,
            vat.Id);
        var choice = new CatalogChoice(article, family.Label);
        _catalog.Add(choice);
        AddChoice(choice);
        NewArticleOverlay.IsVisible = false;
    }

    private async void OnSerialClick(object? sender, RoutedEventArgs e)
    {
        SerialNotice.Text = string.Empty;
        SerialSearch.Text = string.Empty;
        SerialOverlay.IsVisible = true;
        await LoadSerialsAsync(string.Empty);
    }

    private void OnSerialCloseClick(object? sender, RoutedEventArgs e)
    {
        SerialOverlay.IsVisible = false;
    }

    private async void OnSerialSearchChanged(object? sender, TextChangedEventArgs e)
    {
        if (SerialOverlay.IsVisible == false)
        {
            return;
        }

        var ticket = ++_serialSearch;
        var term = SerialSearch.Text;
        await Task.Delay(300);
        if (ticket != _serialSearch)
        {
            return;
        }

        await LoadSerialsAsync(term);
    }

    private async Task LoadSerialsAsync(string? search)
    {
        var stock = AppComposition.Services?.GetService<IStockManagementService>();
        if (stock is null)
        {
            SerialNotice.Text = "A gestão de stocks não está disponível.";
            return;
        }

        IReadOnlyList<StockSerialChoice> rows;
        try
        {
            rows = await stock.SearchAvailableSerialsAsync(search);
        }
        catch (Exception exception)
        {
            SerialNotice.Text = exception.Message;
            return;
        }

        SerialList.Children.Clear();
        SerialNotice.Text = rows.Count == 0 ? "Não há números de série disponíveis." : string.Empty;
        foreach (var row in rows)
        {
            var serial = row;
            SerialList.Children.Add(SuggestSerial(serial));
        }
    }

    private void ShowSerialNotice(string message)
    {
        if (SerialOverlay.IsVisible)
        {
            SerialNotice.Text = message;
            return;
        }

        ShowDocumentError(message);
    }

    private void AddSerial(StockSerialChoice serial)
    {
        if (_lines.Any(line => string.Equals(line.SerialNumber, serial.SerialNumber, StringComparison.OrdinalIgnoreCase)))
        {
            ShowSerialNotice("Esse número de série já está no documento.");
            return;
        }

        var choice = _catalog.FirstOrDefault(item => item.Article.Id == serial.ArticleId);
        if (choice is null)
        {
            ShowSerialNotice("O artigo deste número de série não está no catálogo.");
            return;
        }

        _lines.Add(new NewDocumentLine(choice.Article, choice.Family, serial.SerialNumber));
        ClearDocumentError();
        SerialNotice.Text = string.Empty;
        SerialOverlay.IsVisible = false;
        ArticleSearch.Text = string.Empty;
        RefreshArticleSearchClear();
        RefreshLines();
        FocusArticleSearch();
    }

    private Guid? _searchSubfamily;
    private IReadOnlyList<LookupOption> DocumentSubfamilies()
    {
        var families = _posCatalog.Families.ToDictionary(item => item.Id, item => item.Text);
        return _posCatalog.Subfamilies.Select(item => new LookupOption
        {
            Id = item.Id, Label = item.Text, FamilyId = item.ParentId,
            FamilyLabel = families.GetValueOrDefault(item.ParentId)
        }).ToList();
    }

    private void OnOpenArticlePad(object? sender, RoutedEventArgs e)
    {
        PadSearch.Clear();
        _padFamilyId = _posCatalog.Families.FirstOrDefault()?.Id;
        _padSubfamilyId = SubfamiliesForPad().FirstOrDefault()?.Id;
        BuildArticlePad();
        ArticlePad.IsVisible = true;
        PadSearch.Focus();
    }

    private void OnArticlePadClose(object? sender, RoutedEventArgs e)
    {
        ArticlePad.IsVisible = false;
    }

    private void BuildArticlePad()
    {
        PadClassification.Content = new ArticleSubfamilyPicker(DocumentSubfamilies(), _padSubfamilyId?.ToString() ?? "", false, option =>
        {
            _padFamilyId = option?.FamilyId;
            _padSubfamilyId = option?.Id;
            BuildArticlePad();
        });
        PadFamilies.Children.Clear();
        foreach (var family in _posCatalog.Families)
        {
            var selected = family.Id == _padFamilyId;
            var button = PadButton(family.Text, selected, () =>
            {
                _padFamilyId = family.Id;
                _padSubfamilyId = SubfamiliesForPad().FirstOrDefault()?.Id;
                BuildArticlePad();
            });
            PadFamilies.Children.Add(button);
        }

        PadSubfamilies.Children.Clear();
        var subfamilies = SubfamiliesForPad();
        PadSubfamilyScroll.IsVisible = subfamilies.Count > 0;
        foreach (var subfamily in subfamilies)
        {
            var selected = subfamily.Id == _padSubfamilyId;
            var button = PadButton(subfamily.Text, selected, () =>
            {
                _padSubfamilyId = subfamily.Id;
                BuildArticlePad();
            });
            PadSubfamilies.Children.Add(button);
        }

        RefreshPadArticles();
    }

    private void OnPadSearchChanged(object? sender, TextChangedEventArgs e)
    {
        if (ArticlePad?.IsVisible == true) RefreshPadArticles();
    }

    private void RefreshPadArticles()
    {
        PadArticles.Children.Clear();
        var term = PadSearch.Text?.Trim();
        foreach (var article in PadArticleChoices().Where(item => TextSearch.ContainsAny(term, item.Code, item.Designation)))
        {
            var choice = article;
            PadArticles.Children.Add(ArticleCard(choice));
        }
        if (PadArticles.Children.Count == 0 && !string.IsNullOrEmpty(term))
        {
            PadArticles.Children.Add(new TextBlock { Text = "Nenhum artigo encontrado." });
        }
    }

    private Button ArticleCard(CatalogChoice choice)
    {
        var name = choice.Designation;
        var initials = string.Concat(name.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Take(2).Select(word => word[0])).ToUpperInvariant();
        var preview = new Border
        {
            Width = 56, Height = 56, CornerRadius = new CornerRadius(7),
            Background = Brush.Parse("#EEF3E6"), ClipToBounds = true,
            Child = new TextBlock { Text = initials, FontSize = 18, Foreground = Brush.Parse("#506735"),
                VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center }
        };
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 12 };
        grid.Children.Add(preview);
        var details = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 4 };
        details.Children.Add(new TextBlock { Text = choice.Code, FontSize = 11, Foreground = Brush.Parse("#52636E") });
        details.Children.Add(new TextBlock { Text = name, FontSize = 13, FontWeight = FontWeight.SemiBold,
            TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis });
        details.Children.Add(new TextBlock { Text = Money(choice.Article.CatalogPrice), FontSize = 12, FontWeight = FontWeight.SemiBold,
            Foreground = Brush.Parse("#1E1E1E") });
        Grid.SetColumn(details, 1);
        grid.Children.Add(details);
        var button = new Button { Classes = { "doc_catalog_tile" }, Content = grid, Width = 220, Height = 90,
            Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(10), HorizontalContentAlignment = HorizontalAlignment.Stretch };
        ToolTip.SetTip(button, name);
        button.Click += (_, _) => AddChoice(choice);
        var service = AppComposition.Services?.GetService<IPosCatalogService>();
        if (service is not null)
        {
            var tokenSource = new CancellationTokenSource();
            button.DetachedFromVisualTree += (_, _) => tokenSource.Cancel();
            _ = LoadPhotoAsync();
            async Task LoadPhotoAsync()
            {
                try
                {
                    var bitmap = await _thumbs.LoadAsync(service, choice.Article.Id, tokenSource.Token);
                    if (bitmap is null || tokenSource.IsCancellationRequested)
                    {
                        return;
                    }

                    preview.Child = new Image { Source = bitmap, Stretch = Stretch.Uniform };
                }
                catch (Exception) { /* The article remains selectable with its initials. */ }
            }
        }
        return button;
    }

    private Button PadButton(string text, bool selected, Action click)
    {
        var button = new Button { Classes = { "doc_catalog_tile" }, Content = text, Height = 36,
            Padding = new Thickness(12, 4), Margin = new Thickness(0, 0, 4, 0), FontSize = 13 };
        if (selected) button.Classes.Add("selected");
        button.Click += (_, _) => click();
        return button;
    }
    private IReadOnlyList<PosMenuItem> SubfamiliesForPad()
    {
        if (_padFamilyId is null)
        {
            return Array.Empty<PosMenuItem>();
        }

        return _posCatalog.Subfamilies.Where(item => item.ParentId == _padFamilyId.Value).ToList();
    }

    private IEnumerable<CatalogChoice> PadArticleChoices()
    {
        if (_padSubfamilyId is Guid subfamilyId)
        {
            return _catalog.Where(item => item.Article.SubfamilyId == subfamilyId);
        }

        var subfamilies = SubfamiliesForPad().Select(item => item.Id).ToHashSet();
        if (subfamilies.Count == 0)
        {
            return _catalog;
        }

        return _catalog.Where(item => subfamilies.Contains(item.Article.SubfamilyId));
    }

    private void OnLineLoading(object? sender, DataGridRowEventArgs e)
    {
        e.Row.DataContextChanged -= OnLineRowContextChanged;
        e.Row.DataContextChanged += OnLineRowContextChanged;
        SetLineTip(e.Row);
    }

    private void OnLineRowContextChanged(object? sender, EventArgs e)
    {
        if (sender is DataGridRow row)
        {
            SetLineTip(row);
        }
    }

    private static void SetLineTip(DataGridRow row)
    {
        ToolTip.SetTip(row, row.DataContext is NewDocumentLine line ? line.HoverText : null);
    }

    private void OpenEditor(NewDocumentLine line)
    {
        _editing = line;
        _editSnapshot = LineSnapshot.From(line);
        _editorOpen = true;
        EditQuantity.IsReadOnly = string.IsNullOrWhiteSpace(line.SerialNumber) == false;
        FillEditor(line.Code, line.Designation, line.Family, line.Price, line.Quantity, line.Discount, line.VatRateId, line.Notes, line.SerialNumber, line.VatExemptionId);
        LoadEditArticleImage(line.ArticleId);
        LineEditor.IsVisible = true;
    }

    private void FillEditor(
        string code,
        string designation,
        string family,
        decimal price,
        decimal quantity,
        decimal discount,
        Guid vatRateId,
        string? notes,
        string? serialNumber,
        Guid? vatExemptionId)
    {
        EditCode.Text = code;
        EditDesignation.Text = designation;
        EditFamily.Text = family;
        EditPrice.Text = price.ToString("0.##");
        EditQuantity.Text = quantity.ToString("0.##");
        EditDiscount.Text = discount.ToString("0.##");
        EditNotes.Text = notes ?? string.Empty;
        EditSerial.Text = serialNumber ?? string.Empty;
        EditQuantity.IsReadOnly = string.IsNullOrWhiteSpace(serialNumber) == false;
        ClearEditError();
        var vatIndex = _vatRates.FindIndex(item => item.Id == vatRateId);
        EditVat.SelectedIndex = vatIndex >= 0 ? vatIndex : 0;
        SelectExemption(vatExemptionId);
        RefreshExemptionVisibility();
        RefreshEditTotals();
    }

    private void OnEditValuesChanged(object? sender, TextChangedEventArgs e)
    {
        RefreshEditTotals();
    }

    private void OnEditSerialChanged(object? sender, TextChangedEventArgs e)
    {
        if (EditQuantity is null || EditSerial is null)
        {
            return;
        }

        var hasSerial = string.IsNullOrWhiteSpace(EditSerial.Text) == false;
        EditQuantity.IsReadOnly = hasSerial;
        if (hasSerial && ParseQuantity(EditQuantity.Text) != 1)
        {
            EditQuantity.Text = "1";
        }
    }

    private void OnEditVatChanged(object? sender, SelectionChangedEventArgs e)
    {
        RefreshExemptionVisibility();
        RefreshEditTotals();
    }

    private void RefreshExemptionVisibility()
    {
        var dutyFree = SelectedVat()?.Percentage == 0m;
        EditExemptionPanel.IsVisible = dutyFree;
        if (dutyFree == false)
        {
            SelectExemption(null);
        }
    }

    private void SelectExemption(Guid? id)
    {
        if (EditExemption.ItemsSource is not IEnumerable<PosLookupItem> items)
        {
            return;
        }

        var match = id is Guid value && value != Guid.Empty
            ? items.FirstOrDefault(item => item.Id == value)
            : items.FirstOrDefault(item => item.Id == Guid.Empty);
        EditExemption.SelectedItem = match ?? items.FirstOrDefault();
    }

    private static IReadOnlyList<PosLookupItem> OptionalExemptions(IReadOnlyList<PosLookupItem> items)
    {
        var list = new List<PosLookupItem> { new(Guid.Empty, "(nenhum)") };
        list.AddRange(items);
        return list;
    }

    private void RefreshEditTotals()
    {
        if (_editing is null || EditTotal is null)
        {
            return;
        }

        var price = ParseDecimal(EditPrice.Text);
        var quantity = ParseQuantity(EditQuantity.Text);
        var discount = ParseDecimal(EditDiscount.Text);
        var vat = SelectedVat()?.Percentage ?? _editing.VatPercentage;
        var totals = NewDocumentLine.Totals(_editing.PriceIncludesVat, price, quantity, discount, vat);
        EditTotal.Text = Money(totals.Net);
        EditTotalVat.Text = Money(totals.Gross);
    }

    private void OnLineOk(object? sender, RoutedEventArgs e)
    {
        if (_editing is null)
        {
            CloseEditor();
            return;
        }

        var price = ParseDecimal(EditPrice.Text);
        var quantity = ParseQuantity(EditQuantity.Text);
        var discount = ParseDecimal(EditDiscount.Text);
        var serial = EditSerial.Text?.Trim();
        if (string.IsNullOrWhiteSpace(serial) == false && quantity != 1)
        {
            ShowEditError("Artigos com número de série têm de ter quantidade 1.");
            return;
        }

        if (quantity <= 0)
        {
            ShowEditError("A quantidade tem de ser maior que zero.");
            return;
        }

        if (discount < 0 || discount > 100)
        {
            ShowEditError("O desconto tem de estar entre 0 e 100.");
            return;
        }

        var vat = SelectedVat();
        var percentage = vat?.Percentage ?? _editing.VatPercentage;
        Guid? exemptionId = null;
        if (percentage == 0m)
        {
            exemptionId = SelectedExemptionId();
            if (exemptionId is null || exemptionId == Guid.Empty)
            {
                ShowEditError("Indique o motivo de isenção de IVA.");
                return;
            }
        }

        _editing.Apply(
            EditDesignation.Text?.Trim() ?? _editing.Designation,
            price,
            quantity,
            discount,
            vat?.Id ?? _editing.VatRateId,
            percentage,
            EditNotes.Text,
            serial,
            exemptionId);
        CloseEditor();
        RefreshLines();
    }

    private void OnLineCancel(object? sender, RoutedEventArgs e)
    {
        CloseEditor();
    }

    private void OnLineRemove(object? sender, RoutedEventArgs e)
    {
        if (_editing is null)
        {
            return;
        }

        _lines.Remove(_editing);
        CloseEditor();
        RefreshLines();
    }

    private void OnLineClear(object? sender, RoutedEventArgs e)
    {
        if (_editing is null || _editSnapshot is null)
        {
            return;
        }

        FillEditor(
            _editSnapshot.Code,
            _editSnapshot.Designation,
            _editSnapshot.Family,
            _editSnapshot.Price,
            _editSnapshot.Quantity,
            _editSnapshot.Discount,
            _editSnapshot.VatRateId,
            _editSnapshot.Notes,
            _editSnapshot.SerialNumber,
            _editSnapshot.VatExemptionId);
    }

    private void CloseEditor()
    {
        _editImageLoad?.Cancel();
        EditArticleImage.Source = null;
        EditQuantity.IsReadOnly = false;
        LineEditor.IsVisible = false;
        _editorOpen = false;
        _editing = null;
        LinesGrid.SelectedItem = null;
    }

    private void RefreshLines()
    {
        LinesGrid.ItemsSource = null;
        LinesGrid.ItemsSource = _lines.ToList();
        LinesGrid.SelectedItem = null;
        RefreshLinesEmpty();
        RefreshTotal();
    }

    private bool _hasSerialModule;

    private bool IsVatOnlyNote => VatOnlyBox.IsVisible && VatOnlyBox.IsChecked == true;

    /// <summary>The open suggestions leave little room to the grid, and the text would cover the search field.</summary>
    private void RefreshLinesEmpty()
        => LinesEmpty.IsVisible = _lines.Count == 0 && ArticleSuggest.IsVisible == false;

    private void OnVatOnlyChanged(object? sender, RoutedEventArgs e)
    {
        RefreshVatOnly();
        RefreshTotal();
    }

    private void RefreshVatOnly()
    {
        var portugal = AppComposition.Services?.GetService<ISystemInformationService>()?.IsPortugal() == true;
        VatOnlyBox.IsVisible = portugal
            && VatOnlyNote.AppliesTo(SelectedType()?.Acronym)
            && ListingFilters.SelectedDocumentId(OriginBox) is not null;
        if (VatOnlyBox.IsVisible == false)
        {
            VatOnlyBox.IsChecked = false;
        }

        VatCorrections.IsVisible = IsVatOnlyNote;
        LinesGrid.IsVisible = IsVatOnlyNote == false;
        foreach (var control in new Control[] { SearchFamilyFilter, NewArticleButton, ArticlePadButton, ArticleSearchField })
        {
            control.IsVisible = IsVatOnlyNote == false;
        }

        SerialButton.IsVisible = _hasSerialModule && IsVatOnlyNote == false;
    }

    /// <summary>Lines to issue: the articles, or only the VAT differences when the note corrects nothing else.</summary>
    private List<PosSaleLine> ReadSaleLines()
        => IsVatOnlyNote
            ? VatOnlyNoteDraft.ToSaleLines(VatCorrections.Lines)
            : _lines.Select(line => new PosSaleLine(
                line.ArticleId,
                line.Quantity,
                line.NetUnitPrice,
                line.Discount,
                line.VatRateId,
                line.Notes,
                line.SerialNumber,
                line.Price,
                line.PriceIncludesVat,
                line.VatExemptionId)).ToList();

    private string? ReadDocumentNotes()
        => IsVatOnlyNote ? VatOnlyNoteDraft.Notes(NotesBox.Text, VatCorrections.ExemptionText) : NotesBox.Text;

    private bool RefuseVatOnlyNote(string documentType)
    {
        if (IsVatOnlyNote == false)
        {
            return false;
        }

        var refusal = VatOnlyNoteDraft.Refuse(
            documentType, VatCorrections.Lines, NotesBox.Text, VatCorrections.ExemptionText);
        if (refusal is null)
        {
            return false;
        }

        ShowDocumentError(refusal);
        return true;
    }

    private void RefreshTotal()
    {
        var vatOnly = IsVatOnlyNote ? VatCorrections.Lines.Sum(line => Math.Abs(line.Correction)) : (decimal?)null;
        var net = vatOnly.HasValue ? 0m : _lines.Sum(line => line.DocumentTotals.TotalNet).Round();
        var gross = vatOnly ?? DocumentGrossTotal();
        TotalNetLabel.Text = Money(net);
        TotalTaxLabel.Text = Money(gross - net);
        TotalLabel.Text = Money(gross);
        SyncSinglePaymentEntryAmountWithTotal();
    }

    private PosVatOption? SelectedVat()
    {
        return EditVat.SelectedItem as PosVatOption;
    }

    private Guid? SelectedExemptionId()
    {
        return EditExemption.SelectedItem is PosLookupItem item && item.Id != Guid.Empty ? item.Id : null;
    }

    private static Guid? SelectedId(ComboBox box)
    {
        return box.SelectedItem is PosLookupItem item && item.Id != Guid.Empty ? item.Id : null;
    }

    private static decimal ParseDecimal(string? text)
    {
        return MoneyFormat.TryParse(text, out var value) ? value : 0m;
    }

    private static decimal ParseQuantity(string? text)
    {
        return QuantityFormat.TryParse(text, out var value) ? value : 0m;
    }

    private static string Money(decimal value)
    {
        return MoneyFormat.Format(value);
    }

    private string FamilyNameOf(PosArticle article)
    {
        return _catalog.FirstOrDefault(item => item.Article.Id == article.Id)?.Family ?? string.Empty;
    }

    private async Task ApplyFilterAsync()
    {
        var ticket = ++_articleSearch;
        _matches.Clear();
        _serialMatches.Clear();
        ArticleSuggestList.Children.Clear();
        var term = ArticleSearch.Text?.Trim();
        if (string.IsNullOrEmpty(term))
        {
            ArticleSuggest.IsVisible = false;
            return;
        }

        _matches.AddRange(_catalog.Where(item => (_searchSubfamily is null || item.Article.SubfamilyId == _searchSubfamily) && TextSearch.Contains(item.SearchText, term)).Take(8));
        foreach (var choice in _matches)
        {
            var match = choice;
            ArticleSuggestList.Children.Add(SuggestArticle(match));
        }

        ArticleSuggest.IsVisible = _matches.Count > 0;
        await Task.Delay(250);
        if (ticket != _articleSearch || string.Equals(ArticleSearch.Text?.Trim(), term, StringComparison.Ordinal) == false)
        {
            return;
        }

        var stock = AppComposition.Services?.GetService<IStockManagementService>();
        if (stock is null)
        {
            return;
        }

        IReadOnlyList<StockSerialChoice> rows;
        try
        {
            rows = await stock.SearchAvailableSerialsAsync(term);
        }
        catch (Exception exception)
        {
            ShowDocumentError(exception.Message);
            return;
        }

        if (ticket != _articleSearch)
        {
            return;
        }

        foreach (var row in rows.Where(row => _searchSubfamily is null || _catalog.Any(item => item.Article.Id == row.ArticleId && item.Article.SubfamilyId == _searchSubfamily)).Take(8))
        {
            var serial = row;
            _serialMatches.Add(serial);
            ArticleSuggestList.Children.Add(SuggestSerial(serial));
        }

        ArticleSuggest.IsVisible = ArticleSuggestList.Children.Count > 0;
    }

    private Button SuggestArticle(CatalogChoice match)
    {
        return SuggestRow(
            match.Article.Id,
            "Artigo",
            "bo_suggest_kind_article",
            match.Code,
            serial: false,
            match.Designation,
            () => AddChoice(match));
    }

    private Button SuggestSerial(StockSerialChoice serial)
    {
        return SuggestRow(
            serial.ArticleId,
            "Série",
            "bo_suggest_kind_serial",
            serial.SerialNumber,
            serial: true,
            $"{serial.Code}  ·  {serial.Designation}",
            () => AddSerial(serial));
    }

    private Button SuggestRow(
        Guid articleId,
        string kind,
        string kindClass,
        string title,
        bool serial,
        string detail,
        Action click)
    {
        var text = new StackPanel { Spacing = 0, VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock
        {
            Classes = { serial ? "bo_suggest_serial" : "bo_suggest_code" },
            Text = title
        });
        text.Children.Add(new TextBlock { Classes = { "bo_suggest_meta" }, Text = detail });
        var thumb = _thumbs.Create(articleId);
        var body = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 10,
            Children =
            {
                thumb,
                new Border
                {
                    Classes = { "bo_suggest_badge", kindClass },
                    Child = new TextBlock { Classes = { "bo_suggest_badge_text" }, Text = kind }
                },
                text
            }
        };
        var button = new Button
        {
            Classes = { "bo_suggest_row" },
            Content = body,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch
        };
        button.Click += (_, _) => click();
        return button;
    }

    private void InstallLineImageColumn()
    {
        // Columns: Ref. | image | Descrição | ...
        if (LinesGrid.Columns.Count < 2 || LinesGrid.Columns[1] is not DataGridTemplateColumn)
        {
            return;
        }

        LinesGrid.Columns.RemoveAt(1);
        LinesGrid.Columns.Insert(1, new DataGridTemplateColumn
        {
            Header = string.Empty,
            Width = new DataGridLength(52),
            MinWidth = 52,
            MaxWidth = 52,
            CanUserResize = false,
            CanUserSort = false,
            CanUserReorder = false,
            CellTemplate = new FuncDataTemplate<NewDocumentLine>((line, _) => _thumbs.Create(line.ArticleId), supportsRecycling: false)
        });
    }

    private void LoadEditArticleImage(Guid articleId)
    {
        _editImageLoad?.Cancel();
        _editImageLoad?.Dispose();
        _editImageLoad = new CancellationTokenSource();
        EditArticleImage.Source = null;
        if (articleId == Guid.Empty)
        {
            return;
        }

        var service = AppComposition.Services?.GetService<IPosCatalogService>();
        if (service is null)
        {
            return;
        }

        var token = _editImageLoad.Token;
        _ = LoadAsync();

        async Task LoadAsync()
        {
            try
            {
                var bitmap = await _thumbs.LoadAsync(service, articleId, token);
                if (bitmap is null || token.IsCancellationRequested)
                {
                    return;
                }

                await Dispatcher.UIThread.InvokeAsync(() =>
                {
                    if (token.IsCancellationRequested)
                    {
                        return;
                    }

                    EditArticleImage.Source = bitmap;
                });
            }
            catch (Exception)
            {
                // Editor stays usable without a thumbnail.
            }
        }
    }

    private static string FamilyName(PosCatalog catalog, PosArticle article)
    {
        var subfamily = catalog.Subfamilies.FirstOrDefault(item => item.Id == article.SubfamilyId);
        if (subfamily is null)
        {
            return string.Empty;
        }

        var family = catalog.Families.FirstOrDefault(item => item.Id == subfamily.ParentId);
        return family is null ? subfamily.Text : $"{family.Text} / {subfamily.Text}";
    }

    private async void OnPreviewClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (PosDocumentRules.IsCreditNote(SelectedType()?.Acronym))
            {
                await PreviewCreditNoteAsync();
                return;
            }

            await IssueAsync(draft: true, close: false);
        }
        catch (Exception exception)
        {
            ShowDocumentError(exception.Message);
        }
    }

    /// <summary>
    /// Credit-note preview writes a local PDF and leaves Emit available.
    /// It must not insert a draft or reserve the source document quantity.
    /// </summary>
    private async Task PreviewCreditNoteAsync()
    {
        var type = SelectedType();
        var services = AppComposition.Services;
        if (type is null || services is null)
        {
            return;
        }

        if (RefuseVatOnlyNote(type.Acronym))
        {
            return;
        }

        if (_lines.Count == 0)
        {
            ShowDocumentError("Adicione artigos ao documento.");
            return;
        }

        if (_customerId is not Guid customerId)
        {
            ShowDocumentError("Escolha ou crie um cliente.");
            return;
        }

        var documents = services.GetRequiredService<IPosDocumentService>();
        var transport = RequiresTransport();
        var saleLines = ReadSaleLines();
        var header = new PosDocumentHeader
        {
            PaymentConditionId = SelectedId(PaymentBox),
            CurrencyId = SelectedId(CurrencyBox),
            ParentDocumentId = ListingFilters.SelectedDocumentId(OriginBox),
            Notes = ReadDocumentNotes(),
            IsDraft = true,
            PreviewOnly = true,
            ShipTo = transport ? ReadDestination() : null,
            ShipFrom = transport ? ReadOrigin() : null
        };
        var preview = await documents.IssueDocumentAsync(type.Acronym, customerId, saleLines, header);
        if (preview.Succeeded == false)
        {
            ShowDocumentError(preview.Error ?? "Não foi possível pré-visualizar a nota de crédito.");
            return;
        }

        var path = await WriteLocalPreviewAsync(documents);
        if (path is not null && PreviewRequested is not null)
        {
            ClearDocumentError();
            await PreviewRequested(path, "Pré-visualização", null);
        }
    }

    private void OnCustomerEdited(object? sender, TextChangedEventArgs e)
    {
        if (_filling || _customerLock > 0)
        {
            return;
        }

        _customerId = null;
        _customer = null;
        _customerIsFinal = false;
        HideCustomerAddress();
        CustomerEditButton.IsVisible = false;
        _ = SuggestCustomersAsync(sender is TextBox box ? box.Text : CustomerName.Text);
    }

    private void ShowCustomer(PosCustomer customer)
    {
        var wasFilling = _filling;
        _filling = true;
        _customerLock++;
        _customerId = customer.Id;
        _customer = customer;
        _customerIsFinal = customer.IsFinalConsumer;
        CustomerName.Text = customer.Name;
        CustomerFiscal.Text = customer.FiscalNumber;
        if (customer.IsFinalConsumer == false && string.IsNullOrWhiteSpace(customer.Address) == false)
        {
            ApplyCustomerAddress();
        }

        CustomerAddressBox.Text = customer.Address ?? string.Empty;
        CustomerZipBox.Text = customer.ZipCode ?? string.Empty;
        CustomerCityBox.Text = customer.City ?? string.Empty;
        CustomerAddressRow.IsVisible = customer.IsFinalConsumer == false;
        _filling = wasFilling;
        CustomerEditButton.IsVisible = customer.IsFinalConsumer == false;
        HideCustomerSuggest();
        Dispatcher.UIThread.Post(() => _customerLock--, DispatcherPriority.Background);
    }

    private void HideCustomerAddress()
    {
        CustomerAddressRow.IsVisible = false;
        CustomerAddressBox.Text = string.Empty;
        CustomerZipBox.Text = string.Empty;
        CustomerCityBox.Text = string.Empty;
    }

    // Address typed in the window prevails over the customer record for this document.
    private PosCustomerAddress? ReadCustomerAddress()
    {
        if (_customer is null || CustomerAddressRow.IsVisible == false)
        {
            return null;
        }

        return new PosCustomerAddress
        {
            Address = CustomerAddressBox.Text,
            ZipCode = CustomerZipBox.Text,
            City = CustomerCityBox.Text
        };
    }

    private string? EffectiveCustomerCity()
    {
        return PosCustomerAddress.Prevail(ReadCustomerAddress()?.City, _customer?.City);
    }

    private bool ShowsFinalConsumer()
    {
        return _customerIsFinal
            || PosDocumentRules.IsFinalConsumerBuyer(CustomerName.Text, CustomerFiscal.Text);
    }

    private static string FinalConsumerInvoiceMessage()
        => PreferenceLabels.Text(
            "dialog_message_cant_create_cc_document_with_default_entity",
            PosDocumentRules.FinalConsumerInvoiceRefusal);

    private void ClearCustomer()
    {
        _customerLock++;
        _customerId = null;
        _customer = null;
        _customerIsFinal = true;
        HideCustomerAddress();
        CustomerName.Text = string.Empty;
        CustomerFiscal.Text = string.Empty;
        CustomerEditButton.IsVisible = false;
        HideCustomerSuggest();
        Dispatcher.UIThread.Post(() => _customerLock--, DispatcherPriority.Background);
    }

    private void HideCustomerSuggest()
    {
        _customerMatches.Clear();
        CustomerSuggestList.Children.Clear();
        CustomerSuggest.IsOpen = false;
    }

    private async Task SuggestCustomersAsync(string? text)
    {
        var term = text?.Trim() ?? string.Empty;
        var ticket = ++_customerSearch;
        if (term.Length == 0)
        {
            HideCustomerSuggest();
            return;
        }

        var services = AppComposition.Services;
        if (services is null)
        {
            return;
        }

        try
        {
            await Task.Delay(300);
            if (ticket != _customerSearch)
            {
                return;
            }

            var matches = await services.GetRequiredService<IPosCustomerService>().SearchAsync(term);
            if (ticket != _customerSearch)
            {
                return;
            }

            _customerMatches.Clear();
            CustomerSuggestList.Children.Clear();
            _customerMatches.AddRange(matches.Take(8));
            foreach (var match in _customerMatches)
            {
                var customer = match;
                var button = new Button
                {
                    Classes = { "bo_report_row" },
                    Content = $"{customer.Name}  {customer.FiscalNumber}",
                    HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch
                };
                button.Click += (_, _) => ShowCustomer(customer);
                CustomerSuggestList.Children.Add(button);
            }

            CustomerSuggest.IsOpen = _customerMatches.Count > 0;
            ShowDocumentError(_customerMatches.Count == 0 ? "Não foi encontrado nenhum cliente." : string.Empty);
        }
        catch (Exception)
        {
            if (ticket != _customerSearch)
            {
                return;
            }

            HideCustomerSuggest();
            ShowDocumentError("Não foi possível pesquisar os clientes.");
        }
    }

    private async void OnCustomerSearchKey(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
        {
            return;
        }

        e.Handled = true;
        var text = sender is TextBox box ? box.Text : CustomerName.Text;
        await SearchCustomersAsync(text, selectUnique: false);
    }

    private async void OnCustomerSearchClick(object? sender, RoutedEventArgs e)
    {
        var text = string.IsNullOrWhiteSpace(CustomerName.Text) ? CustomerFiscal.Text : CustomerName.Text;
        await SearchCustomersAsync(text, selectUnique: true);
    }

    private async Task SearchCustomersAsync(string? text, bool selectUnique)
    {
        var services = AppComposition.Services;
        if (services is null || string.IsNullOrWhiteSpace(text))
        {
            ShowDocumentError("Indique o nome, o NIF ou o cartão do cliente.");
            return;
        }

        IReadOnlyList<PosCustomer> matches;
        try
        {
            matches = await services.GetRequiredService<IPosCustomerService>().SearchAsync(text);
        }
        catch (Exception)
        {
            CustomerOverlay.IsVisible = false;
            ShowDocumentError("Não foi possível pesquisar os clientes.");
            return;
        }

        if (matches.Count == 0)
        {
            CustomerOverlay.IsVisible = false;
            ShowDocumentError("Não foi encontrado nenhum cliente.");
            return;
        }

        if (selectUnique && matches.Count == 1)
        {
            ClearDocumentError();
            CustomerOverlay.IsVisible = false;
            ShowCustomer(matches[0]);
            return;
        }

        ClearDocumentError();
        CustomerList.Children.Clear();
        foreach (var match in matches)
        {
            var customer = match;
            var button = new Button
            {
                Classes = { "pos_list_item" },
                Content = $"{customer.Name}  {customer.FiscalNumber}"
            };
            button.Click += (_, _) =>
            {
                ShowCustomer(customer);
                CustomerOverlay.IsVisible = false;
            };
            CustomerList.Children.Add(button);
        }

        CustomerOverlay.IsVisible = true;
    }

    private void OnCustomerListCloseClick(object? sender, RoutedEventArgs e) => CustomerOverlay.IsVisible = false;

    private async void OnClearCustomerClick(object? sender, RoutedEventArgs e)
    {
        var services = AppComposition.Services;
        if (services is null)
        {
            return;
        }

        if (PosDocumentRules.DefaultsToFinalConsumer(SelectedType()?.Acronym) == false)
        {
            ClearCustomer();
            ClearDocumentError();
            return;
        }

        var customer = await services.GetRequiredService<IPosCustomerService>().GetFinalConsumerAsync();
        if (customer is null)
        {
            _customerId = null;
            _customer = null;
            CustomerName.Text = string.Empty;
            CustomerFiscal.Text = string.Empty;
            ShowDocumentError("Cliente consumidor final não encontrado.");
            return;
        }

        ShowCustomer(customer);
        ClearDocumentError();
    }

    private async void OnNewCustomerClick(object? sender, RoutedEventArgs e)
    {
        await OpenCustomerEditorAsync(create: true);
    }

    private async void OnEditCustomerClick(object? sender, RoutedEventArgs e)
    {
        if (_customerId is null)
        {
            return;
        }

        await OpenCustomerEditorAsync(create: false);
    }

    private async Task OpenCustomerEditorAsync(bool create)
    {
        var services = AppComposition.Services;
        if (services is null)
        {
            return;
        }

        await EnsureCustomerLookupsAsync(services);
        PosCustomer? customer = null;
        if (create == false && _customerId is Guid id)
        {
            customer = await services.GetRequiredService<IPosCustomerService>().FindAsync(id);
            if (customer is null)
            {
                ShowDocumentError("Não foi possível abrir o cliente.");
                return;
            }
        }

        _filling = true;
        _editorCustomerId = customer?.Id;
        CustomerEditorTitle.Text = create ? "Novo cliente" : "Editar cliente";
        if (create)
        {
            DialogTitleIcons.ApplyCreate(CustomerEditorTitleIcon);
        }
        else
        {
            DialogTitleIcons.ApplyEdit(CustomerEditorTitleIcon);
        }
        EditorName.Text = customer?.Name ?? CustomerName.Text ?? string.Empty;
        EditorFiscal.Text = customer?.FiscalNumber ?? CustomerFiscal.Text ?? string.Empty;
        EditorCard.Text = customer?.CardNumber ?? string.Empty;
        EditorDiscount.Text = (customer?.Discount ?? 0).ToString("0.00");
        EditorAddress.Text = customer?.Address ?? string.Empty;
        EditorLocality.Text = customer?.Locality ?? string.Empty;
        EditorZip.Text = customer?.ZipCode ?? string.Empty;
        EditorCity.Text = customer?.City ?? string.Empty;
        EditorPhone.Text = customer?.Phone ?? string.Empty;
        EditorEmail.Text = customer?.Email ?? string.Empty;
        EditorNotes.Text = customer?.Notes ?? string.Empty;
        SelectLookup(EditorType, _customerTypes, customer?.CustomerTypeId);
        SelectLookup(EditorPrice, _priceTypes, customer?.PriceTypeId);
        // Novo: país da empresa (origem da BD), não hardcoded Portugal.
        SelectLookup(
            EditorCountry,
            _countries,
            customer?.CountryId,
            customer?.Country ?? _company.Country);
        EditorError.Text = string.Empty;
        _filling = false;
        ClearDocumentError();
        CustomerEditor.IsVisible = true;
    }

    private async Task EnsureCustomerLookupsAsync(IServiceProvider services)
    {
        var listings = services.GetRequiredService<IBackOfficeListingService>();
        _customerTypes.Clear();
        _customerTypes.AddRange(await listings.LookupAsync("Tipo de clientes"));
        _priceTypes.Clear();
        _priceTypes.AddRange(await listings.LookupAsync("Tipo de Preço"));
        _countries.Clear();
        _countries.AddRange(await listings.LookupAsync("País"));
        EditorType.ItemsSource = _customerTypes.Select(item => item.Label).ToList();
        EditorPrice.ItemsSource = _priceTypes.Select(item => item.Label).ToList();
        EditorCountry.ItemsSource = _countries.Select(item => item.Label).ToList();
    }

    private static void SelectLookup(ComboBox box, IReadOnlyList<LookupOption> items, Guid? id, string? label = null)
    {
        var list = items.ToList();
        var index = id is Guid value && value != Guid.Empty
            ? list.FindIndex(item => item.Id == value)
            : -1;
        if (index < 0 && string.IsNullOrWhiteSpace(label) == false)
        {
            // Meta = ISO Code2 (ex. AO) quando GetCompanyAddress devolve o código em vez do nome.
            index = list.FindIndex(item =>
                string.Equals(item.Meta, label, StringComparison.OrdinalIgnoreCase));
            if (index < 0)
            {
                index = list.FindIndex(item =>
                    item.Label.Contains(label, StringComparison.OrdinalIgnoreCase));
            }
        }

        box.SelectedIndex = index >= 0 ? index : (list.Count > 0 ? 0 : -1);
    }

    private void OnCustomerEditorCancel(object? sender, RoutedEventArgs e) => CustomerEditor.IsVisible = false;

    private async void OnCustomerViesClick(object? sender, RoutedEventArgs e) => await CompleteCustomerVatAsync(force: true);

    private async void OnCustomerPostalClick(object? sender, RoutedEventArgs e) => await CompleteCustomerPostalAsync(force: true);

    private async void OnCustomerPostalLostFocus(object? sender, RoutedEventArgs e) => await CompleteCustomerPostalAsync(force: false);

    private async Task<IReadOnlyList<PostalLocalityMatch>> SearchEditorPostalAsync(string term)
    {
        var countryId = LookupId(EditorCountry, _countries);
        if (countryId is null || countryId == Guid.Empty)
        {
            return [];
        }

        var listing = AppComposition.Services?.GetService<IBackOfficeListingService>();
        if (listing is null)
        {
            return [];
        }

        return await listing.SearchPostalLocalitiesAsync(countryId.Value, term, 12);
    }

    private void ApplyEditorPostal(PostalLocalityMatch match)
    {
        var wasFilling = _filling;
        _filling = true;
        PostalZipSuggest.Apply(match, EditorZip, EditorAddress, EditorLocality, EditorCity);
        EditorError.Text = string.Empty;
        _filling = wasFilling;
    }

    private void AttachCompanyPostal(TextBox postal, TextBox? address, TextBox? city = null, TextBox? region = null)
    {
        if (postal.Parent is not Panel host)
        {
            return;
        }

        void ApplyMatch(PostalLocalityMatch match) => PostalZipSuggest.Apply(match, postal, address, null, city, region);
        PostalZipSuggest.Attach(postal, host, PostalZipSuggest.SearchCompanyAsync, ApplyMatch);
        if (address?.Parent is Panel addressHost)
        {
            PostalZipSuggest.Attach(address, addressHost, PostalZipSuggest.SearchCompanyAsync, ApplyMatch);
        }

        if (city?.Parent is Panel cityHost)
        {
            PostalZipSuggest.Attach(city, cityHost, PostalZipSuggest.SearchCompanyAsync, ApplyMatch);
        }
    }

    private async Task CompleteCustomerPostalAsync(bool force)
    {
        if (CustomerEditor.IsVisible == false || _filling || PostalZipSuggest.IgnoreLostFocus)
        {
            return;
        }

        var zip = EditorZip.Text?.Trim() ?? string.Empty;
        if (zip.Length < 2)
        {
            if (force)
            {
                EditorError.Text = "Indique o código-postal.";
            }

            return;
        }

        var countryId = LookupId(EditorCountry, _countries);
        if (countryId is null || countryId == Guid.Empty)
        {
            if (force)
            {
                EditorError.Text = "Selecione o país antes de procurar o código-postal.";
            }

            return;
        }

        var services = AppComposition.Services;
        var listing = services?.GetService<IBackOfficeListingService>();
        if (listing is null)
        {
            return;
        }

        var trigger = force ? PostalSearchTrigger.Explicit : PostalSearchTrigger.AutoComplete;
        var matches = await listing.SearchPostalLocalitiesAsync(countryId.Value, zip, trigger: trigger);

        if (PostalLocalitySelection.ShouldOfferPicker(matches, zip, force)
            && EditorZip.Parent is Panel zipHost)
        {
            PostalZipSuggest.ShowSuggestions(EditorZip, zipHost, matches, ApplyEditorPostal);
            return;
        }

        var match = PostalLocalitySelection.ChooseForAutoFill(matches, zip, force);
        if (match is null)
        {
            return;
        }

        ApplyEditorPostal(match);
        if (force && string.IsNullOrWhiteSpace(match.Locality) == false)
        {
            EditorError.Text = "Localidade preenchida a partir do código-postal.";
        }
    }

    private async Task CompleteCustomerVatAsync(bool force)
    {
        if (CustomerEditor.IsVisible == false || _filling)
        {
            return;
        }

        // Same lock order as EntityListing.CompleteVatAsync: never hold _vatBusy while
        // awaiting the preference check, or the lupa Click is swallowed by LostFocus.
        if (force == false)
        {
            if (_vatBusy)
            {
                return;
            }

            if (await CustomerVatAutocompleteEnabledAsync() == false)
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
            var fiscalNumber = EditorFiscal.Text?.Trim() ?? string.Empty;
            if (fiscalNumber.Length < 3)
            {
                return;
            }

            var info = await EuropeanVatLookup.FindAsync(CustomerCountryCode(), fiscalNumber);
            if (info is null)
            {
                EditorError.Text = "NIF não encontrado no VIES.";
                return;
            }

            EditorName.Text = info.Name;
            EditorAddress.Text = info.Address;
            EditorCity.Text = info.City;
            EditorZip.Text = info.ZipCode;
            EditorLocality.Text = info.Locality;
            EditorError.Text = "Dados preenchidos a partir do VIES.";
        }
        finally
        {
            _vatBusy = false;
        }
    }

    private async Task<bool> CustomerVatAutocompleteEnabledAsync()
    {
        if (_vatAutocomplete is bool cached)
        {
            return cached;
        }

        var services = AppComposition.Services;
        var listing = services?.GetService<IBackOfficeListingService>();
        if (listing is null)
        {
            _vatAutocomplete = true;
            return true;
        }

        try
        {
            var snapshot = await listing.QueryAsync("Parâmetros de Sistema");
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

    private string CustomerCountryCode()
    {
        var index = EditorCountry.SelectedIndex;
        if (index >= 0 && index < _countries.Count && string.IsNullOrWhiteSpace(_countries[index].Meta) == false)
        {
            return _countries[index].Meta!;
        }

        var name = CultureInfo.CurrentUICulture.Name;
        var split = name.IndexOf('-');
        return split > 0 ? name[(split + 1)..] : "PT";
    }

    private async void OnCustomerEditorOk(object? sender, RoutedEventArgs e)
    {
        if (decimal.TryParse(EditorDiscount.Text, NumberStyles.Number, CultureInfo.CurrentCulture, out var discount) == false
            && decimal.TryParse(EditorDiscount.Text, NumberStyles.Number, CultureInfo.InvariantCulture, out discount) == false)
        {
            EditorError.Text = "O desconto é inválido.";
            return;
        }

        var customerFields = new Dictionary<string, string>
        {
            ["Name"] = EditorName.Text?.Trim() ?? string.Empty,
            ["FiscalNumber"] = EditorFiscal.Text?.Trim() ?? string.Empty,
            ["CardNumber"] = EditorCard.Text?.Trim() ?? string.Empty,
            ["Discount"] = EditorDiscount.Text?.Trim() ?? string.Empty,
            ["Address"] = EditorAddress.Text?.Trim() ?? string.Empty,
            ["Locality"] = EditorLocality.Text?.Trim() ?? string.Empty,
            ["ZipCode"] = EditorZip.Text?.Trim() ?? string.Empty,
            ["City"] = EditorCity.Text?.Trim() ?? string.Empty,
            ["Phone"] = EditorPhone.Text?.Trim() ?? string.Empty,
            ["Email"] = EditorEmail.Text?.Trim() ?? string.Empty
        };
        var invalidCustomer = GtkFormRules.Validate("Clientes", customerFields);
        if (invalidCustomer is not null)
        {
            EditorError.Text = invalidCustomer;
            return;
        }

        var typeId = LookupId(EditorType, _customerTypes);
        var priceId = LookupId(EditorPrice, _priceTypes);
        var countryId = LookupId(EditorCountry, _countries);
        if (typeId is null)
        {
            EditorError.Text = "Não há tipos de cliente na API.";
            return;
        }

        if (priceId is null)
        {
            EditorError.Text = "Não há tipos de preço na API.";
            return;
        }

        if (countryId is null)
        {
            EditorError.Text = "Não há países na API.";
            return;
        }

        var services = AppComposition.Services;
        if (services is null)
        {
            return;
        }

        var saved = await services.GetRequiredService<IBackOfficeListingService>().SaveAsync(
            "Clientes",
            _editorCustomerId,
            new Dictionary<string, string>
            {
                ["Name"] = customerFields["Name"],
                ["FiscalNumber"] = customerFields["FiscalNumber"],
                ["CardNumber"] = customerFields["CardNumber"],
                ["Discount"] = discount.ToString(CultureInfo.InvariantCulture),
                ["Address"] = customerFields["Address"],
                ["Locality"] = customerFields["Locality"],
                ["ZipCode"] = customerFields["ZipCode"],
                ["City"] = customerFields["City"],
                ["Phone"] = customerFields["Phone"],
                ["Email"] = customerFields["Email"],
                ["Notes"] = EditorNotes.Text?.Trim() ?? string.Empty,
                ["CustomerTypeId"] = typeId.Value.ToString(),
                ["PriceTypeId"] = priceId.Value.ToString(),
                ["CountryId"] = countryId.Value.ToString()
            });
        if (saved.Succeeded == false)
        {
            EditorError.Text = saved.Error ?? "Não foi possível gravar o cliente.";
            return;
        }

        services.GetService<PosCustomerService>()?.InvalidateSearch();
        PosCustomer? customer = null;
        if (saved.Id != Guid.Empty)
        {
            try
            {
                customer = await services.GetRequiredService<IPosCustomerService>().FindAsync(saved.Id);
            }
            catch (Exception)
            {
                customer = null;
            }
        }

        customer ??= saved.Id == Guid.Empty
            ? null
            : new PosCustomer(
                saved.Id,
                customerFields["Name"],
                customerFields["FiscalNumber"],
                customerFields["CardNumber"],
                discount,
                customerFields["Address"],
                customerFields["Locality"],
                customerFields["ZipCode"],
                customerFields["City"],
                "Portugal",
                false,
                customerFields["Phone"],
                customerFields["Email"],
                EditorNotes.Text?.Trim());
        if (customer is null)
        {
            EditorError.Text = "O cliente foi gravado, mas não foi possível selecioná-lo.";
            return;
        }

        ShowCustomer(customer);
        CustomerEditor.IsVisible = false;
    }

    private static Guid? LookupId(ComboBox box, IReadOnlyList<LookupOption> items)
    {
        var index = box.SelectedIndex;
        return index >= 0 && index < items.Count ? items[index].Id : null;
    }

    private async Task LoadCompanyMarksAsync()
    {
        var services = AppComposition.Services;
        if (services is null)
        {
            return;
        }

        try
        {
            _companyMarks = await services.GetRequiredService<ICompanyFiscalMarkService>().LoadAsync();
        }
        catch
        {
            _companyMarks = CompanyFiscalMarkState.None;
        }
    }

    private async void OnIssueClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            await IssueAsync(draft: DraftBox.IsChecked == true, close: true);
        }
        catch (Exception exception)
        {
            ShowDocumentError(exception.Message);
        }
    }

    private async Task IssueAsync(bool draft, bool close)
    {
        var type = SelectedType();
        var services = AppComposition.Services;
        if (type is null || services is null)
        {
            return;
        }

        if (IsVatOnlyNote && draft && close)
        {
            ShowDocumentError("Uma nota só de IVA não pode ser guardada como rascunho. Use a pré-visualização.");
            return;
        }

        if (RefuseVatOnlyNote(type.Acronym))
        {
            return;
        }

        if (_lines.Count == 0)
        {
            ShowDocumentError("Adicione artigos ao documento.");
            return;
        }

        if (draft == false
            && IsVatOnlyNote == false
            && _lines.Any(line => line.VatPercentage == 0m
                && (line.VatExemptionId is null || line.VatExemptionId == Guid.Empty)))
        {
            ShowDocumentError("Há linhas com IVA a 0% sem motivo de isenção. Edite a linha e indique o motivo.");
            return;
        }

        var transport = RequiresTransport();
        if (transport && draft == false)
        {
            var countries = await services.GetRequiredService<IPosDocumentService>().ListCountryPostalRulesAsync();
            var transportError = PosDocumentRules.ValidateTransport(ReadDestination(), ReadOrigin(), countries);
            if (transportError is not null)
            {
                ShowDocumentError(transportError);
                TransportOverlay.IsVisible = true;
                RefreshTransportDates(notify: false);
                return;
            }

            var customerError = _customer is null
                ? null
                : PosDocumentRules.ValidateTransportCustomer(EffectiveCustomerCity());
            if (customerError is not null)
            {
                ShowDocumentError(customerError);
                return;
            }
        }

        var invoiceRefusal = PosDocumentRules.RefuseFinalConsumerInvoice(type.Acronym, CustomerName.Text, CustomerFiscal.Text);
        if (invoiceRefusal is null && _customerIsFinal && _customerId is not null)
        {
            invoiceRefusal = PosDocumentRules.RefuseFinalConsumerInvoice(
                type.Acronym,
                PosDocumentRules.FinalConsumerName,
                CustomerFiscal.Text);
        }

        if (invoiceRefusal is not null)
        {
            ShowDocumentError(FinalConsumerInvoiceMessage());
            return;
        }

        if (_customerId is not Guid customerId)
        {
            ShowDocumentError("Escolha ou crie um cliente.");
            return;
        }

        if (draft == false
            && PosDocumentRules.RequiresNamedCustomer(type.Acronym)
            && (_customerIsFinal || string.IsNullOrWhiteSpace(CustomerName.Text) || string.IsNullOrWhiteSpace(CustomerFiscal.Text)))
        {
            ShowDocumentError(FinalConsumerInvoiceMessage());
            return;
        }

        if (draft == false
            && PosDocumentRules.RequiresPaymentCondition(type.Acronym)
            && SelectedId(PaymentBox) is null)
        {
            ShowDocumentError("Indique as condições de pagamento.");
            PaymentBox.IsEnabled = true;
            PaymentBox.Focus();
            return;
        }

        if (draft == false)
        {
            var paymentError = ValidatePaymentMethodsForIssue();
            if (paymentError is not null)
            {
                ShowDocumentError(paymentError);
                return;
            }
        }

        if (draft == false
            && PosDocumentRules.RequiresSourceDocument(type.Acronym)
            && ListingFilters.SelectedDocumentId(OriginBox) is null)
        {
            ShowDocumentError("Indique o documento de origem.");
            OriginBox.Focus();
            return;
        }

        if (draft == false
            && PosDocumentRules.IsCreditNote(type.Acronym)
            && string.IsNullOrWhiteSpace(ReadDocumentNotes()))
        {
            ShowDocumentError("Indique o motivo da nota de crédito.");
            NotesBox.Focus();
            return;
        }

        var paymentMethods = BuildPaymentMethods();
        if (draft == false && paymentMethods.Count > 0)
        {
            var configuration = services.GetService<Microsoft.Extensions.Configuration.IConfiguration>();
            var module = configuration?["DatabaseSettings:Module"];
            var angola = services.GetService<ISystemInformationService>()?.IsAngola() == true;
            var total = DocumentGrossTotal();
            var context = new PosDocumentRules.SettledSaleContext(
                module,
                total,
                angola,
                _companyMarks.RegimeArtigo53,
                _companyMarks.VendedorAmbulante,
                PosDocumentRules.AllLinesAreProducts(_lines.Select(line => line.ClassAcronym)),
                PosDocumentRules.ResolveBuyerFiscalNumberForCap(
                    CustomerFiscal.Text,
                    _customerIsFinal,
                    _customerIsFinal ? null : CustomerFiscal.Text));
            if (string.Equals(type.Acronym, "FS", StringComparison.OrdinalIgnoreCase)
                && PosDocumentRules.CanIssueSimplifiedInvoice(context) == false)
            {
                ShowDocumentError("A fatura simplificada não cabe neste total para o modo e o cliente indicados.");
                return;
            }

            var buyerError = PosDocumentRules.ValidateCompanyBuyerForSettledSale(
                context,
                CustomerName.Text,
                _customer?.Address,
                CustomerFiscal.Text,
                _customerIsFinal);
            if (buyerError is not null
                && string.Equals(PosDocumentRules.ResolveSettledSaleDocumentType(context), "FR", StringComparison.OrdinalIgnoreCase))
            {
                ShowDocumentError(buyerError);
                return;
            }
        }

        var documents = services.GetRequiredService<IPosDocumentService>();
        if (close == false && _previewDraftId is Guid previous)
        {
            await documents.DeleteDraftAsync(previous);
            _previewDraftId = null;
            DocumentListingRefresh.NotifyChanged(this);
        }

        var saleLines = ReadSaleLines();
        var header = new PosDocumentHeader
        {
            PaymentConditionId = SelectedId(PaymentBox),
            CurrencyId = SelectedId(CurrencyBox),
            ParentDocumentId = ListingFilters.SelectedDocumentId(OriginBox),
            PaymentMethods = paymentMethods.Count > 0 ? paymentMethods : null,
            Notes = ReadDocumentNotes(),
            IsDraft = draft,
            ShipTo = transport ? ReadDestination() : null,
            ShipFrom = transport ? ReadOrigin() : null,
            CustomerAddress = ReadCustomerAddress()
        };
        var issued = await documents.IssueDocumentAsync(type.Acronym, customerId, saleLines, header);
        if (issued.Succeeded == false || issued.DocumentId == Guid.Empty)
        {
            if (draft)
            {
                // Cloud: drafts must live on the API — never fall back to local-drafts.json.
                // A local draft keeps articles only, so it cannot hold a VAT-only note either.
                if (IsCloudMode() || IsVatOnlyNote)
                {
                    ShowDocumentError(issued.Error ?? "Não foi possível gravar o rascunho na API.");
                    return;
                }

                var draftId = SaveLocalDraft(type, customerId, DocumentGrossTotal());
                _previewDraftId = draftId;
                DocumentListingRefresh.NotifyChanged(this);
                if (close == false)
                {
                    var preview = await WriteLocalPreviewAsync(documents);
                    if (preview is not null && PreviewRequested is not null)
                    {
                        ClearDocumentError();
                        await PreviewRequested(preview, "Pré-visualização", null);
                    }

                    return;
                }

                ClearDocumentError();
                _closed?.TrySetResult(true);
                return;
            }

            if (close == false && SeriesNotCommunicated(issued.Error))
            {
                var preview = await WriteLocalPreviewAsync(documents);
                if (preview is not null && PreviewRequested is not null)
                {
                    ClearDocumentError();
                    await PreviewRequested(preview, "Pré-visualização", null);
                    return;
                }
            }

            ShowDocumentError(issued.Error ?? "Não foi possível emitir o documento.");
            return;
        }

        if (_previewDraftId is Guid previousLocal)
        {
            LocalDraftStore.Delete(previousLocal);
        }

        if (_seedDraftId is Guid seededLocal)
        {
            LocalDraftStore.Delete(seededLocal);
        }

        if (close && _previewDraftId is Guid leftover && leftover != issued.DocumentId)
        {
            await documents.DeleteDraftAsync(leftover);
            _previewDraftId = null;
        }

        if (close == false)
        {
            _previewDraftId = issued.DocumentId;
        }

        DocumentListingRefresh.NotifyChanged(this);
        var path = await documents.CreateA4FileAsync(issued.DocumentId);
        if (close)
        {
            CreatedPdfPath = path;
            CreatedPdfTitle = issued.Number;
            CreatedDocumentId = issued.DocumentId;
            CreatedDocumentType = draft ? null : type.Acronym;
            _closed?.TrySetResult(true);
            return;
        }

        ClearDocumentError();
        if (path is not null && PreviewRequested is not null)
        {
            await PreviewRequested(path, "Pré-visualização", issued.DocumentId);
        }
    }

    private void OnDraftChanged(object? sender, RoutedEventArgs e)
    {
        RefreshIssueLabel();
    }

    private void RefreshIssueLabel()
    {
        if (DraftBox.IsChecked == true)
        {
            IssueLabel.Text = "Gravar";
            return;
        }

        var originId = ListingFilters.SelectedDocumentId(OriginBox);
        var originType = originId is Guid id
            ? _documents.FirstOrDefault(item => item.Id == id)?.Code
            : null;
        IssueLabel.Text = PosDocumentRules.IsCreditNote(SelectedType()?.Acronym)
            && PosDocumentRules.CreditNoteUsesTicket(originType)
            ? "Emitir talão"
            : "Emitir A4";
    }

    private Guid SaveLocalDraft(PosDocumentTypeOption type, Guid customerId, decimal total)
    {
        var existing = _previewDraftId ?? _seedDraftId;
        var kept = existing is Guid id && LocalDraftStore.Find(id) is not null ? id : Guid.Empty;
        var transport = RequiresTransport();
        return LocalDraftStore.Save(new StoredDraft
        {
            Id = kept,
            Acronym = type.Acronym,
            CustomerId = customerId,
            CustomerName = CustomerName.Text?.Trim() ?? string.Empty,
            FiscalNumber = CustomerFiscal.Text?.Trim() ?? string.Empty,
            Notes = NotesBox.Text,
            PaymentConditionId = SelectedId(PaymentBox),
            CurrencyId = SelectedId(CurrencyBox),
            ParentDocumentId = ListingFilters.SelectedDocumentId(OriginBox),
            Total = total,
            ShipTo = transport ? ReadDestination() : null,
            ShipFrom = transport ? ReadOrigin() : null,
            Lines = _lines.Select(line => new StoredDraftLine
            {
                ArticleId = line.ArticleId,
                Code = line.Code,
                Designation = line.Designation,
                Quantity = line.Quantity,
                Price = line.NetUnitPrice,
                Discount = line.Discount,
                VatRateId = line.VatRateId,
                VatPercentage = line.VatPercentage,
                PriceIncludesVat = line.PriceIncludesVat,
                VatExemptionId = line.VatExemptionId,
                Notes = line.Notes,
                SerialNumber = line.SerialNumber
            }).ToList()
        });
    }

    private static bool IsCloudMode()
    {
        var configuration = AppComposition.Services?.GetService<Microsoft.Extensions.Configuration.IConfiguration>();
        return bool.TryParse(configuration?["DatabaseSettings:UseCloud"], out var useCloud) && useCloud;
    }

    private static void SelectId(ComboBox box, Guid? id)
    {
        if (id is null || id == Guid.Empty || box.ItemsSource is not IEnumerable<PosLookupItem> items)
        {
            return;
        }

        var match = items.FirstOrDefault(item => item.Id == id);
        if (match is not null)
        {
            box.SelectedItem = match;
        }
    }

    private static void SelectDocumentId(AutoCompleteBox box, Guid? id)
    {
        if (box.ItemsSource is not IEnumerable<PosLookupItem> items)
        {
            return;
        }

        if (id is null || id == Guid.Empty)
        {
            ListingFilters.SelectDocument(box, items.FirstOrDefault(item => item.Id == Guid.Empty));
            return;
        }

        var match = items.FirstOrDefault(item => item.Id == id);
        if (match is not null)
        {
            ListingFilters.SelectDocument(box, match);
        }
    }

    private static void ApplyStoredShip(
        PosShipAddress? address,
        TextBox addressBox,
        TextBox region,
        TextBox postal,
        TextBox city,
        TextBox country,
        CalendarDatePicker date,
        TimePicker time)
    {
        if (address is null)
        {
            return;
        }

        FillShip(addressBox, region, postal, city, country, address.Address, address.Region, address.PostalCode, address.City, address.Country);
        if (DateTime.TryParse(address.When, out var when))
        {
            SetWhen(date, time, when);
        }
    }

    private static bool SeriesNotCommunicated(string? message)
    {
        return message?.Contains("não foi comunicada", StringComparison.OrdinalIgnoreCase) == true;
    }

    private async Task<string?> WriteLocalPreviewAsync(IPosDocumentService documents)
    {
        var type = SelectedType();
        if (type is null)
        {
            return null;
        }

        var company = await documents.GetCompanyInformationAsync();
        var currency = CurrencyBox.SelectedItem is PosLookupItem selected ? selected.Code : "EUR";
        var transport = RequiresTransport();
        return DocumentPreviewFile.Write(new DocumentPreview
        {
            Acronym = type.Acronym,
            TypeName = type.Designation,
            CustomerName = CustomerName.Text ?? string.Empty,
            FiscalNumber = CustomerFiscal.Text ?? string.Empty,
            Address = _customer?.Address,
            City = _customer?.City,
            PostalCode = _customer?.ZipCode,
            Country = _customer?.Country,
            Notes = ReadDocumentNotes(),
            PaymentCondition = PaymentBox.SelectedItem?.ToString(),
            Currency = string.IsNullOrWhiteSpace(currency) ? "EUR" : currency,
            Company = company,
            CompanyAddress = company.Address,
            CompanyCity = company.City,
            CompanyPostalCode = company.PostalCode,
            CompanyCountry = company.CountryCode2,
            ShipTo = transport ? PosDocumentRules.ToAddress(ReadDestination()) : null,
            ShipFrom = transport ? PosDocumentRules.ToAddress(ReadOrigin()) : null,
            Lines = IsVatOnlyNote
                ? VatCorrections.Lines.Where(line => line.Correction != 0).Select(line => new DocumentPreviewLine
                {
                    Code = line.Code,
                    Designation = line.Designation,
                    Quantity = VatOnlyNote.DeclaredQuantity,
                    VatPercentage = line.DeclaredRate,
                    VatOnlyAmount = Math.Abs(line.Correction),
                    ArticleNotes = ArticleNotes(line.ArticleId)
                }).ToList()
                : _lines.Select(line =>
            {
                var totals = NewDocumentLine.Totals(line.PriceIncludesVat, line.Price, line.Quantity, line.Discount, line.VatPercentage);
                return new DocumentPreviewLine
                {
                    Code = line.Code,
                    Designation = string.IsNullOrWhiteSpace(line.SerialNumber)
                        ? line.Designation
                        : line.Designation + "  SN " + line.SerialNumber,
                    Quantity = line.Quantity,
                    NetUnitPrice = line.NetUnitPrice,
                    ShelfUnitPrice = line.Price,
                    PriceIncludesVat = line.PriceIncludesVat,
                    Discount = line.Discount,
                    VatPercentage = line.VatPercentage,
                    TotalNet = totals.Net,
                    TotalFinal = totals.Gross,
                    Notes = line.Notes,
                    ArticleNotes = ArticleNotes(line.ArticleId)
                };
            }).ToList()
        });
    }

    private string? ArticleNotes(Guid articleId) =>
        _catalog.FirstOrDefault(item => item.Article.Id == articleId)?.Article.Notes;

    private bool RequiresTransport()
    {
        var acronym = SelectedType()?.Acronym;
        return PosDocumentRules.IsWayBill(acronym)
            || (PosDocumentRules.SupportsOptionalTransport(acronym) && TransportBox.IsChecked == true);
    }

    private void OnUseCustomerAddress(object? sender, RoutedEventArgs e)
    {
        if (_customer is null || _customer.IsFinalConsumer || string.IsNullOrWhiteSpace(_customer.Address))
        {
            ShowDocumentError("O cliente selecionado não tem morada.");
            return;
        }

        ApplyCustomerAddress();
        ClearDocumentError();
    }

    private void OnUseCompanyAddress(object? sender, RoutedEventArgs e)
    {
        FillShip(
            FromAddress,
            FromRegion,
            FromPostal,
            FromCity,
            FromCountry,
            string.IsNullOrWhiteSpace(_company.Address) ? PosDocumentRules.Unknown : _company.Address,
            PosDocumentRules.Unknown,
            string.IsNullOrWhiteSpace(_company.PostalCode) ? "0000-000" : _company.PostalCode,
            string.IsNullOrWhiteSpace(_company.City) ? PosDocumentRules.Unknown : _company.City,
            string.IsNullOrWhiteSpace(_company.Country) ? "Portugal" : _company.Country);
        ClearDocumentError();
    }

    private void OnCopyDestinationToOrigin(object? sender, RoutedEventArgs e)
    {
        CopyShip(ToAddress, ToRegion, ToPostal, ToCity, ToCountry, ToDate, ToTime, FromAddress, FromRegion, FromPostal, FromCity, FromCountry, FromDate, FromTime);
    }

    private void OnCopyOriginToDestination(object? sender, RoutedEventArgs e)
    {
        CopyShip(FromAddress, FromRegion, FromPostal, FromCity, FromCountry, FromDate, FromTime, ToAddress, ToRegion, ToPostal, ToCity, ToCountry, ToDate, ToTime);
    }

    private void ApplyCustomerAddress()
    {
        if (_customer is null)
        {
            return;
        }

        FillShip(
            ToAddress,
            ToRegion,
            ToPostal,
            ToCity,
            ToCountry,
            _customer.Address ?? string.Empty,
            string.IsNullOrWhiteSpace(_customer.Locality) ? PosDocumentRules.Unknown : _customer.Locality,
            string.IsNullOrWhiteSpace(_customer.ZipCode) ? "0000-000" : _customer.ZipCode,
            string.IsNullOrWhiteSpace(_customer.City) ? PosDocumentRules.Unknown : _customer.City,
            string.IsNullOrWhiteSpace(_customer.Country) ? "Portugal" : _customer.Country);
    }

    private static void CopyShip(
        TextBox fromAddress,
        TextBox fromRegion,
        TextBox fromPostal,
        TextBox fromCity,
        TextBox fromCountry,
        CalendarDatePicker fromDate,
        TimePicker fromTime,
        TextBox toAddress,
        TextBox toRegion,
        TextBox toPostal,
        TextBox toCity,
        TextBox toCountry,
        CalendarDatePicker toDate,
        TimePicker toTime)
    {
        FillShip(toAddress, toRegion, toPostal, toCity, toCountry, fromAddress.Text, fromRegion.Text, fromPostal.Text, fromCity.Text, fromCountry.Text);
        toDate.SelectedDate = fromDate.SelectedDate;
        toTime.SelectedTime = fromTime.SelectedTime;
    }

    private static void FillShip(TextBox address, TextBox region, TextBox postal, TextBox city, TextBox country, string? addressText, string? regionText, string? postalText, string? cityText, string? countryText)
    {
        address.Text = addressText ?? string.Empty;
        region.Text = regionText ?? string.Empty;
        postal.Text = postalText ?? string.Empty;
        city.Text = cityText ?? string.Empty;
        country.Text = countryText ?? string.Empty;
    }

    private static void SetWhen(CalendarDatePicker date, TimePicker time, DateTime value)
    {
        date.SelectedDate = value.Date;
        time.SelectedTime = value.TimeOfDay;
    }

    private static string FormatWhen(CalendarDatePicker date, TimePicker time)
    {
        var day = date.SelectedDate?.Date ?? DateTime.Today;
        var clock = time.SelectedTime ?? TimeSpan.Zero;
        return day.Add(clock).ToString("yyyy-MM-ddTHH:mm:ss");
    }

    private PosShipAddress ReadDestination()
    {
        return ReadShip(ToAddress, ToRegion, ToPostal, ToCity, ToCountry, ToDate, ToTime);
    }

    private PosShipAddress ReadOrigin()
    {
        return ReadShip(FromAddress, FromRegion, FromPostal, FromCity, FromCountry, FromDate, FromTime);
    }

    private static PosShipAddress ReadShip(TextBox address, TextBox region, TextBox postal, TextBox city, TextBox country, CalendarDatePicker date, TimePicker time)
    {
        return new PosShipAddress
        {
            Address = address.Text,
            Region = region.Text,
            PostalCode = postal.Text,
            City = city.Text,
            Country = country.Text,
            When = FormatWhen(date, time)
        };
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e)
    {
        _closed?.TrySetResult(false);
    }

    private PosDocumentTypeOption? SelectedType()
    {
        var index = TypeBox.SelectedIndex;
        return index >= 0 && index < _types.Count ? _types[index] : null;
    }

    private sealed class CatalogChoice
    {
        public CatalogChoice(PosArticle article, string family)
        {
            Article = article;
            Family = family;
            SearchText = $"{article.Code} {article.Designation} {article.Text} {family}";
        }

        public PosArticle Article { get; }

        public string Code => Article.Code;

        public string Designation => Article.Designation;

        public string Family { get; }

        public string SearchText { get; }
    }

    private sealed class LineSnapshot
    {
        public required string Code { get; init; }

        public required string Designation { get; init; }

        public required string Family { get; init; }

        public decimal Price { get; init; }

        public decimal Quantity { get; init; }

        public decimal Discount { get; init; }

        public Guid VatRateId { get; init; }

        public Guid? VatExemptionId { get; init; }

        public string? Notes { get; init; }

        public string? SerialNumber { get; init; }

        public static LineSnapshot From(NewDocumentLine line)
        {
            return new LineSnapshot
            {
                Code = line.Code,
                Designation = line.Designation,
                Family = line.Family,
                Price = line.Price,
                Quantity = line.Quantity,
                Discount = line.Discount,
                VatRateId = line.VatRateId,
                VatExemptionId = line.VatExemptionId,
                Notes = line.Notes,
                SerialNumber = line.SerialNumber
            };
        }
    }

    private sealed class NewDocumentLine
    {
        public NewDocumentLine(PosArticle article, string family)
        {
            ClassAcronym = article.ClassAcronym;
            ArticleId = article.Id;
            VatRateId = article.VatRateId;
            VatExemptionId = article.VatPercentage == 0m ? article.VatExemptionReasonId : null;
            Code = article.Code;
            Designation = article.Designation;
            Family = family;
            Quantity = article.QuantityStep;
            Price = article.CatalogPrice;
            Discount = article.Discount;
            PriceIncludesVat = article.PriceIncludesVat;
            VatPercentage = article.VatPercentage;
            RecalculateNet();
        }

        public NewDocumentLine(PosArticle article, string family, string serialNumber)
            : this(article, family)
        {
            Quantity = 1;
            SerialNumber = serialNumber.Trim();
        }

        private NewDocumentLine(PosCopiedLine line, string family, decimal documentDiscount, Guid? articleExemptionId)
        {
            ClassAcronym = PosDocumentRules.ProductsClassAcronym;
            ArticleId = line.ArticleId;
            VatRateId = line.VatRateId;
            // Se o rascunho não trouxer o motivo, usa o motivo do artigo quando o IVA é 0%.
            var storedExemption = line.VatExemptionId is Guid stored && stored != Guid.Empty ? stored : articleExemptionId;
            VatExemptionId = line.VatPercentage == 0m ? storedExemption : null;
            Code = line.Code;
            Designation = line.Designation;
            Family = family;
            Quantity = line.Quantity;
            Discount = DocumentLineCalculator.ExtractLineDiscount(line.Discount, documentDiscount);
            VatPercentage = line.VatPercentage;
            SerialNumber = line.SerialNumber;
            Notes = line.Notes;
            var prices = DocumentReopenedLinePrice.FromStoredNet(line.Price, line.VatPercentage, line.PriceIncludesVat);
            PriceIncludesVat = prices.PriceIncludesVat;
            Price = prices.UnitPrice;
            NetUnitPrice = prices.NetUnitPrice;
        }

        /// <summary>Keeps the price on the bill, so the document has the same total.</summary>
        public static NewDocumentLine FromBill(PosTicketLine line, string family, decimal customerDiscount, Guid? articleExemptionId)
        {
            var copy = new NewDocumentLine(
                new PosCopiedLine(
                    line.ArticleId,
                    line.Code,
                    line.Designation,
                    line.Quantity,
                    line.NetUnitPrice,
                    PosDocumentRules.CombineDiscounts(line.Discount, customerDiscount),
                    line.VatRateId,
                    line.VatPercentage,
                    line.PriceIncludesVat),
                family,
                documentDiscount: 0m,
                articleExemptionId)
            {
                ClassAcronym = line.ClassAcronym
            };
            copy.Price = copy.PriceIncludesVat ? line.DisplayUnitPrice : line.NetUnitPrice;
            copy.RecalculateNet();
            return copy;
        }

        public static NewDocumentLine FromCopy(PosCopiedLine line, string family, decimal documentDiscount, Guid? articleExemptionId = null)
        {
            return new NewDocumentLine(line, family, documentDiscount, articleExemptionId);
        }

        public Guid ArticleId { get; }

        public string ClassAcronym { get; private init; }

        public Guid VatRateId { get; private set; }

        public Guid? VatExemptionId { get; private set; }

        public string Code { get; }

        public string Designation { get; private set; }

        public string Family { get; }

        public decimal Quantity { get; private set; }

        public decimal Price { get; private set; }

        public decimal Discount { get; private set; }

        public decimal NetUnitPrice { get; private set; }

        public bool PriceIncludesVat { get; }

        public decimal VatPercentage { get; private set; }

        public string? Notes { get; private set; }

        public string? SerialNumber { get; private set; }

        public string SerialText => SerialNumber ?? string.Empty;

        public string HoverText => string.IsNullOrWhiteSpace(SerialNumber)
            ? Designation
            : Designation + Environment.NewLine + SerialNumber;

        /// <summary>As the document adds them, before rounding the total.</summary>
        public DocumentLineTotals DocumentTotals => Calculate(PriceIncludesVat, Price, Quantity, Discount, VatPercentage);

        public decimal GrossTotal => Totals(PriceIncludesVat, Price, Quantity, Discount, VatPercentage).Gross;

        public decimal NetTotal => Totals(PriceIncludesVat, Price, Quantity, Discount, VatPercentage).Net;

        public string QuantityText => Quantity.ToString("0.##");

        public string PriceText => Price.ToString("N2");

        public string NetPriceText => NetUnitPrice.ToString("N2");

        public string DiscountText => Discount.ToString("0.##");

        public string TotalWithoutDiscountText => Totals(PriceIncludesVat, Price, Quantity, 0, VatPercentage).Gross.ToString("N2");

        public string TotalText => GrossTotal.ToString("N2");

        public void IncreaseQuantity(decimal step)
        {
            if (string.IsNullOrWhiteSpace(SerialNumber) == false)
            {
                return;
            }

            Quantity += step > 0 ? step : 1m;
        }

        public void Apply(
            string designation,
            decimal price,
            decimal quantity,
            decimal discount,
            Guid vatRateId,
            decimal vatPercentage,
            string? notes,
            string? serialNumber,
            Guid? vatExemptionId)
        {
            Designation = string.IsNullOrWhiteSpace(designation) ? Designation : designation;
            Price = price;
            Quantity = quantity;
            Discount = discount;
            VatRateId = vatRateId;
            VatPercentage = vatPercentage;
            VatExemptionId = vatPercentage == 0m ? vatExemptionId : null;
            Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();
            SerialNumber = string.IsNullOrWhiteSpace(serialNumber) ? null : serialNumber.Trim();
            RecalculateNet();
        }

        public static (decimal Net, decimal Gross) Totals(bool priceIncludesVat, decimal price, decimal quantity, decimal discount, decimal vatPercentage)
        {
            var totals = Calculate(priceIncludesVat, price, quantity, discount, vatPercentage);
            return (totals.TotalNet, totals.TotalFinal.Round());
        }

        private static DocumentLineTotals Calculate(bool priceIncludesVat, decimal price, decimal quantity, decimal discount, decimal vatPercentage)
            => DocumentLineCalculator.CalculateLine(
                price,
                priceIncludesVat,
                quantity,
                discount,
                0,
                vatPercentage,
                useAgtRounding: false);

        private void RecalculateNet()
        {
            NetUnitPrice = DocumentLineCalculator.ToNetUnitPrice(Price, VatPercentage, PriceIncludesVat);
        }
    }
}
