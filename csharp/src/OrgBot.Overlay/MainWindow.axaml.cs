using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using OrgBot.Overlay.Client;
using OrgBot.Overlay.Platform;
using OrgBot.Overlay.ViewModels;

namespace OrgBot.Overlay;

public sealed partial class MainWindow : Window
{
    private readonly MainViewModel _vm;
    private readonly OverlaySettings _settings;
    private readonly DispatcherTimer _keyPoll = new() { Interval = TimeSpan.FromMilliseconds(40) };
    private bool _keyWasDown;

    // For the XAML previewer.
    public MainWindow() : this(new MainViewModel(new OverlaySettings(), _ => { }), new OverlaySettings())
    {
    }

    public MainWindow(MainViewModel vm, OverlaySettings settings)
    {
        _vm = vm;
        _settings = settings;
        InitializeComponent();
        DataContext = vm;

        Position = new PixelPoint((int)settings.Left, (int)settings.Top);
        Width = settings.Width;
        Height = settings.Height;
        Opacity = Math.Clamp(settings.Opacity, 0.35, 1);
        MoreGlass.Click += (_, _) => Opacity = Math.Max(0.35, Math.Round(Opacity - 0.1, 2));
        LessGlass.Click += (_, _) => Opacity = Math.Min(1, Math.Round(Opacity + 0.1, 2));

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
        MinimiseButton.Click += (_, _) => WindowState = WindowState.Minimized;
        CloseButton.Click += (_, _) => Close();

        vm.MessagesChanged += ScrollToNewest;
        Frame.SizeChanged += (_, e) => ShapeFrame(e.NewSize);
        _keyPoll.Tick += (_, _) => PollToggleKey();
    }

    protected override async void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        _keyPoll.Start();
        await _vm.StartAsync();
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        _keyPoll.Stop();
        _settings.Left = Position.X;
        _settings.Top = Position.Y;
        _settings.Width = Width;
        _settings.Height = Height;
        _settings.Opacity = Opacity;
        try
        {
            _settings.Save();
        }
        catch (IOException)
        {
            // Not worth blocking the close over.
        }

        base.OnClosing(e);
    }

    /// <summary>The toggle key works while the game has focus, so it's read straight from the keyboard.</summary>
    private void PollToggleKey()
    {
        var down = WindowsOverlay.IsKeyDown(_settings.ToggleKey);
        if (down && !_keyWasDown)
        {
            SetClickThrough(!_vm.ClickThrough);
        }

        _keyWasDown = down;
    }

    private void SetClickThrough(bool on)
    {
        _vm.ClickThrough = on;
        WindowsOverlay.SetClickThrough(TryGetPlatformHandle()?.Handle ?? IntPtr.Zero, on);
        Topmost = false; // re-assert topmost: games sometimes push other windows behind them
        Topmost = true;
    }

    /// <summary>Cuts the angled corners (big top-left and bottom-right, small elsewhere) and draws the glowing edge.</summary>
    private void ShapeFrame(Size size)
    {
        var (w, h) = (size.Width, size.Height);
        const double big = 22, small = 6;
        string P(double x, double y) => FormattableString.Invariant($"{x:0.#},{y:0.#}");
        var outline = $"M{P(big, 0)} L{P(w - small, 0)} L{P(w, small)} L{P(w, h - big)} L{P(w - big, h)} L{P(small, h)} L{P(0, h - small)} L{P(0, big)} Z";
        Frame.Clip = Avalonia.Media.Geometry.Parse(outline);
        FrameLine.Data = Avalonia.Media.Geometry.Parse(
            $"M{P(big, 0.75)} L{P(w - small, 0.75)} L{P(w - 0.75, small)} L{P(w - 0.75, h - big)} L{P(w - big, h - 0.75)} L{P(small, h - 0.75)} L{P(0.75, h - small)} L{P(0.75, big)} Z");
        FrameAccent.Data = Avalonia.Media.Geometry.Parse(
            $"M{P(1.5, 70)} L{P(1.5, big)} L{P(big, 1.5)} L{P(110, 1.5)} " +
            $"M{P(w - 1.5, h - 70)} L{P(w - 1.5, h - big)} L{P(w - big, h - 1.5)} L{P(w - 110, h - 1.5)}");
    }

    private void ScrollToNewest()
    {
        var nearBottom = MessageScroll.Offset.Y >= MessageScroll.Extent.Height - MessageScroll.Viewport.Height - 80;
        if (nearBottom || MessageScroll.Offset.Y == 0)
        {
            Dispatcher.UIThread.Post(MessageScroll.ScrollToEnd, DispatcherPriority.Background);
        }
    }
}
