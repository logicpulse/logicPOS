using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using LogicPOS.Core;
using LogicPOS.Core.Fiscal;

namespace LogicPOS.App.Views;

public partial class EditionSetupWindow : Window
{
    public const string PaymentUrl = "https://logic-pos.com/";

    public bool Completed { get; private set; }

    public ProductEdition SelectedEdition { get; private set; } = ProductEdition.Community;

    public ProductHosting SelectedHosting { get; private set; } = ProductHosting.Local;

    public string? ApiAddress { get; private set; }

    public string? ClientId { get; private set; }

    public string? SoftwareKey { get; private set; }

    public CloudClientSurface CloudSurface { get; private set; } = CloudClientSurface.Avalonia;

    private bool _busy;

    public EditionSetupWindow()
    {
        InitializeComponent();
        EnglishUi.Apply(this);
        var logicPulse = FiscalModuleLoader.IsPresent(AppContext.BaseDirectory);
        CommunityIntro.Text = CommunityFirstRunCopy.Intro(logicPulse);
        CommunityFeature.Text = CommunityFirstRunCopy.Feature(logicPulse);
        TouchFields.Attach(this);
        ListingNotice.BindToast(LblStatus, this, skipProgress: true);
        SelectEdition(ProductEdition.Community, closeImmediately: false);
    }

    private void OnCommunityCardPressed(object? sender, PointerPressedEventArgs e)
        => SelectEdition(ProductEdition.Community, closeImmediately: false);

    private void OnBusinessCardPressed(object? sender, PointerPressedEventArgs e)
        => SelectEdition(ProductEdition.Business, closeImmediately: false);

    private void OnCloudCardPressed(object? sender, PointerPressedEventArgs e)
        => SelectEdition(ProductEdition.Cloud, closeImmediately: false);

    private void OnCommunityClick(object? sender, RoutedEventArgs e)
        => SelectEdition(ProductEdition.Community, closeImmediately: true);

    private void OnBusinessClick(object? sender, RoutedEventArgs e)
        => SelectEdition(ProductEdition.Business, closeImmediately: false);

    private void OnCloudClick(object? sender, RoutedEventArgs e)
        => SelectEdition(ProductEdition.Cloud, closeImmediately: false);

    private void OnPayBusinessClick(object? sender, RoutedEventArgs e)
        => OpenPaymentPage();

    private void OnPayCloudClick(object? sender, RoutedEventArgs e)
        => OpenPaymentPage();

    private static void OpenPaymentPage()
    {
        try
        {
            Process.Start(new ProcessStartInfo(PaymentUrl) { UseShellExecute = true });
        }
        catch
        {
            // Browser may be unavailable; status text covers the URL.
        }
    }

    private void SelectEdition(ProductEdition edition, bool closeImmediately)
    {
        SelectedEdition = edition;
        LblStatus.Text = string.Empty;

        CardCommunity.Classes.Set("selected", edition == ProductEdition.Community);
        CardBusiness.Classes.Set("selected", edition == ProductEdition.Business);
        CardCloud.Classes.Set("selected", edition == ProductEdition.Cloud);

        RefreshContinueButton(edition);

        // Business and Cloud ask for their details in a popup, opened as soon as the edition is chosen.
        if (closeImmediately || edition != ProductEdition.Community)
            _ = TryCompleteAndCloseAsync();
    }

    private void RefreshContinueButton(ProductEdition edition)
    {
        ContinueText.Text = edition switch
        {
            ProductEdition.Community => "Começar a usar",
            ProductEdition.Business => "Ativar Business",
            ProductEdition.Cloud => "Continuar com Cloud",
            _ => throw new System.ComponentModel.InvalidEnumArgumentException(
                nameof(edition), (int)edition, typeof(ProductEdition)),
        };
    }

    private void OnContinueClick(object? sender, RoutedEventArgs e)
        => _ = TryCompleteAndCloseAsync();

    private async Task TryCompleteAndCloseAsync()
    {
        if (_busy)
            return;

        _busy = true;
        BtnContinue.IsEnabled = false;
        LblStatus.Text = string.Empty;

        try
        {
            if (SelectedEdition == ProductEdition.Cloud)
            {
                var account = new CloudAccountWindow();
                await account.ShowDialog(this).ConfigureAwait(true);
                if (account.Confirmed == false || string.IsNullOrWhiteSpace(account.ClientId))
                    return;

                SelectedHosting = ProductHosting.Cloud;
                ApiAddress = CloudClientIdProbe.ProductionApiBase;
                ClientId = account.ClientId;
                SoftwareKey = null;
                CloudSurface = account.Surface;
            }
            else if (SelectedEdition == ProductEdition.Business)
            {
                // Company data and activation live in the licence registration window, opened next.
                var activation = new BusinessActivationWindow();
                await activation.ShowDialog(this).ConfigureAwait(true);
                if (activation.Confirmed == false)
                    return;

                SoftwareKey = activation.SoftwareKey;
                SelectedHosting = activation.Hosting;
                ApiAddress = activation.ApiAddress;
                // API mode: no Client ID.
                ClientId = null;
            }
            else
            {
                SelectedEdition = ProductEdition.Community;
                SelectedHosting = ProductHosting.Local;
                ApiAddress = null;
                ClientId = null;
                SoftwareKey = null;
            }

            Completed = true;
            Close();
        }
        finally
        {
            _busy = false;
            BtnContinue.IsEnabled = true;
        }
    }
}
