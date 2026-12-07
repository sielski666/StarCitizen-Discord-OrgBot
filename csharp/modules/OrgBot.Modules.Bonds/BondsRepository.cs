using Dapper;
using OrgBot.Abstractions.Data;

namespace OrgBot.Modules.Bonds;

/// <summary>IOUs. Tables are prefixed <c>bonds_</c>.</summary>
public sealed class BondsRepository(IDbConnectionFactory db)
{
    public async Task EnsureSchemaAsync(CancellationToken ct)
    {
        await using var connection = await db.OpenAsync(ct);
        await connection.ExecuteAsync(new CommandDefinition("""
            CREATE TABLE IF NOT EXISTS bonds_iou (
                id          INTEGER PRIMARY KEY AUTOINCREMENT,
                guild_id    INTEGER NOT NULL,
                user_id     INTEGER NOT NULL,
                amount      INTEGER NOT NULL,
                source      TEXT    NOT NULL,
                reference   TEXT    NOT NULL,
                description TEXT    NOT NULL,
                status      TEXT    NOT NULL DEFAULT 'Pending',
                created_at  TEXT    NOT NULL,
                redeemed_at TEXT,
                redeemed_by INTEGER
            );
            CREATE INDEX IF NOT EXISTS bonds_iou_status ON bonds_iou (guild_id, status, id);
            CREATE INDEX IF NOT EXISTS bonds_iou_user ON bonds_iou (guild_id, user_id, status);
            -- A crash between claiming and paying leaves bonds 'Redeeming'; put them back so they can be cashed in.
            UPDATE bonds_iou SET status = 'Pending' WHERE status = 'Redeeming';
            """, cancellationToken: ct));
    }

    public async Task<IReadOnlyList<long>> InsertAsync(ulong guildId, IReadOnlyList<(ulong UserId, long Amount)> bonds, string source,
        string reference, string description, DateTimeOffset now, CancellationToken ct)
    {
        await using var connection = await db.OpenAsync(ct);
        await using var tx = await connection.BeginTransactionAsync(ct);
        var ids = new List<long>();
        foreach (var (userId, amount) in bonds)
        {
            ids.Add(await connection.ExecuteScalarAsync<long>(new CommandDefinition("""
                INSERT INTO bonds_iou (guild_id, user_id, amount, source, reference, description, status, created_at)
                VALUES (@guildId, @userId, @amount, @source, @reference, @description, 'Pending', @now);
                SELECT last_insert_rowid();
                """, new { guildId = (long)guildId, userId = (long)userId, amount, source, reference, description, now = now.ToString("O") },
                tx, cancellationToken: ct)));
        }

        await tx.CommitAsync(ct);
        return ids;
    }

    public async Task DeleteAsync(ulong guildId, IReadOnlyList<long> ids, CancellationToken ct)
    {
        await using var connection = await db.OpenAsync(ct);
        await connection.ExecuteAsync(new CommandDefinition("DELETE FROM bonds_iou WHERE guild_id = @guildId AND id IN @ids",
            new { guildId = (long)guildId, ids = ids.ToArray() }, cancellationToken: ct));
    }

    /// <summary>Pending bonds, oldest first; one member's if <paramref name="userId"/> is set.</summary>
    public async Task<IReadOnlyList<Bond>> ListPendingAsync(ulong guildId, ulong? userId, int limit, CancellationToken ct)
    {
        await using var connection = await db.OpenAsync(ct);
        var rows = await connection.QueryAsync<BondRow>(new CommandDefinition($"""
            {Select} WHERE guild_id = @guildId AND status = 'Pending' {(userId is null ? "" : "AND user_id = @userId")}
            ORDER BY id LIMIT @limit
            """, new { guildId = (long)guildId, userId = (long?)userId, limit }, cancellationToken: ct));
        return rows.Select(r => r.ToBond()).ToList();
    }

    public async Task<BondTotals> TotalsAsync(ulong guildId, ulong? userId, CancellationToken ct)
    {
        await using var connection = await db.OpenAsync(ct);
        var (count, amount) = await connection.QuerySingleAsync<(long, long?)>(new CommandDefinition($"""
            SELECT COUNT(*), SUM(amount) FROM bonds_iou
            WHERE guild_id = @guildId AND status IN ('Pending', 'Redeeming') {(userId is null ? "" : "AND user_id = @userId")}
            """, new { guildId = (long)guildId, userId = (long?)userId }, cancellationToken: ct));
        return new BondTotals((int)count, amount ?? 0);
    }

    /// <summary>Moves bonds between states only if every one of them is in <paramref name="from"/>. Atomic, so two clicks can't both cash in.</summary>
    public async Task<bool> TransitionAsync(ulong guildId, IReadOnlyList<long> ids, BondStatus from, BondStatus to, ulong? by,
        DateTimeOffset now, CancellationToken ct)
    {
        await using var connection = await db.OpenAsync(ct);
        await using var tx = await connection.BeginTransactionAsync(ct);
        var changed = await connection.ExecuteAsync(new CommandDefinition("""
            UPDATE bonds_iou SET status = @to,
                redeemed_at = CASE WHEN @to = 'Redeemed' THEN @now ELSE redeemed_at END,
                redeemed_by = CASE WHEN @to = 'Redeemed' THEN @by ELSE redeemed_by END
            WHERE guild_id = @guildId AND id IN @ids AND status = @from
            """, new { guildId = (long)guildId, ids = ids.ToArray(), from = from.ToString(), to = to.ToString(), by = (long?)by, now = now.ToString("O") },
            tx, cancellationToken: ct));
        if (changed != ids.Count)
        {
            await tx.RollbackAsync(ct);
            return false;
        }

        await tx.CommitAsync(ct);
        return true;
    }

    private const string Select = """
        SELECT id AS Id, user_id AS UserId, amount AS Amount, source AS Source, reference AS Reference, description AS Description,
               status AS Status, created_at AS CreatedAt, redeemed_at AS RedeemedAt
        FROM bonds_iou
        """;

    private sealed class BondRow
    {
        public long Id { get; init; }
        public long UserId { get; init; }
        public long Amount { get; init; }
        public string Source { get; init; } = "";
        public string Reference { get; init; } = "";
        public string Description { get; init; } = "";
        public string Status { get; init; } = "";
        public string CreatedAt { get; init; } = "";
        public string? RedeemedAt { get; init; }

        public Bond ToBond() => new(Id, (ulong)UserId, Amount, Source, Reference, Description, Enum.Parse<BondStatus>(Status),
            DateTimeOffset.Parse(CreatedAt), RedeemedAt is null ? null : DateTimeOffset.Parse(RedeemedAt));
    }
}
