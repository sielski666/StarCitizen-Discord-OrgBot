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
    private bool _hideKeyWasDown;
    private bool _hiddenByKey;
    private bool _shown = true;
    private bool _gameRunning;
    private int _gameCheckCountdown;
    private readonly int _ownProcessId = Environment.ProcessId;
    private PortalWindow? _portal;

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
        vm.PortalRequested += ShowPortal;
        _keyPoll.Tick += (_, _) => PollToggleKey();
    }

    protected override async void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        _keyPoll.Start();
        await _vm.StartAsync();
    }

    /// <summary>Opens the members portal, or brings it back to the front if it's already open.</summary>
    private void ShowPortal()
    {
        if (_portal is { } open)
        {
            open.WindowState = WindowState.Normal;
            open.Activate();
            return;
        }

        var portal = _portal = new PortalWindow(_settings, this);
        portal.Closed += (_, _) =>
        {
            _portal = null;
            SaveSettings();
            if (portal.ReopenRequested)
            {
                // Safe mode was switched. Give the old page view a moment to shut down, then open a fresh one.
                Avalonia.Threading.DispatcherTimer.RunOnce(ShowPortal, TimeSpan.FromSeconds(2));
            }
        };
        _portal.Show();
    }

    private void SaveSettings()
    {
        try
        {
            _settings.Save();
        }
        catch (IOException)
        {
            // Not worth interrupting anyone over; it's saved again on close.
        }
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        _keyPoll.Stop();
        _portal?.Close();
        _settings.Left = Position.X;
        _settings.Top = Position.Y;
        _settings.Width = Width;
        _settings.Height = Height;
        _settings.Opacity = Opacity;
        SaveSettings();

        base.OnClosing(e);
    }

    /// <summary>
    /// The hotkeys work while the game has focus, so they're read straight from the keyboard. Also hides the overlay
    /// while you're alt-tabbed out of a running game.
    /// </summary>
    private void PollToggleKey()
    {
        var down = WindowsOverlay.IsKeyDown(_settings.ToggleKey);
        if (down && !_keyWasDown && _shown)
        {
            SetClickThrough(!_vm.ClickThrough);
        }

        _keyWasDown = down;

        var hideDown = WindowsOverlay.IsKeyDown(_settings.HideKey);
        if (hideDown && !_hideKeyWasDown)
        {
            _hiddenByKey = !_hiddenByKey;
        }

        _hideKeyWasDown = hideDown;

        // Looking for the game's process is slower than the rest, so only every couple of seconds.
        if (--_gameCheckCountdown <= 0)
        {
            _gameCheckCountdown = 50;
            _gameRunning = WindowsOverlay.Supported && IsGameRunning();
        }

        var front = WindowsOverlay.ForegroundProcessId();
        var gameOrUsInFront = front == _ownProcessId || (front != 0 && IsGame(front));
        ApplyShown(OverlayVisibility.ShouldShow(_hiddenByKey, _settings.AutoHide, _gameRunning, gameOrUsInFront));
    }

    private void ApplyShown(bool shown)
    {
        if (shown == _shown)
        {
            return;
        }

        _shown = shown;
        if (_portal?.TryGetPlatformHandle()?.Handle is { } portalHandle && !WindowsOverlay.SetShown(portalHandle, shown))
        {
            _portal.Opacity = shown ? 1 : 0;
        }

        var handle = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        if (!WindowsOverlay.SetShown(handle, shown))
        {
            // Other systems: fade out instead, and come back at the glass level the member last picked.
            if (!shown)
            {
                _opacityBeforeHide = Opacity;
            }

            Opacity = shown ? _opacityBeforeHide : 0;
        }

        if (shown)
        {
            Topmost = false;
            Topmost = true;
        }
    }

    private bool IsGameRunning()
    {
        var processes = System.Diagnostics.Process.GetProcessesByName(_settings.GameProcess);
        foreach (var p in processes)
        {
            p.Dispose();
        }

        return processes.Length > 0;
    }

    private int _gamePid;
    private double _opacityBeforeHide = 1;

    private bool IsGame(int pid)
    {
        if (pid == _gamePid)
        {
            return true;
        }

        try
        {
            using var process = System.Diagnostics.Process.GetProcessById(pid);
            if (string.Equals(process.ProcessName, _settings.GameProcess, StringComparison.OrdinalIgnoreCase))
            {
                _gamePid = pid;
                return true;
            }
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
        }

        return false;
    }

    private void SetClickThrough(bool on)
    {
        _vm.ClickThrough = on;
        WindowsOverlay.SetClickThrough(TryGetPlatformHandle()?.Handle ?? IntPtr.Zero, on);
        Topmost = false; // re-assert topmost: games sometimes push other windows behind them
        Topmost = true;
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
