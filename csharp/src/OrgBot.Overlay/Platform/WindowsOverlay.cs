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
}
