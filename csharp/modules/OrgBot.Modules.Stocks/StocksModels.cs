namespace OrgBot.Modules.Stocks;

public sealed record Holding(long Shares, long Locked)
{
    public long Available => Shares - Locked;
}

/// <summary>Today's market. Rolls over at midnight UTC: the closing price becomes the next day's opening price.</summary>
public sealed record MarketState(long Price, long DayOpen, long DayHigh, long DayLow, DateOnly Day, long NetUnits, int ManualBps, DateTimeOffset UpdatedAt);

public sealed record MarketView(MarketState State, long WeekAgoPrice, long TotalShares, StocksOptions Options)
{
    public int ChangeTodayBps => Bps(State.DayOpen, State.Price);

    public int ChangeWeekBps => Bps(WeekAgoPrice, State.Price);

    private static int Bps(long from, long to) => from <= 0 ? 0 : (int)Math.Round((to - from) * 10000.0 / from);
}

public enum CashoutStatus
{
    Pending,
    Approved,
    Paying,
    Paid,
    Rejected,
    Withdrawn,
}

/// <summary>A member selling stocks back to the org for aUEC. The stocks are locked until it's paid or rejected.</summary>
public sealed record Cashout(long Id, ulong UserId, long Shares, long Price, CashoutStatus Status, DateTimeOffset CreatedAt,
    ulong? HandledBy, string? Note, ulong CardChannelId, ulong CardMessageId)
{
    public long Payout => Shares * Price;

    public bool IsOpen => Status is CashoutStatus.Pending or CashoutStatus.Approved or CashoutStatus.Paying;
}

public sealed record StockResult(bool Succeeded, string Message, Cashout? Cashout = null);

public sealed record MarketDto(long Price, long DayOpen, int ChangeTodayBps, int ChangeWeekBps, long TotalShares);

public sealed record CashoutDto(string Id, string UserId, long Shares, long Price, long Payout, string Status, DateTimeOffset CreatedAt)
{
    public static CashoutDto From(Cashout c) =>
        new(c.Id.ToString(), c.UserId.ToString(), c.Shares, c.Price, c.Payout, c.Status.ToString().ToLowerInvariant(), c.CreatedAt);
}
