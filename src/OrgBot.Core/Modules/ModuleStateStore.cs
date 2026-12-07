using Dapper;
using OrgBot.Abstractions.Data;

namespace OrgBot.Core.Modules;

/// <summary>Remembers which add-ons an admin switched off, so the choice survives restarts.</summary>
public sealed class ModuleStateStore(IDbConnectionFactory db)
{
    public async Task EnsureSchemaAsync(CancellationToken ct)
    {
        await using var connection = await db.OpenAsync(ct);
        await connection.ExecuteAsync(new CommandDefinition("""
            CREATE TABLE IF NOT EXISTS core_addon_state (
                addon_id   TEXT    PRIMARY KEY COLLATE NOCASE,
                enabled    INTEGER NOT NULL,
                changed_by INTEGER,
                changed_at TEXT    NOT NULL
            );
            """, cancellationToken: ct));
    }

    public async Task<HashSet<string>> GetDisabledAsync(CancellationToken ct)
    {
        await using var connection = await db.OpenAsync(ct);
        var ids = await connection.QueryAsync<string>(new CommandDefinition(
            "SELECT addon_id FROM core_addon_state WHERE enabled = 0", cancellationToken: ct));
        return ids.ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    public async Task SetAsync(string moduleId, bool enabled, ulong? changedBy, DateTimeOffset at, CancellationToken ct)
    {
        await using var connection = await db.OpenAsync(ct);
        await connection.ExecuteAsync(new CommandDefinition("""
            INSERT INTO core_addon_state (addon_id, enabled, changed_by, changed_at) VALUES (@moduleId, @enabled, @changedBy, @at)
            ON CONFLICT (addon_id) DO UPDATE SET enabled = excluded.enabled, changed_by = excluded.changed_by, changed_at = excluded.changed_at
            """,
            new { moduleId, enabled = enabled ? 1 : 0, changedBy = (long?)changedBy, at = at.ToString("O") }, cancellationToken: ct));
    }
}
