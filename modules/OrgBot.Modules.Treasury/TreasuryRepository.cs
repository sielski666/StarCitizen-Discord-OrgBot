using Dapper;
using OrgBot.Abstractions.Data;

namespace OrgBot.Modules.Treasury;

/// <summary>Balance plus an append-only history. Tables are prefixed <c>treasury_</c>.</summary>
public sealed class TreasuryRepository(IDbConnectionFactory db)
{
    public async Task EnsureSchemaAsync(CancellationToken ct)
    {
        await using var connection = await db.OpenAsync(ct);
        await connection.ExecuteAsync(new CommandDefinition("""
            CREATE TABLE IF NOT EXISTS treasury_balance (
                guild_id   INTEGER PRIMARY KEY,
                amount     INTEGER NOT NULL,
                updated_by INTEGER,
                updated_at TEXT
            );
            CREATE TABLE IF NOT EXISTS treasury_ledger (
                id            INTEGER PRIMARY KEY AUTOINCREMENT,
                guild_id      INTEGER NOT NULL,
                kind          TEXT    NOT NULL,
                delta         INTEGER NOT NULL,
                balance_after INTEGER NOT NULL,
                actor         INTEGER NOT NULL,
                note          TEXT,
                created_at    TEXT    NOT NULL
            );
            CREATE INDEX IF NOT EXISTS treasury_ledger_guild ON treasury_ledger (guild_id, id);
            CREATE TABLE IF NOT EXISTS treasury_payouts (
                id         INTEGER PRIMARY KEY AUTOINCREMENT,
                guild_id   INTEGER NOT NULL,
                ledger_id  INTEGER NOT NULL REFERENCES treasury_ledger (id),
                user_id    INTEGER NOT NULL,
                amount     INTEGER NOT NULL,
                source     TEXT    NOT NULL,
                reference  TEXT    NOT NULL,
                created_at TEXT    NOT NULL
            );
            CREATE INDEX IF NOT EXISTS treasury_payouts_user ON treasury_payouts (guild_id, user_id, id);
            """, cancellationToken: ct));
    }

    public async Task<TreasuryStatus> GetStatusAsync(ulong guildId, CancellationToken ct)
    {
        await using var connection = await db.OpenAsync(ct);
        var row = await connection.QuerySingleOrDefaultAsync<(long Amount, long? UpdatedBy, string? UpdatedAt)>(new CommandDefinition(
            "SELECT amount, updated_by, updated_at FROM treasury_balance WHERE guild_id = @guildId",
            new { guildId = (long)guildId }, cancellationToken: ct));
        return new TreasuryStatus(row.Amount, (ulong?)row.UpdatedBy, row.UpdatedAt is null ? null : DateTimeOffset.Parse(row.UpdatedAt));
    }

    /// <summary>
    /// Reads the balance, lets <paramref name="compute"/> decide the new one, then saves the balance and a history entry
    /// in one transaction. Returns null (and changes nothing) if <paramref name="compute"/> returns null.
    /// </summary>
    public async Task<TreasuryEntry?> ApplyAsync(ulong guildId, TreasuryEntryKind kind, Func<long, long?> compute,
        ulong actor, string? note, DateTimeOffset now, CancellationToken ct)
    {
        await using var connection = await db.OpenAsync(ct);
        await using var tx = await connection.BeginTransactionAsync(ct);
        var current = await connection.ExecuteScalarAsync<long?>(new CommandDefinition(
            "SELECT amount FROM treasury_balance WHERE guild_id = @guildId", new { guildId = (long)guildId }, tx, cancellationToken: ct)) ?? 0;
        if (compute(current) is not { } next)
        {
            return null;
        }

        var stamp = now.ToString("O");
        await connection.ExecuteAsync(new CommandDefinition("""
            INSERT INTO treasury_balance (guild_id, amount, updated_by, updated_at) VALUES (@guildId, @next, @actor, @stamp)
            ON CONFLICT (guild_id) DO UPDATE SET amount = excluded.amount, updated_by = excluded.updated_by, updated_at = excluded.updated_at
            """, new { guildId = (long)guildId, next, actor = (long)actor, stamp }, tx, cancellationToken: ct));
        var id = await connection.ExecuteScalarAsync<long>(new CommandDefinition("""
            INSERT INTO treasury_ledger (guild_id, kind, delta, balance_after, actor, note, created_at)
            VALUES (@guildId, @kind, @delta, @next, @actor, @note, @stamp);
            SELECT last_insert_rowid();
            """, new { guildId = (long)guildId, kind = kind.ToString(), delta = next - current, next, actor = (long)actor, note, stamp },
            tx, cancellationToken: ct));
        await tx.CommitAsync(ct);
        return new TreasuryEntry(id, kind, next - current, next, actor, note, now);
    }

