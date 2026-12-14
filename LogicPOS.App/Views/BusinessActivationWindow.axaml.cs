using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using LogicPOS.Core;

namespace LogicPOS.App.Views;

// Popup opened when the Business edition is chosen: software key and hosting, before the licence registration.
public partial class BusinessActivationWindow : Window
{
    public BusinessActivationWindow()
    {
        InitializeComponent();
        EnglishUi.Apply(this);
        TouchFields.Attach(this);
        RbRemoteApi.IsCheckedChanged += (_, _) => TxtApiAddress.IsVisible = RbRemoteApi.IsChecked == true;
        Opened += (_, _) =>
        {
            CoverOwner();
            TxtSoftwareKey.Focus();
        };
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
                Confirm();
            }
        };
    }

    public bool Confirmed { get; private set; }

    public string? SoftwareKey { get; private set; }

    public ProductHosting Hosting { get; private set; } = ProductHosting.LocalServer;

    public string? ApiAddress { get; private set; }

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();

    private void OnContinueClick(object? sender, RoutedEventArgs e) => Confirm();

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

    private void Confirm()
    {
        var key = TxtSoftwareKey.Text?.Trim();
        SoftwareKey = string.IsNullOrWhiteSpace(key) ? null : key;

        if (RbRemoteApi.IsChecked == true)
        {
            var address = TxtApiAddress.Text?.Trim();
            if (string.IsNullOrWhiteSpace(address))
            {
                LblStatus.Text = "Indique o endereço da API.";
                TxtApiAddress.Focus();
                return;
            }

            Hosting = ProductHosting.RemoteApi;
            ApiAddress = address;
        }
        else
        {
            Hosting = ProductHosting.LocalServer;
            ApiAddress = null;
        }

        Confirmed = true;
        Close();
    }
}
