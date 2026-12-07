using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;
using Avalonia.Threading;
using Microsoft.Web.WebView2.Core;

namespace OrgBot.Overlay.Platform;

/// <summary>
/// A web page inside an Avalonia window, using Microsoft Edge WebView2 (built into Windows 10 and 11).
/// Logins (cookies) are kept in <see cref="UserDataFolder"/>, so members stay logged in to the portal between runs.
/// On other systems, or without the WebView2 runtime, <see cref="Failed"/> fires and the window offers the browser.
/// What happens is written to <see cref="LogFile"/>, so problems on a member's PC can be looked into.
/// </summary>
public sealed partial class WebView2Host : NativeControlHost
{
    public static readonly StyledProperty<Uri?> SourceProperty = AvaloniaProperty.Register<WebView2Host, Uri?>(nameof(Source));

    /// <summary>How long the first page may take before the window says something is wrong.</summary>
    public static readonly TimeSpan FirstPageTimeout = TimeSpan.FromSeconds(30);

    private static readonly object LogLock = new();

    private CoreWebView2Controller? _controller;
    private IntPtr _child;
    private System.Drawing.Rectangle _lastBounds;
    private bool _themed;
    private string? _themeScriptId;
    private bool _pageShown;
    private DispatcherTimer? _fitTimer;
    private DispatcherTimer? _watchdog;

