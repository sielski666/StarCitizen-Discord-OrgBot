using System.Data.Common;
using Dapper;
using OrgBot.Abstractions.Data;

namespace OrgBot.Modules.Stocks;

/// <summary>Holdings, market and cash-outs. Tables are prefixed <c>stocks_</c>.</summary>
public sealed class StocksRepository(IDbConnectionFactory db)
{
    public async Task EnsureSchemaAsync(CancellationToken ct)
    {
        await using var connection = await db.OpenAsync(ct);
        await connection.ExecuteAsync(new CommandDefinition("""
            CREATE TABLE IF NOT EXISTS stocks_holdings (
                guild_id INTEGER NOT NULL,
                user_id  INTEGER NOT NULL,
                shares   INTEGER NOT NULL DEFAULT 0,
                locked   INTEGER NOT NULL DEFAULT 0,
                PRIMARY KEY (guild_id, user_id)
            );
            CREATE TABLE IF NOT EXISTS stocks_market (
                guild_id   INTEGER PRIMARY KEY,
                price      INTEGER NOT NULL,
                day_open   INTEGER NOT NULL,
                day_high   INTEGER NOT NULL,
                day_low    INTEGER NOT NULL,
                day        TEXT    NOT NULL,
                net_units  INTEGER NOT NULL DEFAULT 0,
                manual_bps INTEGER NOT NULL DEFAULT 0,
                updated_at TEXT    NOT NULL
            );
            CREATE TABLE IF NOT EXISTS stocks_price_history (
                id         INTEGER PRIMARY KEY AUTOINCREMENT,
                guild_id   INTEGER NOT NULL,
                price      INTEGER NOT NULL,
                created_at TEXT    NOT NULL
            );
            CREATE INDEX IF NOT EXISTS stocks_price_history_time ON stocks_price_history (guild_id, created_at);
            CREATE TABLE IF NOT EXISTS stocks_trades (
                id         INTEGER PRIMARY KEY AUTOINCREMENT,
                guild_id   INTEGER NOT NULL,
                user_id    INTEGER NOT NULL,
                side       TEXT    NOT NULL,
                shares     INTEGER NOT NULL,
                price      INTEGER NOT NULL,
                created_at TEXT    NOT NULL
            );
            CREATE TABLE IF NOT EXISTS stocks_cashouts (
                id              INTEGER PRIMARY KEY AUTOINCREMENT,
                guild_id        INTEGER NOT NULL,
                user_id         INTEGER NOT NULL,
                shares          INTEGER NOT NULL,
                price           INTEGER NOT NULL,
                status          TEXT    NOT NULL,
                created_at      TEXT    NOT NULL,
                updated_at      TEXT    NOT NULL,
                handled_by      INTEGER,
                note            TEXT,
                card_channel_id INTEGER NOT NULL DEFAULT 0,
                card_message_id INTEGER NOT NULL DEFAULT 0
            );
            CREATE INDEX IF NOT EXISTS stocks_cashouts_status ON stocks_cashouts (guild_id, status, id);
            -- A crash while paying leaves a cash-out 'Paying'; hand it back to Finance to check and press Mark paid again.
            UPDATE stocks_cashouts SET status = 'Approved', note = 'Check in-game whether this was paid before paying again.'
            WHERE status = 'Paying';
            """, cancellationToken: ct));
    }

    // ---- Market ----

