using Discord;
using OrgBot.Abstractions.Ui;
using OrgBot.Core.Modules;

namespace OrgBot.Core.Ui;

/// <summary>Builds the Org Menu and admin panel from the add-ons that are installed and on, and keeps posted menus current.</summary>
public sealed class OrgMenuService(
    ModuleManager addons,
    IEnumerable<IAddonMenu> menus,
    IEnumerable<IAddonHealth> healthChecks,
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
            entries.Add(await EntryAsync(module, admin, ct));
        }

        return MenuBuilder.AdminPanel(entries, notice);
    }

    /// <summary>One feature's page, or null if it isn't installed.</summary>
    public async Task<MenuPage?> BuildFeaturePageAsync(IGuildUser admin, string addonId, string? notice, CancellationToken ct)
    {
        if (addons.Modules.FirstOrDefault(m => string.Equals(m.Info.Id, addonId, StringComparison.OrdinalIgnoreCase)) is not { } module)
        {
            return null;
        }

        var neededBy = addons.Modules.Where(m => m.Info.DependsOn.Contains(module.Info.Id, StringComparer.OrdinalIgnoreCase))
            .Select(m => m.Info.Name).ToList();
        return MenuBuilder.FeaturePage(await EntryAsync(module, admin, ct), neededBy, notice);
    }

    private async Task<MenuBuilder.AdminEntry> EntryAsync(LoadedModule module, IGuildUser admin, CancellationToken ct)
    {
        var menu = menus.FirstOrDefault(m => string.Equals(m.AddonId, module.Info.Id, StringComparison.OrdinalIgnoreCase));
        var hasSettings = menu is not null && await menu.BuildSettingsAsync(admin, ct) is not null;
        return new MenuBuilder.AdminEntry(module.Info.Id, module.Info.Name, module.Info.Description,
            addons.IsActive(module.Info.Id), hasSettings, module.Info.DependsOn);
    }

    /// <summary>Runs the core checks plus every switched-on feature's own checks.</summary>
    public async Task<IReadOnlyList<MenuBuilder.HealthLine>> CheckHealthAsync(IGuild guild, CancellationToken ct)
    {
        var lines = new List<MenuBuilder.HealthLine>();
        var me = await guild.GetCurrentUserAsync();
        var p = me.GuildPermissions;
        lines.Add(Line("Bot", "Basic permissions", p is { ViewChannel: true, SendMessages: true, EmbedLinks: true, ReadMessageHistory: true },
            "Needs View Channels, Send Messages, Embed Links and Read Message History."));
        lines.Add(Line("Bot", "Create channels", p.ManageChannels,
            "Optional: give it **Manage Channels** so **Fix it for me** can create missing channels."));
        lines.Add(Line("Bot", "Threads", p.CreatePublicThreads && p.SendMessagesInThreads,
            "Optional: give it **Create Public Threads** for cash-out discussion threads."));
        lines.Add(Line("Bot", "Org Menu", (await store.ListAsync(ct)).Count > 0,
            "Not posted yet: run `/setup start` in the channel where members should see it."));

        foreach (var check in healthChecks.Where(h => addons.IsActive(h.AddonId)))
        {
            var name = addons.Modules.FirstOrDefault(m => m.Info.Id == check.AddonId)?.Info.Name ?? check.AddonId;
            try
            {
                foreach (var item in await check.CheckAsync(guild, ct))
                {
                    lines.Add(new MenuBuilder.HealthLine(name, item.Label, item.Ok, item.Detail, item.CanAutoFix));
                }
            }
            catch (Exception e)
            {
                logger.LogWarning(e, "Health check for {Addon} failed", check.AddonId);
                lines.Add(new MenuBuilder.HealthLine(name, "Check", false, "The check itself failed; see the bot's log.", false));
            }
        }

        return lines;

        static MenuBuilder.HealthLine Line(string feature, string label, bool ok, string problem) =>
            new(feature, label, ok, ok ? "OK" : problem, false);
    }

    /// <summary>Lets each feature fix the problems it can (usually by creating a channel). Returns what was done.</summary>
    public async Task<IReadOnlyList<string>> FixHealthAsync(IGuild guild, CancellationToken ct)
    {
        var done = new List<string>();
        foreach (var check in healthChecks.Where(h => addons.IsActive(h.AddonId)))
        {
            foreach (var item in (await check.CheckAsync(guild, ct)).Where(i => !i.Ok && i.CanAutoFix))
            {
                try
                {
                    done.Add(await check.FixAsync(guild, item.Key, ct));
                }
                catch (Exception e)
                {
                    logger.LogWarning(e, "Could not fix {Addon}/{Key}", check.AddonId, item.Key);
                    done.Add($"Couldn't fix {item.Label}: the bot probably needs **Manage Channels**.");
                }
            }
        }

        return done;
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
