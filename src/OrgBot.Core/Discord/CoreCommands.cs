using Discord;
using Discord.Interactions;
using Discord.WebSocket;
using OrgBot.Core.Modules;
using OrgBot.Core.Ui;

namespace OrgBot.Core.Discord;

/// <summary>
/// The bot's only slash command: an admin posts the Org Menu once, and members use its buttons from then on.
/// </summary>
[Group("setup", "Set up the org bot.")]
[DefaultMemberPermissions(GuildPermission.ManageGuild)]
public sealed class SetupCommand(OrgMenuService menus, MenuStore store) : InteractionModuleBase<SocketInteractionContext>
{
    [SlashCommand("start", "Post the Org Menu (buttons for every feature) in this channel.")]
    [RequireUserPermission(GuildPermission.ManageGuild)]
    [RequireContext(ContextType.Guild)]
    public async Task SetupAsync()
    {
        var page = menus.BuildOrgMenu();
        var message = await Context.Channel.SendMessageAsync(embed: page.Embed, components: page.Components);
        await store.AddAsync(Context.Channel.Id, message.Id, CancellationToken.None);
        await RespondAsync("Org Menu posted. Pin it so everyone can find it. It updates by itself when features are switched on or off.",
            ephemeral: true);
    }
}

/// <summary>The Org Menu's buttons and the admin panel.</summary>
public sealed class MenuInteractions(OrgMenuService menus, ModuleManager addons) : InteractionModuleBase<SocketInteractionContext>
{
    [ComponentInteraction("core:open:*", ignoreGroupNames: true)]
    public async Task OpenAsync(string addonId)
    {
        if (Context.User is not IGuildUser member)
        {
            await RespondAsync("Use the menu inside the org's server.", ephemeral: true);
            return;
        }

        if (menus.FindActiveMenu(addonId) is not { } menu)
        {
            await RespondAsync("That feature has been switched off.", ephemeral: true);
            return;
        }

        var page = await menu.BuildAsync(member, CancellationToken.None);
        await RespondAsync(embed: page.Embed, components: page.Components, ephemeral: true);
    }

    [ComponentInteraction("core:admin", ignoreGroupNames: true)]
    public async Task AdminAsync()
    {
        if (!IsAdmin(out var admin))
        {
            await RespondAsync("Only people with **Manage Server** can change features.", ephemeral: true);
            return;
        }

        var page = await menus.BuildAdminPanelAsync(admin, null, CancellationToken.None);
        await RespondAsync(embed: page.Embed, components: page.Components, ephemeral: true);
    }

    [ComponentInteraction("core:admin-back", ignoreGroupNames: true)]
    public async Task BackAsync()
    {
        if (await RequireAdminAsync() is { } admin)
        {
            await UpdateAsync(await menus.BuildAdminPanelAsync(admin, null, CancellationToken.None));
        }
    }

    [ComponentInteraction("core:feature", ignoreGroupNames: true)]
    public async Task FeatureAsync(string[] selected)
    {
        if (await RequireAdminAsync() is { } admin &&
            await menus.BuildFeaturePageAsync(admin, selected.FirstOrDefault() ?? "", null, CancellationToken.None) is { } page)
        {
            await UpdateAsync(page);
        }
    }

    [ComponentInteraction("core:toggle:*", ignoreGroupNames: true)]
    public async Task ToggleAsync(string addonId)
    {
        if (await RequireAdminAsync() is not { } admin)
        {
            return;
        }

        await DeferAsync(ephemeral: true);
        var result = addons.IsActive(addonId)
            ? await addons.DisableAsync(addonId, admin.Id)
            : await addons.EnableAsync(addonId, admin.Id);
        var page = await menus.BuildFeaturePageAsync(admin, addonId, result.Message, CancellationToken.None)
                   ?? await menus.BuildAdminPanelAsync(admin, result.Message, CancellationToken.None);
        await ((SocketMessageComponent)Context.Interaction).ModifyOriginalResponseAsync(m =>
        {
            m.Embed = page.Embed;
            m.Components = page.Components;
        });
    }

    [ComponentInteraction("core:settings:*", ignoreGroupNames: true)]
    public async Task SettingsAsync(string addonId)
    {
        if (await RequireAdminAsync() is not { } admin)
        {
            return;
        }

        var page = menus.FindActiveMenu(addonId) is { } menu ? await menu.BuildSettingsAsync(admin, CancellationToken.None) : null;
        if (page is null)
        {
            await RespondAsync("That feature has no settings, or it is switched off.", ephemeral: true);
            return;
        }

        await RespondAsync(embed: page.Embed, components: page.Components, ephemeral: true);
    }

    [ComponentInteraction("core:health", ignoreGroupNames: true)]
    public Task HealthAsync() => ShowHealthAsync(null, fix: false);

    [ComponentInteraction("core:health-again", ignoreGroupNames: true)]
    public Task HealthAgainAsync() => ShowHealthAsync(null, fix: false);

    [ComponentInteraction("core:health-fix", ignoreGroupNames: true)]
    public Task HealthFixAsync() => ShowHealthAsync(null, fix: true);

    private async Task ShowHealthAsync(string? notice, bool fix)
    {
        if (await RequireAdminAsync() is null)
        {
            return;
        }

        await DeferAsync(ephemeral: true);
        if (fix)
        {
            var done = await menus.FixHealthAsync(Context.Guild, CancellationToken.None);
            notice = done.Count == 0 ? "Nothing to fix automatically." : string.Join("\n", done.Select(d => "• " + d));
        }

        var page = MenuBuilder.HealthReport(await menus.CheckHealthAsync(Context.Guild, CancellationToken.None), notice);
        await ((SocketMessageComponent)Context.Interaction).ModifyOriginalResponseAsync(m =>
        {
            m.Embed = page.Embed;
            m.Components = page.Components;
            m.AllowedMentions = AllowedMentions.None;
        });
    }

    private Task UpdateAsync(global::OrgBot.Abstractions.Ui.MenuPage page) => ((SocketMessageComponent)Context.Interaction).UpdateAsync(m =>
    {
        m.Embed = page.Embed;
        m.Components = page.Components;
    });

    private async Task<IGuildUser?> RequireAdminAsync()
    {
        if (IsAdmin(out var admin))
        {
            return admin;
        }

        await RespondAsync("Only people with **Manage Server** can change features.", ephemeral: true);
        return null;
    }

    private bool IsAdmin(out IGuildUser admin)
    {
        admin = (Context.User as IGuildUser)!;
        return admin is not null && admin.GuildPermissions.ManageGuild;
    }
}
