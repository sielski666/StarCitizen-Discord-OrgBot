using OrgBot.Abstractions.Capabilities;

namespace OrgBot.Modules.Bonds;

/// <summary>Lets other add-ons (jobs) pay what the treasury can and owe the rest.</summary>
public sealed class PayoutBonds(BondsService bonds) : IPayoutBonds
{
    public string ProvidedBy => BondsViews.AddonId;

    public Task<BondSettlement> SettleAsync(WalletPayoutRequest request, CancellationToken cancellationToken = default) =>
        bonds.SettleAsync(request, cancellationToken);
}

/// <summary>Adds "IOUs owed to you" to My account.</summary>
public sealed class BondsSummary(BondsService bonds) : IAccountSummary
{
    public string ProvidedBy => BondsViews.AddonId;

    public int Order => 30;

    public async Task<IReadOnlyList<SummaryLine>> GetLinesAsync(ulong userId, CancellationToken cancellationToken = default)
    {
        var totals = await bonds.TotalsAsync(userId, cancellationToken);
        return [new SummaryLine("IOUs owed to you", totals.Count == 0 ? "None" : $"{totals.Amount:N0} aUEC ({totals.Count})")];
    }
}
