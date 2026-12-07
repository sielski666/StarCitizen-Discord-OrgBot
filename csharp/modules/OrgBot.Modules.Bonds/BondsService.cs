using OrgBot.Abstractions.Capabilities;
using OrgBot.Abstractions.Discord;
using OrgBot.Abstractions.Events;

namespace OrgBot.Modules.Bonds;

/// <summary>
/// Issues IOUs when the treasury is short and pays them back, oldest first. Publishes <c>bonds.issued</c> and
/// <c>bonds.redeemed</c> (to the members concerned).
/// </summary>
public sealed class BondsService(BondsRepository repository, IOrgGuild guild, IAddonServices addons, IOrgEventBus events, TimeProvider time)
{
    public const string Source = "bonds";

    public IOrgWallet? Wallet => addons.GetActive<IOrgWallet>();

    public IMemberAccounts? Accounts => addons.GetActive<IMemberAccounts>();

    /// <summary>
    /// Splits payouts into what can be paid now and what becomes an IOU. Payees are served in order: the first ones
    /// are paid in full before anyone later gets anything.
    /// </summary>
    public static (IReadOnlyList<WalletPayout> PaidNow, IReadOnlyList<WalletPayout> Bonded) Split(IReadOnlyList<WalletPayout> payouts, long available)
    {
        var remaining = Math.Max(0, available);
        var paid = new List<WalletPayout>();
        var bonded = new List<WalletPayout>();
        foreach (var payout in payouts.Where(p => p.Amount > 0))
        {
            var now = Math.Min(payout.Amount, remaining);
            remaining -= now;
            if (now > 0)
            {
                paid.Add(payout with { Amount = now });
            }

            if (payout.Amount - now > 0)
            {
                bonded.Add(payout with { Amount = payout.Amount - now });
            }
        }

        return (paid, bonded);
    }

    public async Task<BondSettlement> SettleAsync(WalletPayoutRequest request, CancellationToken ct = default)
    {
        if (Wallet is not { } wallet)
        {
            return new BondSettlement(false, [], [], "The Treasury feature is off, so nothing can be paid or owed.");
        }

        // Two tries: the balance can change between reading it and paying.
        for (var attempt = 0; ; attempt++)
        {
            var (paidNow, bonded) = Split(request.Payouts, await wallet.GetBalanceAsync(ct));
            var bondIds = bonded.Count == 0 ? [] : await repository.InsertAsync(guild.GuildId,
                bonded.Select(b => (b.UserId, b.Amount)).ToList(), request.Source, request.Reference, request.Description, time.GetUtcNow(), ct);
            if (paidNow.Count > 0)
            {
                var paid = await wallet.PayOutAsync(request with { Payouts = paidNow }, ct);
                if (!paid.Succeeded)
                {
                    await repository.DeleteAsync(guild.GuildId, bondIds, ct);
                    if (attempt == 0)
                    {
                        continue;
                    }

                    return new BondSettlement(false, [], [], paid.Message);
                }
            }

            if (bonded.Count > 0)
            {
                await events.PublishAsync(new OrgEvent(Source, "bonds.issued", new
                {
                    reference = request.Reference,
                    description = request.Description,
                    bonds = bonded.Select(b => new { userId = b.UserId.ToString(), amount = b.Amount }).ToList(),
                })
                { Audience = bonded.Select(b => b.UserId).ToList() }, ct);
            }

            var message = bonded.Count == 0
                ? $"Paid {paidNow.Sum(p => p.Amount):N0} aUEC in full."
                : $"Paid {paidNow.Sum(p => p.Amount):N0} aUEC now. The treasury was short, so {bonded.Sum(b => b.Amount):N0} aUEC " +
                  "was written as IOUs. Members cash them in from **IOUs** once the treasury has money.";
            return new BondSettlement(true, paidNow, bonded, message);
        }
    }

    public Task<BondTotals> TotalsAsync(ulong? userId = null, CancellationToken ct = default) => repository.TotalsAsync(guild.GuildId, userId, ct);

    public Task<IReadOnlyList<Bond>> ListPendingAsync(ulong? userId = null, int limit = 25, CancellationToken ct = default) =>
        repository.ListPendingAsync(guild.GuildId, userId, limit, ct);

