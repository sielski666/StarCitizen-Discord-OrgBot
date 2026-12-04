using Discord;
using OrgBot.Abstractions.Ui;
using OrgBot.Core.Modules;

namespace OrgBot.Core.Ui;

/// <summary>Builds the Org Menu and admin panel from the add-ons that are installed and on, and keeps posted menus current.</summary>
public sealed class OrgMenuService(
    ModuleManager addons,
    IEnumerable<IAddonMenu> menus,
    MenuStore store,
    global::Discord.WebSocket.DiscordSocketClient client,
    ILogger<OrgMenuService> logger)
{
    public IAddonMenu? FindActiveMenu(string addonId) =>
        menus.FirstOrDefault(m => string.Equals(m.AddonId, addonId, StringComparison.OrdinalIgnoreCase) && addons.IsActive(m.AddonId));

    public MenuPage BuildOrgMenu() => MenuBuilder.OrgMenu(menus
        .Where(m => addons.IsActive(m.AddonId))
        .OrderBy(m => m.Order).ThenBy(m => m.Label)
        .Select(m => new MenuBuilder.MenuEntry(m.AddonId, m.Label))
        .ToList());

    public async Task<MenuPage> BuildAdminPanelAsync(IGuildUser admin, string? notice, CancellationToken ct)
    {
        var entries = new List<MenuBuilder.AdminEntry>();
        foreach (var module in addons.Modules)
        {
            var menu = menus.FirstOrDefault(m => string.Equals(m.AddonId, module.Info.Id, StringComparison.OrdinalIgnoreCase));
            var hasSettings = menu is not null && await menu.BuildSettingsAsync(admin, ct) is not null;
            entries.Add(new MenuBuilder.AdminEntry(module.Info.Id, module.Info.Name, module.Info.Description,
                addons.IsActive(module.Info.Id), hasSettings, module.Info.DependsOn));
        }

        return MenuBuilder.AdminPanel(entries, notice);
    }

    /// <summary>Re-draws every posted Org Menu (after an add-on is switched on or off).</summary>
    public async Task RefreshPostedMenusAsync()
    {
        if (client.ConnectionState != ConnectionState.Connected)
        {
            return;
        }

        var page = BuildOrgMenu();
        foreach (var (channelId, messageId) in await store.ListAsync(CancellationToken.None))
        {
            try
            {
                if (client.GetChannel(channelId) is IMessageChannel channel &&
                    await channel.GetMessageAsync(messageId) is IUserMessage message)
                {
                    await message.ModifyAsync(m =>
                    {
                        m.Embed = page.Embed;
                        m.Components = page.Components;
                    });
                }
                else
                {
                    await store.RemoveAsync(messageId, CancellationToken.None); // deleted by someone
                }
            }
            catch (Exception e)
            {
                logger.LogWarning(e, "Could not refresh the Org Menu in channel {ChannelId}", channelId);
            }
        }
    }
}
