using Discord;
using OrgBot.Abstractions.Capabilities;
using OrgBot.Abstractions.Settings;

namespace OrgBot.Modules.Accounts;

/// <summary>Who may adjust accounts, and the tier roles admins picked.</summary>
public sealed class AccountsAccess(IAddonSettings settings, IAddonServices addonServices)
{
    public const string AddonId = "accounts";

    public static string TierRoleKey(int level) => $"tier-role:{level}";

    public Task<ulong> GetTierRoleAsync(int level, CancellationToken ct = default) => settings.GetIdAsync(AddonId, TierRoleKey(level), ct);

    public Task SetTierRoleAsync(int level, ulong roleId, CancellationToken ct = default) => settings.SetIdAsync(AddonId, TierRoleKey(level), roleId, ct);

    /// <summary>Tier level → role id, for tiers that have a role.</summary>
    public async Task<IReadOnlyDictionary<int, ulong>> GetTierRolesAsync(IEnumerable<AccountTier> tiers, CancellationToken ct = default)
    {
        var roles = new Dictionary<int, ulong>();
        foreach (var tier in tiers)
        {
            if (await GetTierRoleAsync(tier.Level, ct) is > 0 and var roleId)
            {
                roles[tier.Level] = roleId;
            }
        }

        return roles;
    }

    /// <summary>Finance (from the Treasury add-on) or server admins.</summary>
    public async Task<bool> IsFinanceAsync(IGuildUser member, CancellationToken ct = default) =>
        member.GuildPermissions.Administrator || member.GuildPermissions.ManageGuild ||
        (addonServices.GetActive<IOrgWallet>() is { } wallet && await wallet.IsFinanceAsync(member, ct));

    public IReadOnlyList<IAccountSummary> SummaryProviders => addonServices.GetAllActive<IAccountSummary>().OrderBy(s => s.Order).ToList();
}
