namespace OrgBot.Modules.Stocks;

/// <summary><c>Modules:Settings:stocks</c> in appsettings. Prices are in aUEC; bps = hundredths of a percent.</summary>
public sealed class StocksOptions
{
    /// <summary>Price on the first day.</summary>
    public long BasePrice { get; set; } = 100_000;

    public long MinPrice { get; set; } = 50_000;

    public long MaxPrice { get; set; } = 250_000;

    /// <summary>Most the price can move in one day, from that day's opening price (500 = 5%).</summary>
    public int DailyMoveCapBps { get; set; } = 500;

    /// <summary>How much the price moves for every <see cref="DemandStepUnits"/> net stocks bought (50 = 0.5%).</summary>
    public int DemandSensitivityBps { get; set; } = 50;

    public int DemandStepUnits { get; set; } = 100;

    /// <summary>Largest single buy or cash-out, to stop typos like 1000000 stocks.</summary>
    public int MaxStocksPerTrade { get; set; } = 10_000;
}
