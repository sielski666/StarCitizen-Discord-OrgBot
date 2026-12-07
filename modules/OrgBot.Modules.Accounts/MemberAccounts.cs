using OrgBot.Abstractions.Capabilities;

namespace OrgBot.Modules.Accounts;

/// <summary>Lets other add-ons (jobs, stocks, bonds) use member accounts.</summary>
public sealed class MemberAccounts(AccountsService accounts) : IMemberAccounts
{
    public string ProvidedBy => AccountsAccess.AddonId;

    public IReadOnlyList<AccountTier> Tiers => accounts.Tiers;

    public Task<MemberAccount> GetAsync(ulong userId, CancellationToken cancellationToken = default) => accounts.GetAsync(userId, cancellationToken);

    public async Task<long> CreditAsync(ulong userId, long amount, string kind, string reference, CancellationToken cancellationToken = default) =>
        amount <= 0 ? (await accounts.GetAsync(userId, cancellationToken)).Credits
            : (await accounts.CreditAsync(userId, amount, kind, reference, cancellationToken)).Credits;

    public async Task<AccountChange> DebitAsync(ulong userId, long amount, string kind, string reference, CancellationToken cancellationToken = default)
    {
        var result = await accounts.DebitAsync(userId, amount, kind, reference, cancellationToken);
        var balance = result.Account?.Credits ?? (await accounts.GetAsync(userId, cancellationToken)).Credits;
        return new AccountChange(result.Succeeded, balance, result.Message);
    }

    public async Task AwardJobReputationAsync(IReadOnlyList<ulong> userIds, string reference, CancellationToken cancellationToken = default)
    {
        if (accounts.ReputationPerJob <= 0)
        {
            return;
        }

        foreach (var userId in userIds.Distinct())
        {
            await accounts.AddReputationAsync(userId, accounts.ReputationPerJob, "job", reference, cancellationToken);
        }
    }
}
