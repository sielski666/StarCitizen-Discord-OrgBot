using Dapper;
using OrgBot.Abstractions.Data;
using OrgBot.Abstractions.Settings;

namespace OrgBot.Core.Settings;

/// <summary>Per-add-on settings that admins change from the button UI.</summary>
public sealed class AddonSettingsStore(IDbConnectionFactory db) : IAddonSettings
{
    private int _schemaReady;

    public async Task<string?> GetAsync(string addonId, string key, CancellationToken cancellationToken = default)
    {
        await EnsureSchemaAsync(cancellationToken);
        await using var connection = await db.OpenAsync(cancellationToken);
        return await connection.ExecuteScalarAsync<string?>(new CommandDefinition(
            "SELECT value FROM core_addon_settings WHERE addon_id = @addonId AND key = @key",
            new { addonId, key }, cancellationToken: cancellationToken));
    }

    public async Task SetAsync(string addonId, string key, string? value, CancellationToken cancellationToken = default)
    {
        await EnsureSchemaAsync(cancellationToken);
        await using var connection = await db.OpenAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(value is null
                ? "DELETE FROM core_addon_settings WHERE addon_id = @addonId AND key = @key"
                : """
                  INSERT INTO core_addon_settings (addon_id, key, value) VALUES (@addonId, @key, @value)
                  ON CONFLICT (addon_id, key) DO UPDATE SET value = excluded.value
                  """,
            new { addonId, key, value }, cancellationToken: cancellationToken));
    }

    private async Task EnsureSchemaAsync(CancellationToken ct)
    {
        if (Volatile.Read(ref _schemaReady) == 1)
        {
            return;
        }

        await using var connection = await db.OpenAsync(ct);
        await connection.ExecuteAsync(new CommandDefinition("""
            CREATE TABLE IF NOT EXISTS core_addon_settings (
                addon_id TEXT NOT NULL COLLATE NOCASE,
                key      TEXT NOT NULL,
                value    TEXT NOT NULL,
                PRIMARY KEY (addon_id, key)
            );
            """, cancellationToken: ct));
        Volatile.Write(ref _schemaReady, 1);
    }
}
