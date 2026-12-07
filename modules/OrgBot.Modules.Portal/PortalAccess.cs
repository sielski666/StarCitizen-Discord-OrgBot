using Microsoft.Extensions.Options;
using OrgBot.Abstractions.Settings;

namespace OrgBot.Modules.Portal;

/// <summary>The portal's name and address: the admin's choice if there is one, otherwise appsettings.</summary>
public sealed record PortalLink(string Name, string Url)
{
    public bool IsSet => Url.Length > 0;
}

public sealed class PortalAccess(IAddonSettings settings, IOptionsMonitor<PortalOptions> options)
{
    public const string AddonId = "portal";
    public const string NameKey = "name";
    public const string UrlKey = "url";
    public const string DefaultName = "Members Portal";
    public const int MaxNameLength = 40;

    public async Task<PortalLink> GetAsync(CancellationToken ct = default)
    {
        var name = await settings.GetAsync(AddonId, NameKey, ct);
        var url = await settings.GetAsync(AddonId, UrlKey, ct);
        var fallback = options.CurrentValue;
        url ??= TryNormalize(fallback.Url, out var normalized) ? normalized : "";
        name ??= string.IsNullOrWhiteSpace(fallback.Name) ? DefaultName : fallback.Name.Trim();
        return new PortalLink(name, url);
    }

    public async Task SetAsync(string name, string url, CancellationToken ct = default)
    {
        await settings.SetAsync(AddonId, NameKey, name, ct);
        await settings.SetAsync(AddonId, UrlKey, url, ct);
    }

    /// <summary>Back to the address in appsettings.</summary>
    public async Task ResetAsync(CancellationToken ct = default)
    {
        await settings.SetAsync(AddonId, NameKey, null, ct);
        await settings.SetAsync(AddonId, UrlKey, null, ct);
    }

    /// <summary>
    /// Accepts "armorex.org/members" or a full address. Only https, so members' logins never travel unencrypted.
    /// </summary>
    public static bool TryNormalize(string? input, out string url)
    {
        url = "";
        var text = input?.Trim() ?? "";
        if (text.Length == 0 || text.Length > 500)
        {
            return false;
        }

        if (!text.Contains("://", StringComparison.Ordinal))
        {
            text = "https://" + text;
        }

        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || uri.Host.Length == 0 ||
            !uri.Host.Contains('.') || uri.UserInfo.Length > 0)
        {
            return false;
        }

        url = uri.AbsoluteUri;
        return true;
    }

    public static string CleanName(string? input)
    {
        var name = (input ?? "").Trim();
        return name.Length == 0 ? DefaultName : name.Length > MaxNameLength ? name[..MaxNameLength] : name;
    }
}