    /// <summary>Reads today's market (rolling the day over and creating it if needed), applies <paramref name="change"/>, saves.</summary>
    public async Task<MarketState> UpdateMarketAsync(ulong guildId, Func<MarketState, MarketState> change, long basePrice, DateTimeOffset now,
        CancellationToken ct, DbConnection? connection = null, DbTransaction? tx = null)
    {
        var own = connection is null;
        connection ??= await db.OpenAsync(ct);
        try
        {
            tx ??= own ? await connection.BeginTransactionAsync(ct) : null;
            var today = DateOnly.FromDateTime(now.UtcDateTime);
            var row = await connection.QuerySingleOrDefaultAsync<(long Price, long Open, long High, long Low, string Day, long Net, long Manual, string UpdatedAt)?>(
                new CommandDefinition("SELECT price, day_open, day_high, day_low, day, net_units, manual_bps, updated_at FROM stocks_market WHERE guild_id = @guildId",
                    new { guildId = (long)guildId }, tx, cancellationToken: ct));
            var state = row is { } r
                ? new MarketState(r.Price, r.Open, r.High, r.Low, DateOnly.Parse(r.Day), r.Net, (int)r.Manual, DateTimeOffset.Parse(r.UpdatedAt))
                : new MarketState(basePrice, basePrice, basePrice, basePrice, today, 0, 0, now);
            var before = state.Price;
            state = change(StockPricing.Roll(state, today));
            await connection.ExecuteAsync(new CommandDefinition("""
                INSERT INTO stocks_market (guild_id, price, day_open, day_high, day_low, day, net_units, manual_bps, updated_at)
                VALUES (@guildId, @Price, @DayOpen, @DayHigh, @DayLow, @day, @NetUnits, @ManualBps, @updated)
                ON CONFLICT (guild_id) DO UPDATE SET price = excluded.price, day_open = excluded.day_open, day_high = excluded.day_high,
                    day_low = excluded.day_low, day = excluded.day, net_units = excluded.net_units, manual_bps = excluded.manual_bps,
                    updated_at = excluded.updated_at
                """, new
            {
                guildId = (long)guildId, state.Price, state.DayOpen, state.DayHigh, state.DayLow, day = state.Day.ToString("yyyy-MM-dd"),
                state.NetUnits, state.ManualBps, updated = state.UpdatedAt.ToString("O"),
            }, tx, cancellationToken: ct));
            if (state.Price != before || row is null)
            {
                await connection.ExecuteAsync(new CommandDefinition(
                    "INSERT INTO stocks_price_history (guild_id, price, created_at) VALUES (@guildId, @price, @now)",
                    new { guildId = (long)guildId, price = state.Price, now = now.ToString("O") }, tx, cancellationToken: ct));
            }

            if (own)
            {
                await tx!.CommitAsync(ct);
            }

            return state;
        }
        finally
        {
            if (own)
            {
                await connection.DisposeAsync();
            }
        }
    }

    /// <summary>The price at or before <paramref name="when"/>, or the oldest known price.</summary>
    public async Task<long?> PriceAtAsync(ulong guildId, DateTimeOffset when, CancellationToken ct)
    {
        await using var connection = await db.OpenAsync(ct);
        var args = new { guildId = (long)guildId, when = when.ToString("O") };
        return await connection.ExecuteScalarAsync<long?>(new CommandDefinition(
                   "SELECT price FROM stocks_price_history WHERE guild_id = @guildId AND created_at <= @when ORDER BY created_at DESC, id DESC LIMIT 1",
                   args, cancellationToken: ct))
               ?? await connection.ExecuteScalarAsync<long?>(new CommandDefinition(
                   "SELECT price FROM stocks_price_history WHERE guild_id = @guildId ORDER BY created_at, id LIMIT 1", args, cancellationToken: ct));
    }

    public async Task<long> TotalSharesAsync(ulong guildId, CancellationToken ct)
    {
        await using var connection = await db.OpenAsync(ct);
        return await connection.ExecuteScalarAsync<long?>(new CommandDefinition(
            "SELECT SUM(shares) FROM stocks_holdings WHERE guild_id = @guildId", new { guildId = (long)guildId }, cancellationToken: ct)) ?? 0;
    }

    // ---- Holdings ----

    public async Task<Holding> GetHoldingAsync(ulong guildId, ulong userId, CancellationToken ct)
    {
        await using var connection = await db.OpenAsync(ct);
        var row = await connection.QuerySingleOrDefaultAsync<(long Shares, long Locked)>(new CommandDefinition(
            "SELECT shares, locked FROM stocks_holdings WHERE guild_id = @guildId AND user_id = @userId",
            new { guildId = (long)guildId, userId = (long)userId }, cancellationToken: ct));
        return new Holding(row.Shares, row.Locked);
    }

