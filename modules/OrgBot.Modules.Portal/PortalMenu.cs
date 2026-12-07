using Discord;
using OrgBot.Abstractions.Ui;

namespace OrgBot.Modules.Portal;

public sealed class PortalMenu(PortalAccess portal) : IAddonMenu
{
    public string AddonId => PortalAccess.AddonId;

    public string Label => "Members Portal";

    public int Order => 90;

    public async Task<MenuPage> BuildAsync(IGuildUser member, CancellationToken cancellationToken) =>
        PortalViews.Home(await portal.GetAsync(cancellationToken));

    public async Task<MenuPage?> BuildSettingsAsync(IGuildUser admin, CancellationToken cancellationToken) =>
        PortalViews.Settings(await portal.GetAsync(cancellationToken));
}
