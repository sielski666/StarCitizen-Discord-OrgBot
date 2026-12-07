using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using OrgBot.Overlay.Client;

namespace OrgBot.Overlay;

/// <summary>The org's members website (for example the ArmorEx Members Portal), on top of the game.</summary>
public sealed partial class PortalWindow : Window
{
    private readonly OverlaySettings _settings;

    // For the XAML previewer.
    public PortalWindow() : this(new OverlaySettings(), null)
    {
    }

    /// <param name="overlay">The overlay window: the portal first opens on the same screen.</param>
    public PortalWindow(OverlaySettings settings, Window? overlay)
    {
        _settings = settings;
        InitializeComponent();

        PlaceWindow(overlay);
        PortalTitle.Text = settings.PortalName.ToUpperInvariant();
        Title = settings.PortalName;
        PortalAddress.Text = settings.PortalAddress?.Host ?? "";
        Web.Themed = settings.PortalTheme;
        Web.Source = settings.PortalAddress;
        ShowThemeState();

        Header.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            {
                BeginMoveDrag(e);
            }
        };
        ResizeGrip.PointerPressed += (_, e) =>
        {
            if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            {
                BeginResizeDrag(WindowEdge.SouthEast, e);
            }
        };

        BackButton.Click += (_, _) => Web.GoBack();
        HomeButton.Click += (_, _) => Web.GoHome();
        ReloadButton.Click += (_, _) => Web.Reload();
        ThemeButton.Click += (_, _) =>
        {
            _settings.PortalTheme = !_settings.PortalTheme;
            Web.Themed = _settings.PortalTheme;
            ShowThemeState();
        };
        BrowserButton.Click += (_, _) => OpenInBrowser();
        FailedBrowserButton.Click += (_, _) => OpenInBrowser();
        CloseButton.Click += (_, _) => Close();
        MaximiseButton.Click += (_, _) => ToggleMaximised();
        Header.DoubleTapped += (_, _) => ToggleMaximised();

        Web.PageChanged += () =>
        {
            PortalAddress.Text = Web.CurrentAddress?.Host ?? "";
            BackButton.IsEnabled = Web.CanGoBack;
        };
        Web.Failed += message =>
        {
            Web.IsVisible = false;
            FailedText.Text = message;
            FailedPanel.IsVisible = true;
        };
        BackButton.IsEnabled = false;
    }

    /// <summary>
    /// Where it was last left, or (the first time) most of the screen the overlay is on, centred, so the site has
    /// room to lay out like it does in a browser.
    /// </summary>
    private void PlaceWindow(Window? overlay)
    {
        if (_settings is { PortalLeft: { } left, PortalTop: { } top, PortalWidth: { } width, PortalHeight: { } height })
        {
            Position = new PixelPoint((int)left, (int)top);
            Width = Math.Max(MinWidth, width);
            Height = Math.Max(MinHeight, height);
        }
        else if (((overlay is null ? null : Screens.ScreenFromWindow(overlay)) ?? Screens.Primary) is { } screen)
        {
            var area = screen.WorkingArea;
            var scale = screen.Scaling <= 0 ? 1 : screen.Scaling;
            Width = Math.Max(MinWidth, area.Width * OverlaySettings.PortalScreenShare / scale);
            Height = Math.Max(MinHeight, area.Height * OverlaySettings.PortalScreenShare / scale);
            Position = new PixelPoint(
                area.X + (int)((area.Width - Width * scale) / 2),
                area.Y + (int)((area.Height - Height * scale) / 2));
        }
        else
        {
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        if (_settings.PortalMaximized)
        {
            WindowState = WindowState.Maximized;
        }

        MaximiseButton.Content = WindowState == WindowState.Maximized ? "❐" : "▢";
    }

    private void ShowThemeState()
    {
        ThemeButton.Opacity = _settings.PortalTheme ? 1 : 0.55;
        ToolTip.SetTip(ThemeButton, _settings.PortalTheme
            ? "Overlay look is on. Click to see the website's own design"
            : "Website's own design. Click for the overlay look");
    }

    private void ToggleMaximised()
    {
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        MaximiseButton.Content = WindowState == WindowState.Maximized ? "❐" : "▢";
    }

    private void OpenInBrowser()
    {
        if ((Web.CurrentAddress ?? _settings.PortalAddress) is { } address)
        {
            LoopbackLogin.OpenInBrowser(address);
        }
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        _settings.PortalMaximized = WindowState == WindowState.Maximized;
        if (WindowState == WindowState.Normal)
        {
            _settings.PortalLeft = Position.X;
            _settings.PortalTop = Position.Y;
            _settings.PortalWidth = Width;
            _settings.PortalHeight = Height;
        }

        base.OnClosing(e);
    }
}
