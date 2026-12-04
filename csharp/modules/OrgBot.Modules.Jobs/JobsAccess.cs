using Discord;
using OrgBot.Abstractions.Capabilities;
using OrgBot.Abstractions.Settings;

namespace OrgBot.Modules.Jobs;

/// <summary>Who may run jobs and approve payouts, plus the admin-chosen settings.</summary>
public sealed class JobsAccess(IAddonSettings settings, IAddonServices addonServices)
{
    public const string AddonId = "jobs";
    public const string BoardChannelKey = "board-channel";
    public const string AdminRoleKey = "admin-role";

    public Task<ulong> GetBoardChannelAsync(CancellationToken ct = default) => settings.GetIdAsync(AddonId, BoardChannelKey, ct);

    public Task<ulong> GetAdminRoleAsync(CancellationToken ct = default) => settings.GetIdAsync(AddonId, AdminRoleKey, ct);

    public Task SetBoardChannelAsync(ulong channelId, CancellationToken ct = default) => settings.SetIdAsync(AddonId, BoardChannelKey, channelId, ct);

    public Task SetAdminRoleAsync(ulong roleId, CancellationToken ct = default) => settings.SetIdAsync(AddonId, AdminRoleKey, roleId, ct);

    /// <summary>The treasury's wallet, or null if the treasury add-on isn't installed or is switched off.</summary>
    public IOrgWallet? Wallet => addonServices.GetActive<IOrgWallet>();

    /// <summary>Job admins can complete or cancel anyone's job.</summary>
    public async Task<bool> IsJobAdminAsync(IGuildUser member, CancellationToken ct = default) =>
        IsJobAdmin(member.GuildPermissions.ManageGuild, member.RoleIds, await GetAdminRoleAsync(ct));

    /// <summary>
    /// Who approves payouts: Finance when the treasury is on (it pays), otherwise job admins (they just mark it paid).
    /// </summary>
    public async Task<bool> CanApprovePayoutAsync(IGuildUser member, CancellationToken ct = default) =>
        Wallet is { } wallet ? await wallet.IsFinanceAsync(member, ct) : await IsJobAdminAsync(member, ct);

    public static bool IsJobAdmin(bool canManageServer, IEnumerable<ulong> roleIds, ulong adminRoleId) =>
        canManageServer || (adminRoleId != 0 && roleIds.Contains(adminRoleId));
}
