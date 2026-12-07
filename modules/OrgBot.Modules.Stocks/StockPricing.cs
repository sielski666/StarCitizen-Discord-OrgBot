namespace OrgBot.Modules.Stocks;

/// <summary>
/// The price formula. Each day starts at the previous close. Net buying pushes the price up and net selling pushes it
/// down, plus any nudge Finance made today; the move is capped per day and kept between the floor and ceiling.
/// </summary>
public static class StockPricing
{
    public static long Price(long dayOpen, long netUnits, int manualBps, StocksOptions o)
    {
        var cap = Math.Max(0, o.DailyMoveCapBps);
        var demandBps = netUnits / Math.Max(1, o.DemandStepUnits) * o.DemandSensitivityBps;
        var moveBps = Math.Clamp(demandBps + manualBps, -cap, cap);
        var raw = (long)Math.Round(dayOpen * (10000.0 + moveBps) / 10000.0);
        return Clamp(raw, o);
    }

    public static long Clamp(long price, StocksOptions o) => Math.Clamp(price, Math.Max(1, o.MinPrice), Math.Max(Math.Max(1, o.MinPrice), o.MaxPrice));

    /// <summary>Starts a new day if the date has changed.</summary>
    public static MarketState Roll(MarketState state, DateOnly today) =>
        state.Day == today ? state : state with { DayOpen = state.Price, DayHigh = state.Price, DayLow = state.Price, Day = today, NetUnits = 0, ManualBps = 0 };

    /// <summary>Applies a trade (positive = bought, negative = sold) and recomputes the price.</summary>
    public static MarketState Trade(MarketState state, long units, StocksOptions o, DateTimeOffset now) =>
        Reprice(state with { NetUnits = state.NetUnits + units, UpdatedAt = now }, o);

    /// <summary>Finance moves the price by <paramref name="bps"/> (within today's cap).</summary>
    public static MarketState Nudge(MarketState state, int bps, StocksOptions o, DateTimeOffset now) =>
        Reprice(state with { ManualBps = Math.Clamp(state.ManualBps + bps, -o.DailyMoveCapBps * 2, o.DailyMoveCapBps * 2), UpdatedAt = now }, o);

    /// <summary>Finance sets the price outright: today restarts from it.</summary>
    public static MarketState Set(MarketState state, long price, StocksOptions o, DateTimeOffset now)
    {
        var p = Clamp(price, o);
        return state with { Price = p, DayOpen = p, DayHigh = p, DayLow = p, NetUnits = 0, ManualBps = 0, UpdatedAt = now };
    }

    private static MarketState Reprice(MarketState s, StocksOptions o)
    {
        var price = Price(s.DayOpen, s.NetUnits, s.ManualBps, o);
        return s with { Price = price, DayHigh = Math.Max(s.DayHigh, price), DayLow = Math.Min(s.DayLow, price) };
    }

    public static string Percent(int bps) => (bps >= 0 ? "+" : "") + (bps / 100.0).ToString("0.00") + "%";
}
