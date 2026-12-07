using Discord;
using OrgBot.Abstractions.Ui;

namespace OrgBot.Modules.Stocks;

public sealed class StocksMenu(StocksService stocks, StocksAccess access) : IAddonMenu
{
    public string AddonId => StocksAccess.AddonId;

    public string Label => "Stocks";

    public int Order => 30;

    public Task<MenuPage> BuildAsync(IGuildUser member, CancellationToken cancellationToken) => BuildHomeAsync(member, null, cancellationToken);

    public async Task<MenuPage> BuildHomeAsync(IGuildUser member, string? notice, CancellationToken ct)
    {
        var isFinance = await access.IsFinanceAsync(member, ct);
        var credits = stocks.Accounts is { } accounts ? (await accounts.GetAsync(member.Id, ct)).Credits : (long?)null;
        return StocksViews.Home(
            await stocks.GetMarketAsync(ct),
            await stocks.GetHoldingAsync(member.Id, ct),
            credits,
            (await stocks.ListOpenCashoutsAsync(member.Id, ct)).Count,
            isFinance,
            isFinance ? (await stocks.ListOpenCashoutsAsync(null, ct)).Count : 0,
            notice);
    }

    public async Task<MenuPage?> BuildSettingsAsync(IGuildUser admin, CancellationToken cancellationToken) =>
        StocksViews.Settings(await access.GetCashoutChannelAsync(cancellationToken));
}
