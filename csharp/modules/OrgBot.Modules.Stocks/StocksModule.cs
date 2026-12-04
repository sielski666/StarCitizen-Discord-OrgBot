using Discord;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using OrgBot.Abstractions.Capabilities;
using OrgBot.Abstractions.Modules;
using OrgBot.Abstractions.Security;
using OrgBot.Abstractions.Ui;

namespace OrgBot.Modules.Stocks;

/// <summary>
/// Org stocks: members buy with Org Credits, the price follows demand (capped per day), and members sell back through
/// cash-out requests that Finance approves and pays in aUEC.
/// </summary>
public sealed class StocksModule : IWebModule
{
    private IDisposable? _cards;

    public ModuleInfo Info { get; } = new("stocks", "Stocks", "1.0.0",
        "Members buy org stocks with Org Credits and cash them out for aUEC, approved by Finance.")
    {
        DependsOn = ["accounts"],
    };

    public void ConfigureServices(IServiceCollection services, ModuleContext context)
    {
        services.Configure<StocksOptions>(context.Configuration);
        services.AddSingleton<StocksRepository>();
        services.AddSingleton<StocksService>();
        services.AddSingleton<StocksAccess>();
        services.AddSingleton<CashoutCards>();
        services.AddSingleton<StocksMenu>();
        services.AddSingleton<IAddonMenu>(sp => sp.GetRequiredService<StocksMenu>());
        services.AddSingleton<IAddonHealth, StocksHealth>();
        services.AddSingleton<IAccountSummary, StocksSummary>();
    }

    public async Task StartAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        await services.GetRequiredService<StocksRepository>().EnsureSchemaAsync(cancellationToken);
        _cards = services.GetRequiredService<CashoutCards>().Start();
    }

    public Task StopAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        _cards?.Dispose();
        _cards = null;
        return Task.CompletedTask;
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        var api = endpoints.MapGroup("/stocks/api").RequireAuthorization(OrgPolicies.Member).WithTags("stocks");
        api.MapGet("/market", async (StocksService stocks, CancellationToken ct) =>
        {
            var m = await stocks.GetMarketAsync(ct);
            return new MarketDto(m.State.Price, m.State.DayOpen, m.ChangeTodayBps, m.ChangeWeekBps, m.TotalShares);
        });
        api.MapGet("/mine", async (HttpContext http, StocksService stocks, CancellationToken ct) =>
        {
            var holding = await stocks.GetHoldingAsync(http.User.GetDiscordUserId(), ct);
            return new { holding.Shares, holding.Locked, holding.Available };
        });
    }
}

/// <summary>Adds the member's stocks to My account.</summary>
public sealed class StocksSummary(StocksService stocks) : IAccountSummary
{
    public string ProvidedBy => StocksAccess.AddonId;

    public int Order => 20;

    public async Task<IReadOnlyList<SummaryLine>> GetLinesAsync(ulong userId, CancellationToken cancellationToken = default)
    {
        var holding = await stocks.GetHoldingAsync(userId, cancellationToken);
        var price = (await stocks.GetMarketAsync(cancellationToken)).State.Price;
        return
        [
            new SummaryLine("Stocks", holding.Locked > 0 ? $"{holding.Shares:N0} ({holding.Locked:N0} in cash-outs)" : $"{holding.Shares:N0}"),
            new SummaryLine("Stocks are worth", $"{holding.Shares * price:N0} aUEC"),
        ];
    }
}

/// <summary>Checks where cash-out requests go.</summary>
public sealed class StocksHealth(StocksAccess access) : IAddonHealth
{
    public string AddonId => StocksAccess.AddonId;

    public async Task<IReadOnlyList<HealthItem>> CheckAsync(IGuild guild, CancellationToken cancellationToken) =>
    [
        await Health.ChannelAsync(guild, "cashout", "Cash-out channel", await access.GetCashoutChannelAsync(cancellationToken),
            "Not set: cash-out requests appear wherever the member pressed the button."),
    ];

    public async Task<string> FixAsync(IGuild guild, string key, CancellationToken cancellationToken)
    {
        var channel = await Health.CreateChannelAsync(guild, "stock-cashouts", "Stock cash-out requests for Finance.", isPublic: false);
        await access.SetCashoutChannelAsync(channel.Id, cancellationToken);
        return $"Created {channel.Mention} (private). Give your Finance role access to it.";
    }
}
