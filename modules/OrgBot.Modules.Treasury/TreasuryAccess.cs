using Discord;
using OrgBot.Abstractions.Settings;

namespace OrgBot.Modules.Treasury;

/// <summary>Who counts as Finance, and the admin-chosen settings.</summary>
public sealed class TreasuryAccess(IAddonSettings settings)
{
    public const string AddonId = "treasury";
    public const string FinanceRoleKey = "finance-role";
    public const string AnnounceChannelKey = "announce-channel";

    public Task<ulong> GetFinanceRoleAsync(CancellationToken ct = default) => settings.GetIdAsync(AddonId, FinanceRoleKey, ct);

    public Task<ulong> GetAnnounceChannelAsync(CancellationToken ct = default) => settings.GetIdAsync(AddonId, AnnounceChannelKey, ct);

    public Task SetFinanceRoleAsync(ulong roleId, CancellationToken ct = default) => settings.SetIdAsync(AddonId, FinanceRoleKey, roleId, ct);

    public Task SetAnnounceChannelAsync(ulong channelId, CancellationToken ct = default) => settings.SetIdAsync(AddonId, AnnounceChannelKey, channelId, ct);

    public async Task<bool> IsFinanceAsync(IGuildUser member, CancellationToken ct = default) =>
        IsFinance(member.GuildPermissions.Administrator, member.RoleIds, await GetFinanceRoleAsync(ct));

    /// <summary>Server administrators always count; otherwise the member needs the Finance role (if one is set).</summary>
    public static bool IsFinance(bool isAdministrator, IEnumerable<ulong> roleIds, ulong financeRoleId) =>
        isAdministrator || (financeRoleId != 0 && roleIds.Contains(financeRoleId));
}
