using Discord;

namespace OrgBot.Abstractions.Capabilities;

/// <summary>
/// Members' org accounts, provided by the accounts add-on: Org Credits (money the org holds for a member),
/// reputation, level and tier. Jobs pay into it, stocks are bought from it.
/// </summary>
public interface IMemberAccounts : IAddonCapability
{
    /// <summary>The tiers from lowest to highest. The first one is always level 0.</summary>
    IReadOnlyList<AccountTier> Tiers { get; }

    Task<MemberAccount> GetAsync(ulong userId, CancellationToken cancellationToken = default);

    /// <summary>Adds Org Credits. Returns the new balance.</summary>
    Task<long> CreditAsync(ulong userId, long amount, string kind, string reference, CancellationToken cancellationToken = default);

    /// <summary>Takes Org Credits, or nothing if the member doesn't have enough.</summary>
    Task<AccountChange> DebitAsync(ulong userId, long amount, string kind, string reference, CancellationToken cancellationToken = default);

    /// <summary>
    /// Gives each member the reputation set for finishing a job, then updates their tier role and tells them if they levelled up.
    /// </summary>
    Task AwardJobReputationAsync(IReadOnlyList<ulong> userIds, string reference, CancellationToken cancellationToken = default);
}

public sealed record AccountTier(int Level, string Emoji, string Name)
{
    public string Display => Level <= 0 ? $"{Emoji} {Name} (anyone)" : $"{Emoji} {Name} (level {Level}+)";
}

public sealed record MemberAccount(ulong UserId, long Credits, long Reputation, int Level, AccountTier Tier, long ReputationToNextLevel);

public sealed record AccountChange(bool Succeeded, long BalanceAfter, string Message);
