using Discord;

namespace OrgBot.Abstractions.Capabilities;

/// <summary>The org's money, provided by the treasury add-on. Lets other add-ons pay members.</summary>
public interface IOrgWallet : IAddonCapability
{
    Task<long> GetBalanceAsync(CancellationToken cancellationToken = default);

    /// <summary>True if this member may approve payments (Finance role or server admin).</summary>
    Task<bool> IsFinanceAsync(IGuildUser member, CancellationToken cancellationToken = default);

    /// <summary>Pays everyone in one go, or nobody if the treasury can't cover the total.</summary>
    Task<WalletPayoutResult> PayOutAsync(WalletPayoutRequest request, CancellationToken cancellationToken = default);
}

/// <param name="Source">Add-on making the payment, e.g. <c>jobs</c>.</param>
/// <param name="Reference">Its own id for the thing being paid for, e.g. the job number.</param>
/// <param name="Description">Shown in the treasury history, e.g. "Job #12: Cargo haul".</param>
public sealed record WalletPayoutRequest(
    string Source, string Reference, string Description, IReadOnlyList<WalletPayout> Payouts, ulong ApprovedBy);

public sealed record WalletPayout(ulong UserId, long Amount);

public sealed record WalletPayoutResult(bool Succeeded, long BalanceAfter, string Message);
