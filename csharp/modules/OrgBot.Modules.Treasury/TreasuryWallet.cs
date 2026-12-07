using Discord;
using OrgBot.Abstractions.Capabilities;

namespace OrgBot.Modules.Treasury;

/// <summary>Lets other add-ons (jobs, events...) pay members out of the treasury.</summary>
public sealed class TreasuryWallet(TreasuryService treasury, TreasuryAccess access) : IOrgWallet
{
    public string ProvidedBy => TreasuryAccess.AddonId;

    public async Task<long> GetBalanceAsync(CancellationToken cancellationToken = default) =>
        (await treasury.GetStatusAsync(cancellationToken)).Balance;

    public Task<bool> IsFinanceAsync(IGuildUser member, CancellationToken cancellationToken = default) =>
        access.IsFinanceAsync(member, cancellationToken);

    public async Task<WalletPayoutResult> PayOutAsync(WalletPayoutRequest request, CancellationToken cancellationToken = default)
    {
        var result = await treasury.PayOutAsync(request.Source, request.Reference, request.Description,
            request.Payouts.Select(p => (p.UserId, p.Amount)).ToList(), request.ApprovedBy, cancellationToken);
        var balance = result.Entry?.BalanceAfter ?? (await treasury.GetStatusAsync(cancellationToken)).Balance;
        return new WalletPayoutResult(result.Succeeded, balance, result.Message);
    }
}
