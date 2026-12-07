using Dapper;
using OrgBot.Abstractions.Data;

namespace OrgBot.Modules.Accounts;

/// <summary>Balances plus an append-only history. Tables are prefixed <c>accounts_</c>.</summary>
public sealed class AccountsRepository(IDbConnectionFactory db)
{
    public async Task EnsureSchemaAsync(CancellationToken ct)
    {
        await using var connection = await db.OpenAsync(ct);
        await connection.ExecuteAsync(new CommandDefinition("""
            CREATE TABLE IF NOT EXISTS accounts_members (
                guild_id   INTEGER NOT NULL,
                user_id    INTEGER NOT NULL,
                credits    INTEGER NOT NULL DEFAULT 0,
                reputation INTEGER NOT NULL DEFAULT 0,
                PRIMARY KEY (guild_id, user_id)
            );
            CREATE TABLE IF NOT EXISTS accounts_ledger (
                id            INTEGER PRIMARY KEY AUTOINCREMENT,
                guild_id      INTEGER NOT NULL,
                user_id       INTEGER NOT NULL,
                kind          TEXT    NOT NULL,
                credits_delta INTEGER NOT NULL DEFAULT 0,
                rep_delta     INTEGER NOT NULL DEFAULT 0,
                credits_after INTEGER NOT NULL,
                reference     TEXT,
                created_at    TEXT    NOT NULL
            );
            CREATE INDEX IF NOT EXISTS accounts_ledger_user ON accounts_ledger (guild_id, user_id, id);
            """, cancellationToken: ct));
    }

    public async Task<(long Credits, long Reputation)> GetAsync(ulong guildId, ulong userId, CancellationToken ct)
    {
        await using var connection = await db.OpenAsync(ct);
        return await connection.QuerySingleOrDefaultAsync<(long, long)>(new CommandDefinition(
            "SELECT credits, reputation FROM accounts_members WHERE guild_id = @guildId AND user_id = @userId",
            new { guildId = (long)guildId, userId = (long)userId }, cancellationToken: ct));
    }

    /// <summary>
    /// Changes credits and/or reputation in one transaction. Returns null (and changes nothing) if credits would go below
    /// zero and <paramref name="allowNegativeCredits"/> is false.
    /// </summary>
    public async Task<(long Credits, long Reputation)?> ApplyAsync(ulong guildId, ulong userId, long creditsDelta, long repDelta,
        string kind, string? reference, bool allowNegativeCredits, DateTimeOffset now, CancellationToken ct)
    {
        await using var connection = await db.OpenAsync(ct);
        await using var tx = await connection.BeginTransactionAsync(ct);
        var args = new { guildId = (long)guildId, userId = (long)userId };
        var (credits, reputation) = await connection.QuerySingleOrDefaultAsync<(long, long)>(new CommandDefinition(
            "SELECT credits, reputation FROM accounts_members WHERE guild_id = @guildId AND user_id = @userId", args, tx, cancellationToken: ct));
        var nextCredits = checked(credits + creditsDelta);
        if (nextCredits < 0 && !allowNegativeCredits)
        {
            return null;
        }

        var nextRep = Math.Max(0, reputation + repDelta);
        await connection.ExecuteAsync(new CommandDefinition("""
            INSERT INTO accounts_members (guild_id, user_id, credits, reputation) VALUES (@guildId, @userId, @nextCredits, @nextRep)
            ON CONFLICT (guild_id, user_id) DO UPDATE SET credits = excluded.credits, reputation = excluded.reputation
            """, new { guildId = (long)guildId, userId = (long)userId, nextCredits, nextRep }, tx, cancellationToken: ct));
        await connection.ExecuteAsync(new CommandDefinition("""
            INSERT INTO accounts_ledger (guild_id, user_id, kind, credits_delta, rep_delta, credits_after, reference, created_at)
            VALUES (@guildId, @userId, @kind, @creditsDelta, @repDelta, @nextCredits, @reference, @now)
            """, new
        {
            guildId = (long)guildId, userId = (long)userId, kind, creditsDelta, repDelta = nextRep - reputation, nextCredits, reference,
            now = now.ToString("O"),
        }, tx, cancellationToken: ct));
        await tx.CommitAsync(ct);
        return (nextCredits, nextRep);
    }

    public async Task<IReadOnlyList<AccountEntry>> GetHistoryAsync(ulong guildId, ulong userId, int limit, CancellationToken ct)
    {
        await using var connection = await db.OpenAsync(ct);
        var rows = await connection.QueryAsync<(long Id, long UserId, string Kind, long Credits, long Rep, long After, string? Reference, string CreatedAt)>(
            new CommandDefinition("""
                SELECT id, user_id, kind, credits_delta, rep_delta, credits_after, reference, created_at FROM accounts_ledger
                WHERE guild_id = @guildId AND user_id = @userId ORDER BY id DESC LIMIT @limit
                """, new { guildId = (long)guildId, userId = (long)userId, limit }, cancellationToken: ct));
        return rows.Select(r => new AccountEntry(r.Id, (ulong)r.UserId, r.Kind, r.Credits, r.Rep, r.After, r.Reference,
            DateTimeOffset.Parse(r.CreatedAt))).ToList();
    }

    public async Task<IReadOnlyList<(ulong UserId, long Reputation)>> ListReputationAsync(ulong guildId, CancellationToken ct)
    {
        await using var connection = await db.OpenAsync(ct);
        var rows = await connection.QueryAsync<(long UserId, long Rep)>(new CommandDefinition(
            "SELECT user_id, reputation FROM accounts_members WHERE guild_id = @guildId",
            new { guildId = (long)guildId }, cancellationToken: ct));
        return rows.Select(r => ((ulong)r.UserId, r.Rep)).ToList();
    }

    public async Task<IReadOnlyList<(ulong UserId, long Credits, long Reputation)>> TopAsync(ulong guildId, int limit, CancellationToken ct)
    {
        await using var connection = await db.OpenAsync(ct);
        var rows = await connection.QueryAsync<(long UserId, long Credits, long Rep)>(new CommandDefinition(
            "SELECT user_id, credits, reputation FROM accounts_members WHERE guild_id = @guildId ORDER BY reputation DESC, user_id LIMIT @limit",
            new { guildId = (long)guildId, limit }, cancellationToken: ct));
        return rows.Select(r => ((ulong)r.UserId, r.Credits, r.Rep)).ToList();
    }

    /// <summary>Total Org Credits held for members (money the org owes them).</summary>
    public async Task<long> TotalCreditsAsync(ulong guildId, CancellationToken ct)
    {
        await using var connection = await db.OpenAsync(ct);
        return await connection.ExecuteScalarAsync<long?>(new CommandDefinition(
            "SELECT SUM(credits) FROM accounts_members WHERE guild_id = @guildId", new { guildId = (long)guildId }, cancellationToken: ct)) ?? 0;
    }
}