    /// <summary>A member cashes in their own IOUs, oldest first, as far as the treasury allows.</summary>
    public Task<RedeemResult> RedeemForMemberAsync(ulong userId, ulong redeemedBy, CancellationToken ct = default) =>
        RedeemAsync(userId, redeemedBy, ct);

    /// <summary>Finance pays everyone's IOUs, oldest first, as far as the treasury allows.</summary>
    public Task<RedeemResult> RedeemOldestAsync(ulong redeemedBy, CancellationToken ct = default) => RedeemAsync(null, redeemedBy, ct);

    /// <summary>The oldest bonds that fit in <paramref name="available"/>, stopping at the first that doesn't (so nobody jumps the queue).</summary>
    public static IReadOnlyList<Bond> PickRedeemable(IReadOnlyList<Bond> pendingOldestFirst, long available)
    {
        var picked = new List<Bond>();
        foreach (var bond in pendingOldestFirst)
        {
            if (bond.Amount > available)
            {
                break;
            }

            available -= bond.Amount;
            picked.Add(bond);
        }

        return picked;
    }

    private async Task<RedeemResult> RedeemAsync(ulong? userId, ulong redeemedBy, CancellationToken ct)
    {
        if (Wallet is not { } wallet)
        {
            return new RedeemResult(false, 0, 0, 0, "The Treasury feature is off, so IOUs can't be paid right now.");
        }

        var pending = await repository.ListPendingAsync(guild.GuildId, userId, 200, ct);
        if (pending.Count == 0)
        {
            return new RedeemResult(false, 0, 0, 0, userId is null ? "Nobody is owed anything." : "You have no IOUs to cash in.");
        }

        var picked = PickRedeemable(pending, await wallet.GetBalanceAsync(ct));
        var owedTotal = pending.Sum(b => b.Amount);
        if (picked.Count == 0)
        {
            return new RedeemResult(false, 0, 0, owedTotal,
                $"The treasury doesn't have enough yet to pay the oldest IOU ({pending[0].Amount:N0} aUEC). Try again after Finance adds money.");
        }

        var ids = picked.Select(b => b.Id).ToList();
        var now = time.GetUtcNow();
        if (!await repository.TransitionAsync(guild.GuildId, ids, BondStatus.Pending, BondStatus.Redeeming, null, now, ct))
        {
            return new RedeemResult(false, 0, 0, owedTotal, "Someone is already cashing these in. Try again in a moment.");
        }

        var payouts = picked.GroupBy(b => b.UserId).Select(g => new WalletPayout(g.Key, g.Sum(b => b.Amount))).ToList();
        var paid = await wallet.PayOutAsync(new WalletPayoutRequest(Source, "iou:" + string.Join(',', ids.Take(20)),
            picked.Count == 1 ? $"IOU: {picked[0].Description}" : $"{picked.Count} IOUs cashed in", payouts, redeemedBy), ct);
        if (!paid.Succeeded)
        {
            await repository.TransitionAsync(guild.GuildId, ids, BondStatus.Redeeming, BondStatus.Pending, null, now, ct);
            return new RedeemResult(false, 0, 0, owedTotal, paid.Message);
        }

        await repository.TransitionAsync(guild.GuildId, ids, BondStatus.Redeeming, BondStatus.Redeemed, redeemedBy, now, ct);
        if (Accounts is { } accounts)
        {
            // IOUs come from job payouts, which go into Org Credits when the Accounts feature is on.
            foreach (var payout in payouts)
            {
                await accounts.CreditAsync(payout.UserId, payout.Amount, "bond", $"{picked.Count(b => b.UserId == payout.UserId)} IOU(s)", ct);
            }
        }

        await events.PublishAsync(new OrgEvent(Source, "bonds.redeemed", new
        {
            payouts = payouts.Select(p => new { userId = p.UserId.ToString(), amount = p.Amount }).ToList(),
        })
        { Audience = payouts.Select(p => p.UserId).ToList() }, ct);

        var paidTotal = picked.Sum(b => b.Amount);
        var stillOwed = owedTotal - paidTotal;
        var where = Accounts is null ? "" : " into Org Credits";
        return new RedeemResult(true, picked.Count, paidTotal, stillOwed,
            $"Paid {picked.Count} IOU(s){where}: **{paidTotal:N0} aUEC**." +
            (stillOwed > 0 ? $" Still owed: {stillOwed:N0} aUEC (the treasury ran out)." : ""));
    }
}
