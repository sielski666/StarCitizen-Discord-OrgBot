using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using OrgBot.Overlay.Client;
using OrgBot.Overlay.Platform;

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
        Web.SafeRendering = settings.PortalSafeRendering;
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
        RetryButton.Click += (_, _) =>
        {
            ShowProblem(null);
            Web.Reload();
        };
        SafeModeButton.Click += (_, _) => SwitchSafeMode();
        SafeModeToggle.Click += (_, _) => SwitchSafeMode();
        LogText.Text = $"Details for whoever helps you: {WebView2Host.LogFile}";
        CloseButton.Click += (_, _) => Close();
        MaximiseButton.Click += (_, _) => ToggleMaximised();
        Header.DoubleTapped += (_, _) => ToggleMaximised();

        Web.PageChanged += () =>
        {
            PortalAddress.Text = Web.CurrentAddress?.Host ?? "";
            BackButton.IsEnabled = Web.CanGoBack;
        };
        Web.Failed += message => ShowProblem(message, canRetry: false);
        Web.LoadProblem += message => ShowProblem(message);
        ShowSafeModeState();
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

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        ApplyCorners();
        SizeChanged += (_, _) => ApplyCorners();
        PropertyChanged += (_, change) =>
        {
            if (change.Property == WindowStateProperty)
            {
                ApplyCorners();
            }
        };
    }

    /// <summary>Rounded corners like the org comms box (square while it fills the screen).</summary>
    private void ApplyCorners()
    {
        var maximised = WindowState == WindowState.Maximized;
        Frame.CornerRadius = new CornerRadius(maximised ? 0 : 8);
        if (TryGetPlatformHandle()?.Handle is { } handle)
        {
            var scaling = RenderScaling;
            WindowsOverlay.RoundCorners(handle, (int)Math.Round(Bounds.Width * scaling), (int)Math.Round(Bounds.Height * scaling),
                maximised, scaling);
        }
    }

    /// <summary>
    /// Shows what went wrong in place of the page (null puts the page back). The page view is a separate native
    /// window that would cover anything drawn here, so it is hidden while the message shows.
    /// </summary>
    private void ShowProblem(string? message, bool canRetry = true)
    {
        Web.IsVisible = message is null;
        FailedPanel.IsVisible = message is not null;
        FailedText.Text = message ?? "";
        RetryButton.IsVisible = canRetry;
        SafeModeButton.Content = _settings.PortalSafeRendering ? "Turn safe mode off" : "Use safe mode";
    }

    /// <summary>Safe mode starts with the next portal window, so it closes this one and opens a fresh one.</summary>
    private void SwitchSafeMode()
    {
        _settings.PortalSafeRendering = !_settings.PortalSafeRendering;
        WebView2Host.Log($"Safe mode switched {(_settings.PortalSafeRendering ? "on" : "off")}");
        ReopenRequested = true;
        Close();
    }

    /// <summary>Closed to start again with new settings (safe mode): the overlay opens a new portal window.</summary>
    public bool ReopenRequested { get; private set; }

    private void ShowSafeModeState()
    {
        SafeModeToggle.Opacity = _settings.PortalSafeRendering ? 1 : 0.55;
        ToolTip.SetTip(SafeModeToggle, _settings.PortalSafeRendering
            ? "Safe mode is on (no graphics card). Click to turn it off"
            : "Black or white page? Click for safe mode (draws without the graphics card)");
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
