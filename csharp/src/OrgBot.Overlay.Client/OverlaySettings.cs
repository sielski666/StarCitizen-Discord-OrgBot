using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OrgBot.Overlay.Client;

/// <summary>Saved between runs in the member's profile folder. The sign-in token is encrypted for this Windows user.</summary>
public sealed class OverlaySettings
{
    public string ServerUrl { get; set; } = "";

    /// <summary>Encrypted with DPAPI on Windows (base64). Use <see cref="Token"/>.</summary>
    public string? SavedToken { get; set; }

    public double Opacity { get; set; } = 0.92;

    public double Left { get; set; } = 40;

    public double Top { get; set; } = 120;

    public double Width { get; set; } = 420;

    public double Height { get; set; } = 620;

    /// <summary>Key that switches between "click through to the game" and "use the overlay". Windows virtual-key code.</summary>
    public int ToggleKey { get; set; } = 0x79; // F10

    /// <summary>Key that hides or shows the whole overlay. Windows virtual-key code.</summary>
    public int HideKey { get; set; } = 0x78; // F9

    /// <summary>Hide the overlay while Star Citizen is running but another program is in front (alt-tabbed).</summary>
    public bool AutoHide { get; set; } = true;

    /// <summary>The game's process name, without ".exe".</summary>
    public string GameProcess { get; set; } = "StarCitizen";

    /// <summary>The members website on the Portal tab. Works without the org bot: members log in on the site itself.</summary>
    public string PortalName { get; set; } = "ArmorEx Members Portal";

    /// <summary>Only https addresses are opened. Empty hides the Portal tab.</summary>
    public string PortalUrl { get; set; } = "https://armorex.org/members/";

    /// <summary>Where the portal window was last left. Empty until then: it opens at most of the screen, centred.</summary>
    public double? PortalLeft { get; set; }

    public double? PortalTop { get; set; }

    public double? PortalWidth { get; set; }

    public double? PortalHeight { get; set; }

    public bool PortalMaximized { get; set; }

    /// <summary>Show the portal in the overlay's look (◐ in the portal window). Off shows the site's own design.</summary>
    public bool PortalTheme { get; set; } = true;

    /// <summary>Draw the portal without the graphics card (⚠ in the portal window), for PCs that show only black or white.</summary>
    public bool PortalSafeRendering { get; set; }

    /// <summary>How much of the screen the portal window covers the first time it opens.</summary>
    public const double PortalScreenShare = 0.85;

    [JsonIgnore]
    public Uri? PortalAddress => PortalAddressOf(PortalUrl);

    /// <summary>"armorex.org/members" → https://armorex.org/members. Null for anything that isn't https.</summary>
    public static Uri? PortalAddressOf(string? url)
    {
        var text = url?.Trim() ?? "";
        if (text.Length == 0)
        {
            return null;
        }

        if (!text.Contains("://", StringComparison.Ordinal))
        {
            text = "https://" + text;
        }

        return Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps && uri.Host.Contains('.') ? uri : null;
    }

    public string? LastChannelId { get; set; }

    public List<string> LoudChannels { get; set; } = [];

    public bool Sounds { get; set; } = true;

    [JsonIgnore] // only the encrypted copy is written to disk
    public string? Token
    {
        get => SavedToken is null ? null : Unprotect(SavedToken);
        set => SavedToken = value is null ? null : Protect(value);
    }

    [JsonIgnore]
    public Uri? Server => Uri.TryCreate(Normalize(ServerUrl), UriKind.Absolute, out var uri) &&
                          (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps) ? uri : null;

    /// <summary>"bot.example.com" → "https://bot.example.com/". Local addresses default to http.</summary>
    public static string Normalize(string url)
    {
        url = url.Trim();
        if (url.Length == 0)
        {
            return url;
        }

        if (!url.Contains("://", StringComparison.Ordinal))
        {
            var local = url.StartsWith("localhost", StringComparison.OrdinalIgnoreCase) || url.StartsWith("127.", StringComparison.Ordinal);
            url = (local ? "http://" : "https://") + url;
        }

        return url.EndsWith('/') ? url : url + "/";
    }

    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "OrgBotOverlay", "settings.json");

    public static OverlaySettings Load(string? path = null)
    {
        path ??= DefaultPath;
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<OverlaySettings>(File.ReadAllText(path)) ?? new() : new();
        }
        catch (JsonException)
        {
            return new(); // damaged file: start fresh rather than refuse to open
        }
    }

    public void Save(string? path = null)
    {
        path ??= DefaultPath;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temp, path, overwrite: true);
    }

    private static string Protect(string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        return OperatingSystem.IsWindows()
            ? "dpapi:" + Convert.ToBase64String(ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser))
            : "plain:" + Convert.ToBase64String(bytes);
    }

    private static string? Unprotect(string saved)
    {
        try
        {
            if (saved.StartsWith("dpapi:", StringComparison.Ordinal) && OperatingSystem.IsWindows())
            {
                return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(saved[6..]), null, DataProtectionScope.CurrentUser));
            }

            return saved.StartsWith("plain:", StringComparison.Ordinal) ? Encoding.UTF8.GetString(Convert.FromBase64String(saved[6..])) : null;
        }
        catch (Exception e) when (e is CryptographicException or FormatException)
        {
            return null; // copied from another PC or user: just sign in again
        }
    }
}
