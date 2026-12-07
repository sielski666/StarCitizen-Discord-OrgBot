using System.Security.Cryptography;
using Microsoft.Web.WebView2.Core;

namespace OrgBot.Overlay.Platform;

/// <summary>
/// WebView2 needs its small loader, WebView2Loader.dll, as a separate file. Packed into the single overlay exe,
/// WebView2 can't find it ("DllNotFoundException: Dll was not found"), so the overlay carries it as a resource,
/// unpacks it once to a folder named after its contents, and tells WebView2 where it is.
/// </summary>
public static class WebView2Loader
{
    public const string FileName = "WebView2Loader.dll";
    private const string ResourceName = "OrgBot.Overlay.WebView2Loader.dll";

    private static readonly object Gate = new();
    private static bool _ready;

    /// <summary>The overlay's own folder under %LOCALAPPDATA%, where the loader is unpacked.</summary>
    public static string BaseFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OrgBotOverlay", "WebView2Loader");

    /// <summary>Points WebView2 at the loader. Call before the first page view starts; later calls do nothing.</summary>
    public static void EnsureReady()
    {
        lock (Gate)
        {
            if (_ready)
            {
                return;
            }

            // A loader next to the exe (an unpacked build) is used as it is.
            var folder = File.Exists(Path.Combine(AppContext.BaseDirectory, FileName)) ? AppContext.BaseDirectory : Unpack(BaseFolder);
            CoreWebView2Environment.SetLoaderDllFolderPath(folder);
            WebView2Host.Log($"WebView2 loader: {Path.Combine(folder, FileName)}");
            _ready = true;
        }
    }

    /// <summary>
    /// Unpacks the loader under <paramref name="baseFolder"/> into a folder named after its contents (so a newer
    /// overlay never uses an old copy, and a half-written file is never used) and returns that folder.
    /// </summary>
    public static string Unpack(string baseFolder)
    {
        using var resource = typeof(WebView2Loader).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"{FileName} is missing from the overlay.");
        using var copy = new MemoryStream();
        resource.CopyTo(copy);
        var bytes = copy.ToArray();
        var folder = Path.Combine(baseFolder, Convert.ToHexString(SHA256.HashData(bytes))[..16]);
        var target = Path.Combine(folder, FileName);
        if (File.Exists(target) && new FileInfo(target).Length == bytes.Length)
        {
            return folder;
        }

        Directory.CreateDirectory(folder);
        var temp = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllBytes(temp, bytes);
        try
        {
            File.Move(temp, target, overwrite: true);
        }
        catch (IOException) when (File.Exists(target) && new FileInfo(target).Length == bytes.Length)
        {
            File.Delete(temp); // another overlay unpacked it at the same moment
        }

        return folder;
    }
}