    public Uri? Source
    {
        get => GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    /// <summary>
    /// Draw without the graphics card (set before the window opens). For PCs where WebView2 shows only a black or
    /// white area, usually because of the graphics driver or a program that hooks into games.
    /// </summary>
    public bool SafeRendering { get; set; }

    /// <summary>The page view couldn't start at all (no WebView2, not Windows...). The text says why.</summary>
    public event Action<string>? Failed;

    /// <summary>A page couldn't load, or took too long (text says why); null once a page has loaded fine.</summary>
    public event Action<string?>? LoadProblem;

    /// <summary>The page's title or address changed.</summary>
    public event Action? PageChanged;

    public static string UserDataFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OrgBotOverlay", "WebView2");

    public static string LogFile =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OrgBotOverlay", "portal.log");

    public string? Title => _controller?.CoreWebView2.DocumentTitle;

    /// <summary>The address on screen right now (it moves on as the member clicks around).</summary>
    public Uri? CurrentAddress => _controller is { } c && Uri.TryCreate(c.CoreWebView2.Source, UriKind.Absolute, out var uri) ? uri : Source;

    public bool CanGoBack => _controller?.CoreWebView2.CanGoBack == true;

    public void GoBack()
    {
        if (CanGoBack)
        {
            _controller!.CoreWebView2.GoBack();
        }
    }

    /// <summary>
    /// Shows the site in the overlay's look (see <see cref="PortalThemeScript"/>). Can be switched while a page is
    /// open; it also applies to every page loaded after.
    /// </summary>
    public bool Themed
    {
        get => _themed;
        set
        {
            if (_themed != value)
            {
                _themed = value;
                _ = UpdateThemeAsync(live: true);
            }
        }
    }

    /// <summary>Loads the page again, or the front page if nothing has loaded yet.</summary>
    public void Reload()
    {
        if (_pageShown)
        {
            _controller?.CoreWebView2.Reload();
        }
        else
        {
            GoHome();
        }
    }

    public void GoHome()
    {
        if (_controller is { } c && Source is { } home)
        {
            Log($"Opening {home.AbsoluteUri}");
            c.CoreWebView2.Navigate(home.AbsoluteUri);
            StartWatchdog();
        }
    }

    protected override IPlatformHandle CreateNativeControlCore(IPlatformHandle parent)
    {
        if (!OperatingSystem.IsWindows())
        {
            Dispatcher.UIThread.Post(() => Failed?.Invoke("The built-in portal view only works on Windows."));
            return base.CreateNativeControlCore(parent);
        }

        // A plain child window for WebView2 to draw into. Avalonia moves and sizes it with this control.
        _child = CreateWindowExW(0, "Static", null, WsChild | WsVisible | WsClipChildren | WsClipSiblings, 0, 0, 1, 1,
            parent.Handle, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        if (_child == IntPtr.Zero)
        {
            Log($"CreateWindowEx failed: error {Marshal.GetLastPInvokeError()}");
            Dispatcher.UIThread.Post(() => Failed?.Invoke("Windows couldn't create the portal view."));
            return base.CreateNativeControlCore(parent);
        }

        _ = StartAsync(_child);
        return new PlatformHandle(_child, "HWND");
    }

    protected override void DestroyNativeControlCore(IPlatformHandle control)
    {
        _fitTimer?.Stop();
        _watchdog?.Stop();
        _controller?.Close();
        _controller = null;
        if (OperatingSystem.IsWindows() && control.Handle == _child && _child != IntPtr.Zero)
        {
            DestroyWindow(_child);
            _child = IntPtr.Zero;
            return;
        }

        base.DestroyNativeControlCore(control);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SourceProperty)
        {
            GoHome();
        }
    }

    private async Task StartAsync(IntPtr hwnd)
    {
        Log($"--- Portal view starting (overlay {typeof(WebView2Host).Assembly.GetName().Version}, " +
            $"{Environment.OSVersion}, safe rendering {(SafeRendering ? "on" : "off")})");
        try
        {
            Directory.CreateDirectory(UserDataFolder);
            WebView2Loader.EnsureReady();
            var options = new CoreWebView2EnvironmentOptions(SafeRendering ? "--disable-gpu --disable-gpu-compositing" : null);
            var environment = await CoreWebView2Environment.CreateAsync(null, UserDataFolder, options);
            Log($"WebView2 runtime {environment.BrowserVersionString}");
            var controller = await environment.CreateCoreWebView2ControllerAsync(hwnd);
            if (hwnd != _child)
            {
                controller.Close(); // the window closed while WebView2 was starting
                return;
            }

            _controller = controller;
            controller.DefaultBackgroundColor = System.Drawing.Color.FromArgb(255, 18, 20, 25);
            controller.IsVisible = true;
            var web = controller.CoreWebView2;
            web.Settings.AreDevToolsEnabled = false;
            web.Settings.IsStatusBarEnabled = false;
            web.NewWindowRequested += OnNewWindowRequested;
            web.DocumentTitleChanged += (_, _) => PageChanged?.Invoke();
            web.SourceChanged += (_, _) => PageChanged?.Invoke();
            web.HistoryChanged += (_, _) => PageChanged?.Invoke();
            web.NavigationStarting += (_, e) => Log($"Loading {e.Uri}");
            web.NavigationCompleted += OnNavigationCompleted;
            web.ProcessFailed += OnProcessFailed;

            // Keep the page the size of the window. A cheap check a few times a second also catches moves and
            // resizes that Avalonia makes without a layout pass.
            LayoutUpdated += (_, _) => FitToWindow();
            _fitTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Background, (_, _) => FitToWindow());
            _fitTimer.Start();
            FitToWindow();

            // The theme goes in with each page as it loads. Nothing here waits on a page, so the site opens straight away.
            await UpdateThemeAsync(live: false);
            GoHome();
        }
        catch (WebView2RuntimeNotFoundException e)
        {
            Log($"No WebView2 runtime: {e.Message}");
            Failed?.Invoke("This PC is missing Microsoft Edge WebView2, which shows the portal. Install it from " +
                           "go.microsoft.com/fwlink/p/?LinkId=2124703, or open the portal in your browser.");
        }
        catch (Exception e)
        {
            Log($"Start failed: {e}");
            Failed?.Invoke($"The portal view couldn't start ({e.GetType().Name}: {e.Message}). " +
                           "You can open the portal in your browser instead.");
        }
    }

    private void OnNavigationCompleted(object? sender, CoreWebView2NavigationCompletedEventArgs e)
    {
        Log($"Loaded: success {e.IsSuccess}, status {e.WebErrorStatus}, HTTP {e.HttpStatusCode}");
        if (e.IsSuccess || e.HttpStatusCode is >= 200 and < 600)
        {
            _pageShown = true;
            _watchdog?.Stop();
            LoadProblem?.Invoke(null);
        }
        else if (e.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled)
        {
            _watchdog?.Stop();
            LoadProblem?.Invoke(e.WebErrorStatus switch
            {
                CoreWebView2WebErrorStatus.Disconnected or CoreWebView2WebErrorStatus.HostNameNotResolved or
                    CoreWebView2WebErrorStatus.CannotConnect or CoreWebView2WebErrorStatus.ConnectionAborted =>
                    "The portal couldn't be reached. Check your internet connection, then try again.",
                CoreWebView2WebErrorStatus.Timeout => "The portal took too long to answer. Try again in a moment.",
                _ => $"The page couldn't load ({e.WebErrorStatus}).",
            });
        }
    }

