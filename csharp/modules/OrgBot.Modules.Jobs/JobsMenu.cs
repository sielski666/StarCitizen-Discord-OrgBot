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

    public async Task<MenuPage?> BuildSettingsAsync(IGuildUser admin, CancellationToken cancellationToken) => await BuildSettingsPageAsync(null, cancellationToken);

    public async Task<MenuPage> BuildSettingsPageAsync(string? notice, CancellationToken ct) =>
        JobViews.Settings(await access.GetBoardChannelAsync(ct), await access.GetAdminRoleAsync(ct), (await jobs.ListTemplatesAsync(ct)).Count, notice);

    public async Task<MenuPage> BuildAreasAsync(string? notice, CancellationToken ct)
    {
        var channels = new Dictionary<string, ulong>();
        foreach (var (key, _, _) in JobAreas.All)
        {
            channels[key] = await access.GetAreaChannelAsync(key, ct);
        }

        return JobViews.AreaSettings(channels, notice);
    }

    public async Task<MenuPage> BuildDraftAsync(JobKind kind, string area, int level, long templateId, string? notice, CancellationToken ct) =>
        JobViews.Draft(kind, JobAreas.Normalize(area), level, templateId, jobs.Accounts?.Tiers, await jobs.ListTemplatesAsync(ct), notice);
}
