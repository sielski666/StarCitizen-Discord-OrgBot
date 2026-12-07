using Discord;
using Discord.Interactions;
using Discord.WebSocket;

namespace OrgBot.Modules.Portal;

/// <summary>The form behind "Change portal".</summary>
public sealed class PortalForm : IModal
{
    public string Title => "Members portal";

    [InputLabel("Name")]
    [ModalTextInput("name", TextInputStyle.Short, placeholder: "e.g. ArmorEx Members Portal", maxLength: PortalAccess.MaxNameLength)]
    public string Name { get; set; } = "";

    [InputLabel("Address")]
    [ModalTextInput("url", TextInputStyle.Short, placeholder: "e.g. https://armorex.org/members/", maxLength: 500)]
    public string Url { get; set; } = "";
}

/// <summary>The admin's portal buttons. Members only see a link button, which Discord opens itself.</summary>
public sealed class PortalInteractions(PortalAccess portal) : InteractionModuleBase<SocketInteractionContext>
{
    [ComponentInteraction("portal:edit", ignoreGroupNames: true)]
    public async Task EditAsync()
    {
        if (!await IsAdminAsync())
        {
            return;
        }

        var current = await portal.GetAsync();
        await Context.Interaction.RespondWithModalAsync<PortalForm>(PortalViews.Id("save"), modifyModal: m =>
        {
            m.UpdateTextInput("name", t => t.Value = current.Name);
            m.UpdateTextInput("url", t => t.Value = current.Url);
        });
    }

    [ModalInteraction("portal:save", ignoreGroupNames: true)]
    public async Task SaveAsync(PortalForm form)
    {
        if (!await IsAdminAsync())
        {
            return;
        }

        if (!PortalAccess.TryNormalize(form.Url, out var url))
        {
            var current = await portal.GetAsync();
            var page = PortalViews.Settings(current, $"Not saved: \"{form.Url}\" isn't a website address I can use. " +
                                                     "It must be an https:// address, for example `https://armorex.org/members/`.");
            await RespondAsync(embed: page.Embed, components: page.Components, ephemeral: true);
            return;
        }

        await portal.SetAsync(PortalAccess.CleanName(form.Name), url);
        var saved = PortalViews.Settings(await portal.GetAsync(), "Saved. Members see the new portal straight away.");
        await RespondAsync(embed: saved.Embed, components: saved.Components, ephemeral: true);
    }

    [ComponentInteraction("portal:reset", ignoreGroupNames: true)]
    public async Task ResetAsync()
    {
        if (!await IsAdminAsync())
        {
            return;
        }

        await portal.ResetAsync();
        var page = PortalViews.Settings(await portal.GetAsync(), "Back to the default portal.");
        await ((SocketMessageComponent)Context.Interaction).UpdateAsync(m =>
        {
            m.Embed = page.Embed;
            m.Components = page.Components;
        });
    }

    private async Task<bool> IsAdminAsync()
    {
        if (Context.User is IGuildUser { GuildPermissions.ManageGuild: true })
        {
            return true;
        }

        await RespondAsync("Only people with **Manage Server** can change settings.", ephemeral: true);
        return false;
    }
}
