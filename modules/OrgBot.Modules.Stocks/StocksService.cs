using Microsoft.Extensions.Options;
using OrgBot.Abstractions.Capabilities;
using OrgBot.Abstractions.Discord;
using OrgBot.Abstractions.Events;

namespace OrgBot.Modules.Stocks;

/// <summary>
/// Stock market rules. Members buy with Org Credits (Accounts feature) and sell back through cash-out requests that
/// Finance approves and pays in aUEC (from the treasury when that's on). Publishes <c>stocks.market</c> and <c>stocks.cashout</c>.
/// </summary>
public sealed class StocksService(
    StocksRepository repository, IOrgGuild guild, IAddonServices addons, IOrgEventBus events, IOptionsMonitor<StocksOptions> options, TimeProvider time)
{
    public const string Source = "stocks";

    public StocksOptions Options => options.CurrentValue;

    public IMemberAccounts? Accounts => addons.GetActive<IMemberAccounts>();

    public IOrgWallet? Wallet => addons.GetActive<IOrgWallet>();

    public async Task<MarketView> GetMarketAsync(CancellationToken ct = default)
    {
        var now = time.GetUtcNow();
        var state = await repository.UpdateMarketAsync(guild.GuildId, s => s, Options.BasePrice, now, ct);
        var weekAgo = await repository.PriceAtAsync(guild.GuildId, now.AddDays(-7), ct) ?? state.Price;
        return new MarketView(state, weekAgo, await repository.TotalSharesAsync(guild.GuildId, ct), Options);
    }

    public Task<Holding> GetHoldingAsync(ulong userId, CancellationToken ct = default) => repository.GetHoldingAsync(guild.GuildId, userId, ct);

    public async Task<StockResult> BuyAsync(ulong userId, long shares, CancellationToken ct = default)
    {
        if (CheckSize(shares) is { } problem)
        {
            return new StockResult(false, problem);
        }

        if (Accounts is not { } accounts)
        {
            return new StockResult(false, "Stocks are bought with Org Credits. Ask an admin to turn on the **Accounts** feature.");
        }

        var price = (await GetMarketAsync(ct)).State.Price;
        var cost = checked(shares * price);
        var paid = await accounts.DebitAsync(userId, cost, "stock-buy", $"{shares:N0} stocks at {price:N0}", ct);
        if (!paid.Succeeded)
        {
            return new StockResult(false, $"{shares:N0} stocks cost {cost:N0} Org Credits, but you have {paid.BalanceAfter:N0}.");
        }

        MarketState market;
        try
        {
            market = await repository.BuyAsync(guild.GuildId, userId, shares, price, Options, time.GetUtcNow(), ct);
        }
        catch
        {
            await accounts.CreditAsync(userId, cost, "stock-refund", "Purchase failed", CancellationToken.None);
            throw;
        }

        await PublishMarketAsync(market, ct);
        return new StockResult(true, $"Bought **{shares:N0}** stocks at {price:N0} each for **{cost:N0}** Org Credits. " +
                                     $"You have {paid.BalanceAfter:N0} credits left. The price is now {market.Price:N0}.");
    }

    public async Task<StockResult> RequestCashoutAsync(ulong userId, long shares, CancellationToken ct = default)
    {
        if (CheckSize(shares) is { } problem)
        {
            return new StockResult(false, problem);
        }

        var requested = await repository.RequestCashoutAsync(guild.GuildId, userId, shares, Options, time.GetUtcNow(), ct);
        if (requested is not { } done)
        {
            var holding = await GetHoldingAsync(userId, ct);
            return new StockResult(false, $"You can only cash out stocks that aren't already waiting in a cash-out. " +
                                          $"You have {holding.Shares:N0}, of which {holding.Available:N0} are free.");
        }

        await PublishMarketAsync(done.Market, ct);
        await PublishCashoutAsync(done.Cashout, ct);
        return new StockResult(true,
            $"Cash-out **#{done.Cashout.Id}** sent to Finance: {shares:N0} stocks at {done.Cashout.Price:N0} = **{done.Cashout.Payout:N0} aUEC**. " +
            "The stocks are locked until Finance pays you or turns it down.", done.Cashout);
    }

    public Task<Cashout?> GetCashoutAsync(long id, CancellationToken ct = default) => repository.GetCashoutAsync(guild.GuildId, id, ct);

    public Task<IReadOnlyList<Cashout>> ListOpenCashoutsAsync(ulong? userId = null, CancellationToken ct = default) =>
        repository.ListCashoutsAsync(guild.GuildId, userId, [CashoutStatus.Pending, CashoutStatus.Approved, CashoutStatus.Paying], 25, ct);

    public Task<IReadOnlyList<Cashout>> ListRecentCashoutsAsync(ulong userId, CancellationToken ct = default) =>
        repository.ListCashoutsAsync(guild.GuildId, userId, Enum.GetValues<CashoutStatus>(), 10, ct);

    public Task<IReadOnlyDictionary<CashoutStatus, int>> CountCashoutsAsync(CancellationToken ct = default) =>
        repository.CountCashoutsAsync(guild.GuildId, ct);

    public Task SetCashoutCardAsync(long id, ulong channelId, ulong messageId, CancellationToken ct = default) =>
        repository.SetCashoutCardAsync(guild.GuildId, id, channelId, messageId, ct);

    public Task<StockResult> ApproveAsync(long id, ulong by, CancellationToken ct = default) =>
        MoveAsync(id, [CashoutStatus.Pending], CashoutStatus.Approved, by, null, "Approved. Send the aUEC in-game, then press **Mark paid**.", ct);

    public Task<StockResult> RejectAsync(long id, ulong by, string? reason, CancellationToken ct = default) =>
        MoveAsync(id, [CashoutStatus.Pending, CashoutStatus.Approved], CashoutStatus.Rejected, by, Clean(reason),
            "Turned down. The member's stocks are unlocked.", ct);

    /// <summary>The member changes their mind before Finance has approved it.</summary>
    public async Task<StockResult> WithdrawAsync(long id, ulong userId, CancellationToken ct = default)
    {
        if (await GetCashoutAsync(id, ct) is not { } cashout || cashout.UserId != userId)
        {
            return new StockResult(false, "That isn't your cash-out.");
        }

        return await MoveAsync(id, [CashoutStatus.Pending], CashoutStatus.Withdrawn, userId, null, "Withdrawn. Your stocks are unlocked.", ct);
    }

    /// <summary>Finance has paid the member: take it from the treasury (if on) and remove the stocks.</summary>
    public async Task<StockResult> MarkPaidAsync(long id, ulong by, CancellationToken ct = default)
    {
        var now = time.GetUtcNow();
        if (!await repository.TransitionCashoutAsync(guild.GuildId, id, [CashoutStatus.Approved], CashoutStatus.Paying, by, null, now, ct))
        {
            return new StockResult(false, await WrongStateAsync(id, ct));
        }

        var cashout = (await GetCashoutAsync(id, ct))!;
        if (Wallet is { } wallet)
        {
            var paid = await wallet.PayOutAsync(new WalletPayoutRequest(Source, $"cashout:{id}", $"Stock cash-out #{id}: {cashout.Shares:N0} stocks",
                [new WalletPayout(cashout.UserId, cashout.Payout)], by), ct);
            if (!paid.Succeeded)
            {
                await repository.TransitionCashoutAsync(guild.GuildId, id, [CashoutStatus.Paying], CashoutStatus.Approved, null, null, now, ct);
                return new StockResult(false, paid.Message, cashout);
            }
        }

        await repository.TransitionCashoutAsync(guild.GuildId, id, [CashoutStatus.Paying], CashoutStatus.Paid, by, null, now, ct);
        var done = (await GetCashoutAsync(id, ct))!;
        await PublishCashoutAsync(done, ct);
        return new StockResult(true, $"Cash-out #{id} paid: {done.Payout:N0} aUEC to <@{done.UserId}>." +
                                     (Wallet is null ? "" : " Taken from the treasury."), done);
    }

    public async Task<MarketState> NudgeAsync(int bps, CancellationToken ct = default)
    {
        var now = time.GetUtcNow();
        var market = await repository.UpdateMarketAsync(guild.GuildId, s => StockPricing.Nudge(s, bps, Options, now), Options.BasePrice, now, ct);
        await PublishMarketAsync(market, ct);
        return market;
    }

    public async Task<MarketState> SetPriceAsync(long price, CancellationToken ct = default)
    {
        var now = time.GetUtcNow();
        var market = await repository.UpdateMarketAsync(guild.GuildId, s => StockPricing.Set(s, price, Options, now), Options.BasePrice, now, ct);
        await PublishMarketAsync(market, ct);
        return market;
    }

    private string? CheckSize(long shares) =>
        shares < 1 || shares > Options.MaxStocksPerTrade ? $"Enter a whole number of stocks from 1 to {Options.MaxStocksPerTrade:N0}." : null;

    private async Task<StockResult> MoveAsync(long id, CashoutStatus[] from, CashoutStatus to, ulong by, string? note, string success, CancellationToken ct)
    {
        if (!await repository.TransitionCashoutAsync(guild.GuildId, id, from, to, by, note, time.GetUtcNow(), ct))
        {
            return new StockResult(false, await WrongStateAsync(id, ct));
        }

        var cashout = (await GetCashoutAsync(id, ct))!;
        await PublishCashoutAsync(cashout, ct);
        return new StockResult(true, success, cashout);
    }

    private async Task<string> WrongStateAsync(long id, CancellationToken ct) => (await GetCashoutAsync(id, ct))?.Status switch
    {
        null => "That cash-out doesn't exist.",
        CashoutStatus.Pending => "It needs approving first.",
        CashoutStatus.Approved => "It's already approved.",
        CashoutStatus.Paying => "Someone is paying it right now.",
        CashoutStatus.Paid => "It's already been paid.",
        CashoutStatus.Rejected => "It was turned down.",
        _ => "The member withdrew it.",
    };

    private static string? Clean(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim()[..Math.Min(200, text.Trim().Length)];

    private Task PublishMarketAsync(MarketState m, CancellationToken ct) => events.PublishAsync(new OrgEvent(Source, "stocks.market",
        new MarketDto(m.Price, m.DayOpen, m.DayOpen <= 0 ? 0 : (int)Math.Round((m.Price - m.DayOpen) * 10000.0 / m.DayOpen), 0, 0)), ct);

    private Task PublishCashoutAsync(Cashout c, CancellationToken ct) => events.PublishAsync(new OrgEvent(Source, "stocks.cashout", CashoutDto.From(c))
    {
        Audience = [c.UserId],
    }, ct);
}
