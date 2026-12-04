using Discord;
using OrgBot.Abstractions.Ui;

namespace OrgBot.Modules.Jobs;

public sealed class JobsMenu(JobsService jobs, JobsAccess access) : IAddonMenu
{
    public string AddonId => JobsAccess.AddonId;

    public string Label => "Jobs";

    public int Order => 10;

    public Task<MenuPage> BuildAsync(IGuildUser member, CancellationToken cancellationToken) => BuildHomeAsync(member, null, cancellationToken);

    public async Task<MenuPage> BuildHomeAsync(IGuildUser member, string? notice, CancellationToken ct)
    {
        var canApprove = await access.CanApprovePayoutAsync(member, ct);
        return JobViews.Home(
            (await jobs.ListOpenAsync(ct)).Count,
            canApprove ? (await jobs.ListWaitingForPayoutAsync(ct)).Count : 0,
            (await jobs.ListMineAsync(member.Id, ct)).Count,
            canApprove,
            notice);
    }

    public async Task<MenuPage?> BuildSettingsAsync(IGuildUser admin, CancellationToken cancellationToken) =>
        JobViews.Settings(await access.GetBoardChannelAsync(cancellationToken), await access.GetAdminRoleAsync(cancellationToken));
}
