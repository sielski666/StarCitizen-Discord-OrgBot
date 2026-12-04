using System.Runtime.InteropServices;

namespace OrgBot.Overlay.Platform;

/// <summary>
/// Windows-only tricks: let mouse clicks pass through the overlay to the game, read the toggle key while the game
/// has focus, and play the notification sound. Everything is a harmless no-op on other systems.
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
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool MessageBeep(uint type);
}