    /// <summary>Adds bought stocks, records the trade and moves the price, in one transaction.</summary>
    public async Task<MarketState> BuyAsync(ulong guildId, ulong userId, long shares, long price, StocksOptions options, DateTimeOffset now, CancellationToken ct)
    {
        await using var connection = await db.OpenAsync(ct);
        await using var tx = await connection.BeginTransactionAsync(ct);
        await connection.ExecuteAsync(new CommandDefinition("""
            INSERT INTO stocks_holdings (guild_id, user_id, shares, locked) VALUES (@guildId, @userId, @shares, 0)
            ON CONFLICT (guild_id, user_id) DO UPDATE SET shares = shares + excluded.shares
            """, new { guildId = (long)guildId, userId = (long)userId, shares }, tx, cancellationToken: ct));
        await RecordTradeAsync(connection, tx, guildId, userId, "buy", shares, price, now, ct);
        var market = await UpdateMarketAsync(guildId, s => StockPricing.Trade(s, shares, options, now), options.BasePrice, now, ct, connection, tx);
        await tx.CommitAsync(ct);
        return market;
    }

    /// <summary>
    /// Locks stocks and opens a cash-out request at today's price, in one transaction. Null if the member doesn't have
    /// enough unlocked stocks.
    /// </summary>
    public async Task<(Cashout Cashout, MarketState Market)?> RequestCashoutAsync(ulong guildId, ulong userId, long shares, StocksOptions options,
        DateTimeOffset now, CancellationToken ct)
    {
        await using var connection = await db.OpenAsync(ct);
        await using var tx = await connection.BeginTransactionAsync(ct);
        var locked = await connection.ExecuteAsync(new CommandDefinition("""
            UPDATE stocks_holdings SET locked = locked + @shares
            WHERE guild_id = @guildId AND user_id = @userId AND shares - locked >= @shares
            """, new { guildId = (long)guildId, userId = (long)userId, shares }, tx, cancellationToken: ct));
        if (locked != 1)
        {
            return null;
        }

        var priceNow = (await UpdateMarketAsync(guildId, s => s, options.BasePrice, now, ct, connection, tx)).Price;
        var stamp = now.ToString("O");
        var id = await connection.ExecuteScalarAsync<long>(new CommandDefinition("""
            INSERT INTO stocks_cashouts (guild_id, user_id, shares, price, status, created_at, updated_at)
            VALUES (@guildId, @userId, @shares, @priceNow, 'Pending', @stamp, @stamp);
            SELECT last_insert_rowid();
            """, new { guildId = (long)guildId, userId = (long)userId, shares, priceNow, stamp }, tx, cancellationToken: ct));
        await RecordTradeAsync(connection, tx, guildId, userId, "sell", shares, priceNow, now, ct);
        var market = await UpdateMarketAsync(guildId, s => StockPricing.Trade(s, -shares, options, now), options.BasePrice, now, ct, connection, tx);
        await tx.CommitAsync(ct);
        return (new Cashout(id, userId, shares, priceNow, CashoutStatus.Pending, now, null, null, 0, 0), market);
    }

    // ---- Cash-outs ----

    public async Task<Cashout?> GetCashoutAsync(ulong guildId, long id, CancellationToken ct)
    {
        await using var connection = await db.OpenAsync(ct);
        var row = await connection.QuerySingleOrDefaultAsync<CashoutRow>(new CommandDefinition(
            SelectCashouts + " WHERE guild_id = @guildId AND id = @id", new { guildId = (long)guildId, id }, cancellationToken: ct));
        return row?.ToCashout();
    }

    public async Task<IReadOnlyList<Cashout>> ListCashoutsAsync(ulong guildId, ulong? userId, CashoutStatus[] statuses, int limit, CancellationToken ct)
    {
        await using var connection = await db.OpenAsync(ct);
        var rows = await connection.QueryAsync<CashoutRow>(new CommandDefinition($"""
            {SelectCashouts} WHERE guild_id = @guildId AND status IN @statuses {(userId is null ? "" : "AND user_id = @userId")}
            ORDER BY id DESC LIMIT @limit
            """, new { guildId = (long)guildId, userId = (long?)userId, statuses = statuses.Select(s => s.ToString()).ToArray(), limit },
            cancellationToken: ct));
        return rows.Select(r => r.ToCashout()).ToList();
    }

    public async Task<IReadOnlyDictionary<CashoutStatus, int>> CountCashoutsAsync(ulong guildId, CancellationToken ct)
    {
        await using var connection = await db.OpenAsync(ct);
        var rows = await connection.QueryAsync<(string Status, long Count)>(new CommandDefinition(
            "SELECT status, COUNT(*) FROM stocks_cashouts WHERE guild_id = @guildId GROUP BY status", new { guildId = (long)guildId }, cancellationToken: ct));
        return rows.ToDictionary(r => Enum.Parse<CashoutStatus>(r.Status), r => (int)r.Count);
    }

