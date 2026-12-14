using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using LogicPOS.Core;

namespace LogicPOS.App.Views;

// Popup opened when the Cloud edition is chosen: asks for the account and validates it before the wizard closes.
public partial class CloudAccountWindow : Window
{
    private bool _busy;

    public CloudAccountWindow()
    {
        InitializeComponent();
        EnglishUi.Apply(this);
        TouchFields.Attach(this);
        Opened += (_, _) =>
        {
            CoverOwner();
            TxtCloudClientId.Focus();
        };
        Closing += (_, args) => args.Cancel = _busy;
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                Close();
            }
            else if (e.Key == Key.Enter)
            {
                e.Handled = true;
                _ = ConfirmAsync();
            }
        };
    }

    public bool Confirmed { get; private set; }

    public string? ClientId { get; private set; }

    public CloudClientSurface Surface { get; private set; } = CloudClientSurface.Avalonia;

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();

    private void OnContinueClick(object? sender, RoutedEventArgs e) => _ = ConfirmAsync();

    private void OnMoreInfoClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo(EditionSetupWindow.PaymentUrl) { UseShellExecute = true });
        }
        catch
        {
            // Browser may be unavailable; the link text shows the address.
        }
    }

    private void CoverOwner()
    {
        if (Owner is not Window owner)
            return;

        Position = owner.PointToScreen(new Point(0, 0));
        Width = owner.Bounds.Width;
        Height = owner.Bounds.Height;
    }

    private async Task ConfirmAsync()
    {
        if (_busy)
            return;

        var clientId = TxtCloudClientId.Text?.Trim();
        if (string.IsNullOrWhiteSpace(clientId))
        {
            LblStatus.Text = "Indique o Client ID da conta Cloud.";
            TxtCloudClientId.Focus();
            return;
        }

        _busy = true;
        BtnContinue.IsEnabled = false;
        LblStatus.Text = "A validar a conta Cloud…";
        try
        {
            var (ok, error) = await CloudClientIdProbe.ValidateAsync(clientId).ConfigureAwait(true);
            if (ok == false)
            {
                LblStatus.Text = error ?? "Conta Cloud inválida.";
                TxtCloudClientId.Focus();
                return;
            }

            ClientId = clientId;
            Surface = RbCloudWebapp.IsChecked == true
                ? CloudClientSurface.Webapp
                : RbCloudBoth.IsChecked == true
                    ? CloudClientSurface.Both
                    : CloudClientSurface.Avalonia;
            Confirmed = true;
        }
        finally
        {
            _busy = false;
            BtnContinue.IsEnabled = true;
        }

        Close();
    }
}
