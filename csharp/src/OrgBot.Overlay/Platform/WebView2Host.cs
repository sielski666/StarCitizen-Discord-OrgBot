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
/// </summary>
public sealed partial class WebView2Host : NativeControlHost
{
    public static readonly StyledProperty<Uri?> SourceProperty = AvaloniaProperty.Register<WebView2Host, Uri?>(nameof(Source));

    private CoreWebView2Controller? _controller;
    private IntPtr _child;
    private System.Drawing.Rectangle _lastBounds;
    private bool _themed;
    private string? _themeScriptId;

    public Uri? Source
    {
        get => GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    /// <summary>The page couldn't be shown at all (no WebView2, not Windows...). The text says why.</summary>
    public event Action<string>? Failed;

    /// <summary>The page's title or address changed.</summary>
    public event Action? PageChanged;

    public static string UserDataFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OrgBotOverlay", "WebView2");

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
                _ = ApplyThemeAsync();
            }
        }
    }

    public void Reload() => _controller?.CoreWebView2.Reload();

    public void GoHome()
    {
        if (_controller is { } c && Source is { } home)
        {
            c.CoreWebView2.Navigate(home.AbsoluteUri);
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
            Dispatcher.UIThread.Post(() => Failed?.Invoke("Windows couldn't create the portal view."));
            return base.CreateNativeControlCore(parent);
        }

        _ = StartAsync(_child);
        return new PlatformHandle(_child, "HWND");
    }

    protected override void DestroyNativeControlCore(IPlatformHandle control)
    {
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
        try
        {
            Directory.CreateDirectory(UserDataFolder);
            var environment = await CoreWebView2Environment.CreateAsync(null, UserDataFolder);
            var controller = await environment.CreateCoreWebView2ControllerAsync(hwnd);
            if (hwnd != _child)
            {
                controller.Close(); // the window closed while WebView2 was starting
                return;
            }

            _controller = controller;
            controller.DefaultBackgroundColor = System.Drawing.Color.FromArgb(255, 18, 20, 25);
            var web = controller.CoreWebView2;
            web.Settings.AreDevToolsEnabled = false;
            web.Settings.IsStatusBarEnabled = false;
            web.NewWindowRequested += OnNewWindowRequested;
            web.DocumentTitleChanged += (_, _) => PageChanged?.Invoke();
            web.SourceChanged += (_, _) => PageChanged?.Invoke();
            web.HistoryChanged += (_, _) => PageChanged?.Invoke();

            LayoutUpdated += (_, _) => FitToWindow();
            FitToWindow();
            await ApplyThemeAsync();
            GoHome();
        }
        catch (WebView2RuntimeNotFoundException)
        {
            Failed?.Invoke("This PC is missing Microsoft Edge WebView2, which shows the portal. Install it from " +
                           "go.microsoft.com/fwlink/p/?LinkId=2124703, or open the portal in your browser.");
        }
        catch (Exception e) when (e is COMException or InvalidOperationException or UnauthorizedAccessException or IOException)
        {
            Failed?.Invoke($"The portal view couldn't start ({e.Message}). You can open the portal in your browser instead.");
        }
    }

    private async Task ApplyThemeAsync()
    {
        if (_controller?.CoreWebView2 is not { } web || Source is not { } home)
        {
            return; // applied when WebView2 has started
        }

        try
        {
            if (_themeScriptId is { } old)
            {
                web.RemoveScriptToExecuteOnDocumentCreated(old);
                _themeScriptId = null;
            }

            if (_themed)
            {
                var script = PortalThemeScript.Apply(home.Host);
                _themeScriptId = await web.AddScriptToExecuteOnDocumentCreatedAsync(script);
                await web.ExecuteScriptAsync(script);
            }
            else
            {
                await web.ExecuteScriptAsync(PortalThemeScript.Remove);
            }
        }
        catch (Exception e) when (e is COMException or InvalidOperationException)
        {
            // The window is closing; nothing to restyle.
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
            _lastBounds = bounds;
            _controller.Bounds = bounds;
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
