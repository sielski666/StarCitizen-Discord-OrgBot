using System.Runtime.InteropServices;

namespace OrgBot.Overlay.Platform;

/// <summary>
/// Windows-only tricks: let mouse clicks pass through the overlay to the game, read the hotkeys while the game
/// has focus, see which program is in front, hide and show without stealing focus, and play the notification sound. Everything is a harmless no-op on other systems.
/// </summary>
internal static partial class WindowsOverlay
{
    private const int GwlExStyle = -20;
    private const long WsExTransparent = 0x20;
    private const long WsExLayered = 0x80000;
    private const long WsExToolWindow = 0x80;
    private const long WsExNoActivate = 0x08000000;

    public static bool Supported => OperatingSystem.IsWindows();

    /// <summary>On: clicks go to the game underneath and the overlay never steals focus. Off: the overlay can be used.</summary>
    public static void SetClickThrough(IntPtr hwnd, bool on)
    {
        if (!Supported || hwnd == IntPtr.Zero)
        {
            return;
        }

        var style = GetWindowLongPtr(hwnd, GwlExStyle).ToInt64() | WsExLayered | WsExToolWindow;
        style = on ? style | WsExTransparent | WsExNoActivate : style & ~WsExTransparent & ~WsExNoActivate;
        SetWindowLongPtr(hwnd, GwlExStyle, new IntPtr(style));
    }

    /// <summary>The overlay's corner radius, used where Windows lets us choose it (Windows 10).</summary>
    public const int CornerRadius = 16;

    /// <summary>
    /// Rounds a solid window's corners like the overlay's, clipping whatever is inside (including a web page).
    /// Windows 11 draws smooth rounded corners itself; on Windows 10 the window is cut to a rounded shape, which
    /// must be redone after every resize. Square while maximised. Returns false where nothing could be done.
    /// </summary>
    public static bool RoundCorners(IntPtr hwnd, int widthPx, int heightPx, bool maximised, double scaling)
    {
        if (!Supported || hwnd == IntPtr.Zero)
        {
            return false;
        }

        if (Environment.OSVersion.Version.Build >= 22000)
        {
            var preference = maximised ? 1 /* DWMWCP_DONOTROUND */ : 2 /* DWMWCP_ROUND */;
            return DwmSetWindowAttribute(hwnd, 33 /* DWMWA_WINDOW_CORNER_PREFERENCE */, ref preference, sizeof(int)) == 0;
        }

        if (maximised)
        {
            return SetWindowRgn(hwnd, IntPtr.Zero, true) != 0;
        }

        var diameter = (int)Math.Round(CornerRadius * 2 * scaling);
        var region = CreateRoundRectRgn(0, 0, widthPx + 1, heightPx + 1, diameter, diameter);
        return region != IntPtr.Zero && SetWindowRgn(hwnd, region, true) != 0; // Windows owns the region from here
    }

    /// <summary>True while the key is held down, even when another program (the game) has focus.</summary>
    public static bool IsKeyDown(int virtualKey) => Supported && (GetAsyncKeyState(virtualKey) & 0x8000) != 0;

    /// <summary>Hides or shows the window without taking focus away from the game.</summary>
    public static bool SetShown(IntPtr hwnd, bool shown)
    {
        if (!Supported || hwnd == IntPtr.Zero)
        {
            return false;
        }

        ShowWindow(hwnd, shown ? 4 /* SW_SHOWNOACTIVATE */ : 0 /* SW_HIDE */);
        return true;
    }

    /// <summary>The process id of the window in front, or 0.</summary>
    public static int ForegroundProcessId()
    {
        if (!Supported)
        {
            return 0;
        }

        var hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero)
        {
            return 0;
        }

        GetWindowThreadProcessId(hwnd, out var pid);
        return (int)pid;
    }

    public static void Ding()
    {
        if (Supported)
        {
            MessageBeep(0x40); // MB_ICONINFORMATION
        }
    }

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static partial IntPtr GetWindowLongPtr(IntPtr hwnd, int index);

    [LibraryImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static partial IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);

    [LibraryImport("user32.dll")]
    private static partial short GetAsyncKeyState(int virtualKey);

    [LibraryImport("user32.dll")]
    private static partial IntPtr GetForegroundWindow();

    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ShowWindow(IntPtr hwnd, int command);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool MessageBeep(uint type);

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [LibraryImport("gdi32.dll")]
    private static partial IntPtr CreateRoundRectRgn(int left, int top, int right, int bottom, int widthEllipse, int heightEllipse);

    [LibraryImport("user32.dll")]
    private static partial int SetWindowRgn(IntPtr hwnd, IntPtr region, [MarshalAs(UnmanagedType.Bool)] bool redraw);
}
