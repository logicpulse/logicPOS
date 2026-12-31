using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

namespace LogicPOS.App.Views;

/// <summary>
/// Desktop-only shell: Avalonia Android cannot create Window, so POS UI lives in PosWindow (UserControl).
/// Full screen for the tiles; an ordinary window, placed where it was left, for the lines screen.
/// </summary>
public partial class PosShellWindow : Window
{
    private const double DefaultWidth = 1280;
    private const double DefaultHeight = 800;

    /// <summary>Part of the window, in pixels, that has to be on a screen for the operator to be able to move it.</summary>
    private const int ReachablePixels = 120;

    private readonly PosWindow _pos;
    private LinesWindowPlacement? _placement;

    public PosShellWindow(PosWindow pos)
    {
        _pos = pos;
        InitializeComponent();
        EnglishUi.Apply(this);
        pos.AttachFrontOfficeShell(this);
        Host.Children.Add(pos);
        Opened += async (_, _) => await pos.ActivateHostedAsync();
        pos.LoggedOut += (_, _) => Close();
    }

    private bool IsLinesWindow => _placement is not null;

    public void ShowAsLinesWindow(string title)
    {
        Title = title;
        if (IsLinesWindow)
        {
            return;
        }

        var stored = LinesWindowPlacement.Load();
        WindowState = WindowState.Normal;
        WindowDecorations = WindowDecorations.Full;
        CanResize = true;
        MinWidth = 960;
        MinHeight = 600;

        var screen = Screens.ScreenFromWindow(this) ?? Screens.Primary;
        var place = new PixelPoint(stored?.X ?? 0, stored?.Y ?? 0);
        var onScreen = stored is not null && Screens.All.Any(item =>
        {
            var visible = item.WorkingArea.Intersect(new PixelRect(place, PixelSize.FromSize(new Size(stored.Width, stored.Height), item.Scaling)));
            return visible.Width >= ReachablePixels && visible.Height >= ReachablePixels && place.Y >= item.WorkingArea.Y;
        });
        Width = Math.Max(MinWidth, stored?.Width ?? DefaultWidth);
        Height = Math.Max(MinHeight, stored?.Height ?? DefaultHeight);
        if (onScreen == false && screen is not null)
        {
            var area = screen.WorkingArea;
            Width = Math.Max(MinWidth, Math.Min(Width, (area.Width / screen.Scaling) - 40));
            Height = Math.Max(MinHeight, Math.Min(Height, (area.Height / screen.Scaling) - 60));
            var size = PixelSize.FromSize(new Size(Width, Height), screen.Scaling);
            place = new PixelPoint(area.X + Math.Max(0, (area.Width - size.Width) / 2), area.Y + Math.Max(0, (area.Height - size.Height) / 2));
        }

        Position = place;
        _placement = new LinesWindowPlacement(place.X, place.Y, Width, Height, stored?.Maximized == true);
        PositionChanged += (_, _) => RememberPlacement();
        SizeChanged += (_, _) => RememberPlacement();
        if (_placement.Maximized)
        {
            WindowState = WindowState.Maximized;
        }
    }

    /// <summary>Back from minimised, or from the back office.</summary>
    public void RestoreLinesWindow()
    {
        if (WindowState == WindowState.Minimized)
        {
            WindowState = _placement is { Maximized: true } ? WindowState.Maximized : WindowState.Normal;
        }
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        // The close button of the window asks first, as «Fechar» does
        if (IsLinesWindow && e.IsProgrammatic == false && e.CloseReason == WindowCloseReason.WindowClosing)
        {
            e.Cancel = true;
            _pos.RequestQuit();
        }

        base.OnClosing(e);
        if (e.Cancel == false)
        {
            _placement?.Save();
        }
    }

    /// <summary>After the state changes too: maximising moves the window before it says that it is maximised.</summary>
    private void RememberPlacement()
        => Dispatcher.UIThread.Post(
            () =>
            {
                if (IsVisible == false || WindowState == WindowState.Minimized || _placement is null)
                {
                    return;
                }

                _placement = WindowState == WindowState.Normal
                    ? new LinesWindowPlacement(Position.X, Position.Y, Width, Height, Maximized: false)
                    : _placement with { Maximized = true };
            },
            DispatcherPriority.Background);
}
