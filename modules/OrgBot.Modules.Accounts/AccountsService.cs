using Microsoft.Extensions.Options;
using OrgBot.Abstractions.Capabilities;
using OrgBot.Abstractions.Discord;
using OrgBot.Abstractions.Events;

namespace OrgBot.Modules.Accounts;

/// <summary>
/// Member accounts: Org Credits, reputation, level and tier. Publishes <c>account.changed</c> (to that member only)
/// and <c>account.level_up</c>.
/// </summary>
public sealed class AccountsService(
    AccountsRepository repository, IOrgGuild guild, IOrgEventBus events, IOptionsMonitor<AccountsOptions> options, TimeProvider time)
{
    public const string Source = "accounts";

    public IReadOnlyList<AccountTier> Tiers => options.CurrentValue.ResolveTiers();

    public int ReputationPerJob => Math.Max(0, options.CurrentValue.ReputationPerJob);

    public int ReputationPerLevel => Math.Max(1, options.CurrentValue.ReputationPerLevel);

    public async Task<MemberAccount> GetAsync(ulong userId, CancellationToken ct = default)
    {
        var (credits, reputation) = await repository.GetAsync(guild.GuildId, userId, ct);
        return Describe(userId, credits, reputation);
    }

    public MemberAccount Describe(ulong userId, long credits, long reputation)
    {
        var level = LevelFor(reputation, ReputationPerLevel);
        return new MemberAccount(userId, credits, reputation, level, TierFor(level, Tiers), (long)(level + 1) * ReputationPerLevel - reputation);
    }

    public static int LevelFor(long reputation, int perLevel) => (int)Math.Min(int.MaxValue, Math.Max(0, reputation) / Math.Max(1, perLevel));

    /// <summary>The highest tier whose level the member has reached.</summary>
    public static AccountTier TierFor(int level, IReadOnlyList<AccountTier> tiers) =>
        tiers.LastOrDefault(t => t.Level <= level) ?? tiers[0];

    public async Task<MemberAccount> CreditAsync(ulong userId, long amount, string kind, string? reference, CancellationToken ct = default)
    {
        if (amount <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(amount), "Amount must be more than zero.");
        }

        return (await ApplyAsync(userId, amount, 0, kind, reference, allowNegative: true, ct)).Account!;
    }

    public async Task<AccountResult> DebitAsync(ulong userId, long amount, string kind, string? reference, CancellationToken ct = default)
    {
        if (amount <= 0)
        {
            return new AccountResult(false, null, "Amount must be more than zero.");
        }

        var result = await ApplyAsync(userId, -amount, 0, kind, reference, allowNegative: false, ct);
        if (result.Succeeded)
        {
            return result;
        }

        var current = await GetAsync(userId, ct);
        return result with { Message = $"Not enough Org Credits: that needs {amount:N0}, but there's only {current.Credits:N0}." };
    }

    /// <summary>Adds (or with a negative amount, removes) reputation. Returns the account before and after.</summary>
    public async Task<(MemberAccount Before, MemberAccount After)> AddReputationAsync(ulong userId, long amount, string kind, string? reference,
        CancellationToken ct = default)
    {
        var before = await GetAsync(userId, ct);
        var after = (await ApplyAsync(userId, 0, amount, kind, reference, allowNegative: true, ct)).Account!;
        if (after.Level > before.Level)
        {
            await events.PublishAsync(new OrgEvent(Source, "account.level_up", new LevelUp(userId, before.Level, after.Level, after.Tier, before.Tier))
            {
                Audience = [userId],
            }, ct);
        }

        return (before, after);
    }

    public Task<IReadOnlyList<AccountEntry>> GetHistoryAsync(ulong userId, int limit = 15, CancellationToken ct = default) =>
        repository.GetHistoryAsync(guild.GuildId, userId, Math.Clamp(limit, 1, 50), ct);

    public Task<IReadOnlyList<(ulong UserId, long Reputation)>> ListReputationAsync(CancellationToken ct = default) =>
        repository.ListReputationAsync(guild.GuildId, ct);

    public Task<IReadOnlyList<(ulong UserId, long Credits, long Reputation)>> TopAsync(int limit = 10, CancellationToken ct = default) =>
        repository.TopAsync(guild.GuildId, Math.Clamp(limit, 1, 25), ct);

    public Task<long> TotalCreditsAsync(CancellationToken ct = default) => repository.TotalCreditsAsync(guild.GuildId, ct);

    private async Task<AccountResult> ApplyAsync(ulong userId, long credits, long rep, string kind, string? reference, bool allowNegative,
        CancellationToken ct)
    {
        var after = await repository.ApplyAsync(guild.GuildId, userId, credits, rep, kind, reference, allowNegative, time.GetUtcNow(), ct);
        if (after is not { } values)
        {
            return new AccountResult(false, null, "Not enough Org Credits.");
        }

        var account = Describe(userId, values.Credits, values.Reputation);
        await events.PublishAsync(new OrgEvent(Source, "account.changed", ToDto(account)) { Audience = [userId] }, ct);
        return new AccountResult(true, account, $"Balance is now {account.Credits:N0} Org Credits.");
    }

    public static AccountDto ToDto(MemberAccount a) =>
        new(a.UserId.ToString(), a.Credits, a.Reputation, a.Level, a.Tier.Display, a.ReputationToNextLevel);
}

public sealed record AccountResult(bool Succeeded, MemberAccount? Account, string Message);

public sealed record LevelUp(ulong UserId, int FromLevel, int ToLevel, AccountTier Tier, AccountTier PreviousTier)
{
    public bool NewTier => Tier.Level != PreviousTier.Level;
}