    private void OnProcessFailed(object? sender, CoreWebView2ProcessFailedEventArgs e)
    {
        Log($"WebView2 process failed: {e.ProcessFailedKind}, {e.Reason}, exit code {e.ExitCode}");
        if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited)
        {
            Failed?.Invoke("The portal view stopped. Close the portal and open it again.");
        }
        else
        {
            LoadProblem?.Invoke("The page stopped working. Try again to reload it.");
        }
    }

    private void StartWatchdog()
    {
        if (_pageShown)
        {
            return;
        }

        _watchdog?.Stop();
        _watchdog = new DispatcherTimer(FirstPageTimeout, DispatcherPriority.Normal, (_, _) =>
        {
            _watchdog?.Stop();
            if (!_pageShown)
            {
                Log("No page after the time limit");
                LoadProblem?.Invoke("The portal hasn't loaded. Try again, or open it in your browser.");
            }
        });
        _watchdog.Start();
    }

    private async Task UpdateThemeAsync(bool live)
    {
        if (_controller?.CoreWebView2 is not { } web || Source is not { } home)
        {
            return; // added when WebView2 has started
        }

        try
        {
            if (_themeScriptId is { } old)
            {
                web.RemoveScriptToExecuteOnDocumentCreated(old);
                _themeScriptId = null;
            }

            var script = _themed ? PortalThemeScript.Apply(home.Host) : PortalThemeScript.Remove;
            if (_themed)
            {
                _themeScriptId = await web.AddScriptToExecuteOnDocumentCreatedAsync(script);
            }

            // Restyle the page on screen too, but only once there is one: WebView2 can wait forever for a script
            // run before the first page.
            if (live && _pageShown)
            {
                await web.ExecuteScriptAsync(script);
            }
        }
        catch (Exception e)
        {
            Log($"Theme couldn't be switched: {e.Message}"); // the page still works, in the site's own look
        }
    }

    /// <summary>
    /// Pop-ups. A script's sized pop-up (like ArmorEx's "Login with Discord") is refused, so the site falls back to
    /// opening the login on the same page. Links that open a new tab load here if they're on the same site or Discord,
    /// and anything else opens in the member's browser.
    /// </summary>
    private void OnNewWindowRequested(object? sender, CoreWebView2NewWindowRequestedEventArgs e)
    {
        e.Handled = true;
        if (e.WindowFeatures.HasSize || !Uri.TryCreate(e.Uri, UriKind.Absolute, out var target) ||
            (target.Scheme != Uri.UriSchemeHttps && target.Scheme != Uri.UriSchemeHttp))
        {
            return;
        }

        var here = CurrentAddress?.Host ?? "";
        if (target.Host.Equals(here, StringComparison.OrdinalIgnoreCase) || IsDiscord(target.Host))
        {
            _controller?.CoreWebView2.Navigate(target.AbsoluteUri);
        }
        else
        {
            OrgBot.Overlay.Client.LoopbackLogin.OpenInBrowser(target);
        }
    }

    private static bool IsDiscord(string host) =>
        host.Equals("discord.com", StringComparison.OrdinalIgnoreCase) || host.EndsWith(".discord.com", StringComparison.OrdinalIgnoreCase);

    private void FitToWindow()
    {
        if (_controller is null || _child == IntPtr.Zero || !GetClientRect(_child, out var rect))
        {
            return;
        }

        var bounds = new System.Drawing.Rectangle(0, 0, Math.Max(1, rect.Right - rect.Left), Math.Max(1, rect.Bottom - rect.Top));
        if (bounds != _lastBounds)
        {
            Log($"View size {bounds.Width}x{bounds.Height}");
            _lastBounds = bounds;
            _controller.Bounds = bounds;
            _controller.NotifyParentWindowPositionChanged();
        }
    }

    /// <summary>Adds a line to <see cref="LogFile"/> (kept small: it starts again past 256 KB).</summary>
    public static void Log(string line)
    {
        try
        {
            lock (LogLock)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(LogFile)!);
                if (File.Exists(LogFile) && new FileInfo(LogFile).Length > 256 * 1024)
                {
                    File.Delete(LogFile);
                }

                File.AppendAllText(LogFile, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {line}{Environment.NewLine}");
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Logging must never break the portal.
        }
    }

    private const uint WsChild = 0x40000000, WsVisible = 0x10000000, WsClipChildren = 0x02000000, WsClipSiblings = 0x04000000;

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left, Top, Right, Bottom;
    }

    [LibraryImport("user32.dll", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial IntPtr CreateWindowExW(uint exStyle, string className, string? windowName, uint style, int x, int y,
        int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyWindow(IntPtr hwnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetClientRect(IntPtr hwnd, out Rect rect);
}
