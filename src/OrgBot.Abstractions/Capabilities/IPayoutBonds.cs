namespace OrgBot.Abstractions.Capabilities;

/// <summary>
/// IOUs, provided by the bonds add-on. When the treasury can't cover a payout, it pays what it can now and writes
/// an IOU (bond) for the rest, which members cash in later when the treasury has money again.
/// </summary>
public interface IPayoutBonds : IAddonCapability
{
    /// <summary>Pays as much as the treasury can, oldest payee first, and issues bonds for whatever is left.</summary>
    Task<BondSettlement> SettleAsync(WalletPayoutRequest request, CancellationToken cancellationToken = default);
}

/// <param name="PaidNow">What each member got straight away.</param>
/// <param name="Bonded">What each member is still owed as an IOU.</param>
public sealed record BondSettlement(bool Succeeded, IReadOnlyList<WalletPayout> PaidNow, IReadOnlyList<WalletPayout> Bonded, string Message);
