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
    public PortalWindow() : this(new OverlaySettings())
    {
    }

    public PortalWindow(OverlaySettings settings)
    {
        _settings = settings;
        InitializeComponent();

        Position = new PixelPoint((int)settings.PortalLeft, (int)settings.PortalTop);
        Width = Math.Max(MinWidth, settings.PortalWidth);
        Height = Math.Max(MinHeight, settings.PortalHeight);
        PortalTitle.Text = settings.PortalName.ToUpperInvariant();
        Title = settings.PortalName;
        PortalAddress.Text = settings.PortalAddress?.Host ?? "";
        Web.Source = settings.PortalAddress;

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
        BrowserButton.Click += (_, _) => OpenInBrowser();
        FailedBrowserButton.Click += (_, _) => OpenInBrowser();
        CloseButton.Click += (_, _) => Close();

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

    private void OpenInBrowser()
    {
        if ((Web.CurrentAddress ?? _settings.PortalAddress) is { } address)
        {
            LoopbackLogin.OpenInBrowser(address);
        }
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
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