    /// <summary>Takes the total out of the balance and records who got what, all in one transaction.</summary>
    public async Task<TreasuryEntry?> PayOutAsync(ulong guildId, IReadOnlyList<(ulong UserId, long Amount)> payouts, string source,
        string reference, string description, ulong approvedBy, bool allowNegative, DateTimeOffset now, CancellationToken ct)
    {
        var total = payouts.Sum(p => p.Amount);
        await using var connection = await db.OpenAsync(ct);
        await using var tx = await connection.BeginTransactionAsync(ct);
        var current = await connection.ExecuteScalarAsync<long?>(new CommandDefinition(
            "SELECT amount FROM treasury_balance WHERE guild_id = @guildId", new { guildId = (long)guildId }, tx, cancellationToken: ct)) ?? 0;
        var next = current - total;
        if (next < 0 && !allowNegative)
        {
            return null;
        }

        var stamp = now.ToString("O");
        await connection.ExecuteAsync(new CommandDefinition("""
            INSERT INTO treasury_balance (guild_id, amount, updated_by, updated_at) VALUES (@guildId, @next, @approvedBy, @stamp)
            ON CONFLICT (guild_id) DO UPDATE SET amount = excluded.amount, updated_by = excluded.updated_by, updated_at = excluded.updated_at
            """, new { guildId = (long)guildId, next, approvedBy = (long)approvedBy, stamp }, tx, cancellationToken: ct));
        var ledgerId = await connection.ExecuteScalarAsync<long>(new CommandDefinition("""
            INSERT INTO treasury_ledger (guild_id, kind, delta, balance_after, actor, note, created_at)
            VALUES (@guildId, 'Payout', @delta, @next, @approvedBy, @description, @stamp);
            SELECT last_insert_rowid();
            """, new { guildId = (long)guildId, delta = -total, next, approvedBy = (long)approvedBy, description, stamp },
            tx, cancellationToken: ct));
        foreach (var (userId, amount) in payouts)
        {
            await connection.ExecuteAsync(new CommandDefinition("""
                INSERT INTO treasury_payouts (guild_id, ledger_id, user_id, amount, source, reference, created_at)
                VALUES (@guildId, @ledgerId, @userId, @amount, @source, @reference, @stamp)
                """, new { guildId = (long)guildId, ledgerId, userId = (long)userId, amount, source, reference, stamp }, tx, cancellationToken: ct));
        }

        await tx.CommitAsync(ct);
        return new TreasuryEntry(ledgerId, TreasuryEntryKind.Payout, -total, next, approvedBy, description, now);
    }

    public async Task<MemberEarnings> GetEarningsAsync(ulong guildId, ulong userId, int recent, CancellationToken ct)
    {
        await using var connection = await db.OpenAsync(ct);
        var total = await connection.ExecuteScalarAsync<long?>(new CommandDefinition(
            "SELECT SUM(amount) FROM treasury_payouts WHERE guild_id = @guildId AND user_id = @userId",
            new { guildId = (long)guildId, userId = (long)userId }, cancellationToken: ct)) ?? 0;
        var rows = await connection.QueryAsync<(long Amount, string Source, string Reference, string? Note, string CreatedAt)>(new CommandDefinition("""
            SELECT p.amount, p.source, p.reference, l.note, p.created_at FROM treasury_payouts p
            JOIN treasury_ledger l ON l.id = p.ledger_id
            WHERE p.guild_id = @guildId AND p.user_id = @userId ORDER BY p.id DESC LIMIT @recent
            """, new { guildId = (long)guildId, userId = (long)userId, recent }, cancellationToken: ct));
        return new MemberEarnings(total, rows.Select(r => new MemberPayout(r.Amount, r.Source, r.Reference, r.Note, DateTimeOffset.Parse(r.CreatedAt))).ToList());
    }

    /// <summary>
    /// Re-adds the history from the last time the balance was corrected and compares it with the stored balance.
    /// They only differ if the database was edited by hand.
    /// </summary>
    public async Task<TreasuryReconcile> ReconcileAsync(ulong guildId, CancellationToken ct)
    {
        await using var connection = await db.OpenAsync(ct);
        var args = new { guildId = (long)guildId };
        var stored = await connection.ExecuteScalarAsync<long?>(new CommandDefinition(
            "SELECT amount FROM treasury_balance WHERE guild_id = @guildId", args, cancellationToken: ct)) ?? 0;
        var baseline = await connection.QuerySingleOrDefaultAsync<(long Id, long Balance, string CreatedAt)?>(new CommandDefinition(
            "SELECT id, balance_after, created_at FROM treasury_ledger WHERE guild_id = @guildId AND kind = 'Set' ORDER BY id DESC LIMIT 1",
            args, cancellationToken: ct));
        var since = await connection.ExecuteScalarAsync<long?>(new CommandDefinition(
            "SELECT SUM(delta) FROM treasury_ledger WHERE guild_id = @guildId AND id > @after",
            new { guildId = (long)guildId, after = baseline?.Id ?? 0 }, cancellationToken: ct)) ?? 0;
        var fromHistory = (baseline?.Balance ?? 0) + since;
        return new TreasuryReconcile(stored, fromHistory, baseline is { } b ? DateTimeOffset.Parse(b.CreatedAt) : null);
    }

    public async Task<IReadOnlyList<TreasuryEntry>> GetHistoryAsync(ulong guildId, int limit, CancellationToken ct)
    {
        await using var connection = await db.OpenAsync(ct);
        var rows = await connection.QueryAsync<(long Id, string Kind, long Delta, long BalanceAfter, long Actor, string? Note, string CreatedAt)>(
            new CommandDefinition("""
                SELECT id, kind, delta, balance_after, actor, note, created_at FROM treasury_ledger
                WHERE guild_id = @guildId ORDER BY id DESC LIMIT @limit
                """, new { guildId = (long)guildId, limit }, cancellationToken: ct));
        return rows.Select(r => new TreasuryEntry(r.Id, Enum.Parse<TreasuryEntryKind>(r.Kind), r.Delta, r.BalanceAfter,
            (ulong)r.Actor, r.Note, DateTimeOffset.Parse(r.CreatedAt))).ToList();
    }
}
