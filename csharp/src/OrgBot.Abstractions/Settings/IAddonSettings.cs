namespace OrgBot.Abstractions.Settings;

/// <summary>
/// Settings that admins change from the button UI (channels, roles, ...), saved in the database per add-on.
/// For values that rarely change, use <c>Modules:Settings:&lt;id&gt;</c> in appsettings instead.
/// </summary>
public interface IAddonSettings
{
    Task<string?> GetAsync(string addonId, string key, CancellationToken cancellationToken = default);

    /// <summary>Saves a value; null removes it.</summary>
    Task SetAsync(string addonId, string key, string? value, CancellationToken cancellationToken = default);
}

public static class AddonSettingsExtensions
{
    /// <summary>Reads a Discord id (channel, role...). 0 if not set.</summary>
    public static async Task<ulong> GetIdAsync(this IAddonSettings settings, string addonId, string key, CancellationToken ct = default) =>
        ulong.TryParse(await settings.GetAsync(addonId, key, ct), out var id) ? id : 0;

    public static Task SetIdAsync(this IAddonSettings settings, string addonId, string key, ulong id, CancellationToken ct = default) =>
        settings.SetAsync(addonId, key, id == 0 ? null : id.ToString(), ct);
}
