using Discord;
using OrgBot.Abstractions.Ui;

namespace OrgBot.Modules.Treasury;

public sealed class TreasuryMenu(TreasuryService treasury, TreasuryAccess access) : IAddonMenu
{
    public string AddonId => TreasuryAccess.AddonId;

    public string Label => "Treasury";

    public int Order => 20;

    public async Task<MenuPage> BuildAsync(IGuildUser member, CancellationToken cancellationToken) =>
        TreasuryViews.Home(await treasury.GetStatusAsync(cancellationToken), await access.IsFinanceAsync(member, cancellationToken));

    public async Task<MenuPage?> BuildSettingsAsync(IGuildUser admin, CancellationToken cancellationToken) =>
        TreasuryViews.Settings(await access.GetFinanceRoleAsync(cancellationToken), await access.GetAnnounceChannelAsync(cancellationToken));
}