    public async Task SetCashoutCardAsync(ulong guildId, long id, ulong channelId, ulong messageId, CancellationToken ct)
    {
        await using var connection = await db.OpenAsync(ct);
        await connection.ExecuteAsync(new CommandDefinition(
            "UPDATE stocks_cashouts SET card_channel_id = @channelId, card_message_id = @messageId WHERE guild_id = @guildId AND id = @id",
            new { guildId = (long)guildId, id, channelId = (long)channelId, messageId = (long)messageId }, cancellationToken: ct));
    }

    /// <summary>
    /// Moves a cash-out between states if it's in one of <paramref name="from"/>. Atomic, so two clicks can't both win.
    /// Going to Rejected/Withdrawn unlocks the stocks; going to Paid removes them, in the same transaction.
    /// </summary>
    public async Task<bool> TransitionCashoutAsync(ulong guildId, long id, CashoutStatus[] from, CashoutStatus to, ulong? handledBy, string? note,
        DateTimeOffset now, CancellationToken ct)
    {
        await using var connection = await db.OpenAsync(ct);
        await using var tx = await connection.BeginTransactionAsync(ct);
        var cashout = (await connection.QuerySingleOrDefaultAsync<CashoutRow>(new CommandDefinition(
            SelectCashouts + " WHERE guild_id = @guildId AND id = @id", new { guildId = (long)guildId, id }, tx, cancellationToken: ct)))?.ToCashout();
        if (cashout is null || !from.Contains(cashout.Status))
        {
            return false;
        }

        await connection.ExecuteAsync(new CommandDefinition("""
            UPDATE stocks_cashouts SET status = @to, updated_at = @now, handled_by = COALESCE(@handledBy, handled_by), note = COALESCE(@note, note)
            WHERE guild_id = @guildId AND id = @id
            """, new { guildId = (long)guildId, id, to = to.ToString(), now = now.ToString("O"), handledBy = (long?)handledBy, note }, tx, cancellationToken: ct));
        var holdingChange = to switch
        {
            CashoutStatus.Rejected or CashoutStatus.Withdrawn => "locked = locked - @shares",
            CashoutStatus.Paid => "locked = locked - @shares, shares = shares - @shares",
            _ => null,
        };
        if (holdingChange is not null)
        {
            await connection.ExecuteAsync(new CommandDefinition(
                $"UPDATE stocks_holdings SET {holdingChange} WHERE guild_id = @guildId AND user_id = @userId",
                new { guildId = (long)guildId, userId = (long)cashout.UserId, shares = cashout.Shares }, tx, cancellationToken: ct));
        }

        await tx.CommitAsync(ct);
        return true;
    }

    private static Task RecordTradeAsync(DbConnection connection, DbTransaction tx, ulong guildId, ulong userId, string side, long shares, long price,
        DateTimeOffset now, CancellationToken ct) =>
        connection.ExecuteAsync(new CommandDefinition("""
            INSERT INTO stocks_trades (guild_id, user_id, side, shares, price, created_at) VALUES (@guildId, @userId, @side, @shares, @price, @now)
            """, new { guildId = (long)guildId, userId = (long)userId, side, shares, price, now = now.ToString("O") }, tx, cancellationToken: ct));

    private const string SelectCashouts = """
        SELECT id AS Id, user_id AS UserId, shares AS Shares, price AS Price, status AS Status, created_at AS CreatedAt,
               handled_by AS HandledBy, note AS Note, card_channel_id AS CardChannelId, card_message_id AS CardMessageId
        FROM stocks_cashouts
        """;

    private sealed class CashoutRow
    {
        public long Id { get; init; }
        public long UserId { get; init; }
        public long Shares { get; init; }
        public long Price { get; init; }
        public string Status { get; init; } = "";
        public string CreatedAt { get; init; } = "";
        public long? HandledBy { get; init; }
        public string? Note { get; init; }
        public long CardChannelId { get; init; }
        public long CardMessageId { get; init; }

        public Cashout ToCashout() => new(Id, (ulong)UserId, Shares, Price, Enum.Parse<CashoutStatus>(Status), DateTimeOffset.Parse(CreatedAt),
            (ulong?)HandledBy, Note, (ulong)CardChannelId, (ulong)CardMessageId);
    }
}
