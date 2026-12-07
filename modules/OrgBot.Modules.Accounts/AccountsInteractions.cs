using Discord;
using Discord.Interactions;
using Discord.WebSocket;
using OrgBot.Abstractions.Ui;

namespace OrgBot.Modules.Accounts;

/// <summary>The form behind Finance's Give/Take buttons.</summary>
public sealed class AdjustForm : IModal
{
    public string Title => "Adjust account";

    [InputLabel("Amount")]
    [ModalTextInput("amount", TextInputStyle.Short, placeholder: "e.g. 50000, 50k or 1.5m", maxLength: 20)]
    public string Amount { get; set; } = "";

    [InputLabel("Reason (the member can see this)")]
    [RequiredInput(false)]
    [ModalTextInput("note", TextInputStyle.Short, placeholder: "e.g. Bonus for running the event", maxLength: 150)]
    public string? Note { get; set; }
}

/// <summary>Every accounts button, dropdown and form.</summary>
public sealed class AccountsInteractions(AccountsService accounts, AccountsAccess access, AccountsMenu menu, TierRoles tierRoles)
    : InteractionModuleBase<SocketInteractionContext>
{
    [ComponentInteraction("accounts:history:*", ignoreGroupNames: true)]
    public async Task HistoryAsync(ulong userId)
    {
        if (userId != Context.User.Id && !await IsFinanceAsync())
        {
            return;
        }

        await RespondAsync(AccountsViews.History(userId, await accounts.GetHistoryAsync(userId)), ephemeral: true, allowedMentions: AllowedMentions.None);
    }

    [ComponentInteraction("accounts:top", ignoreGroupNames: true)]
    public async Task TopAsync() =>
        await RespondAsync(AccountsViews.Top(await accounts.TopAsync(10), accounts.ReputationPerLevel, accounts.Tiers),
            ephemeral: true, allowedMentions: AllowedMentions.None);

    [ComponentInteraction("accounts:lookup", ignoreGroupNames: true)]
    public async Task LookupAsync(string[] selected)
    {
        if (!await IsFinanceAsync() || !ulong.TryParse(selected.FirstOrDefault(), out var userId))
        {
            return;
        }

        var page = await menu.BuildMemberAsync(userId, null, CancellationToken.None);
        await RespondAsync(embed: page.Embed, components: page.Components, ephemeral: true, allowedMentions: AllowedMentions.None);
    }

    [ComponentInteraction("accounts:adjust-form:*:*", ignoreGroupNames: true)]
    public async Task AdjustFormAsync(string kind, ulong userId)
    {
        if (!await IsFinanceAsync())
        {
            return;
        }

        var title = kind switch
        {
            "give" => "Give Org Credits",
            "take" => "Take Org Credits",
            "rep-up" => "Give reputation",
            _ => "Take reputation",
        };
        await Context.Interaction.RespondWithModalAsync<AdjustForm>(AccountsViews.Id("adjust", kind, userId), modifyModal: m => m.WithTitle(title));
    }

    [ModalInteraction("accounts:adjust:*:*", ignoreGroupNames: true)]
    public async Task AdjustAsync(string kind, ulong userId, AdjustForm form)
    {
        if (!await IsFinanceAsync())
        {
            return;
        }

        if (!AmountParser.TryParse(form.Amount, out var amount) || amount <= 0)
        {
            await RespondAsync($"\"{form.Amount}\" isn't an amount I understand. Try something like `50000`, `50k` or `1.5m`.", ephemeral: true);
            return;
        }

        var note = $"by <@{Context.User.Id}>" + (string.IsNullOrWhiteSpace(form.Note) ? "" : $": {form.Note.Trim()}");
        string notice;
        switch (kind)
        {
            case "give":
                await accounts.CreditAsync(userId, amount, "finance", note);
                notice = $"Gave {amount:N0} Org Credits.";
                break;
            case "take":
                var result = await accounts.DebitAsync(userId, amount, "finance", note);
                notice = result.Succeeded ? $"Took {amount:N0} Org Credits." : "Not changed: " + result.Message;
                break;
            default:
                var (_, after) = await accounts.AddReputationAsync(userId, kind == "rep-up" ? amount : -amount, "finance", note);
                if (await ((IGuild)Context.Guild).GetUserAsync(userId) is IGuildUser member)
                {
                    await tierRoles.SyncAsync(member);
                }

                notice = $"Reputation is now {after.Reputation:N0} (level {after.Level}).";
                break;
        }

        var page = await menu.BuildMemberAsync(userId, notice, CancellationToken.None);
        await RespondAsync(embed: page.Embed, components: page.Components, ephemeral: true, allowedMentions: AllowedMentions.None);
    }

    [ComponentInteraction("accounts:sync:*", ignoreGroupNames: true)]
    public async Task SyncAsync(ulong userId)
    {
        if (!await IsFinanceAsync())
        {
            return;
        }

        await DeferAsync(ephemeral: true);
        var text = await ((IGuild)Context.Guild).GetUserAsync(userId) is IGuildUser member
            ? await tierRoles.SyncAsync(member)
            : "That member isn't in the server any more.";
        await FollowupAsync(text, ephemeral: true);
    }

    [ComponentInteraction("accounts:sync-all", ignoreGroupNames: true)]
    public async Task SyncAllAsync()
    {
        if (!await IsFinanceAsync())
        {
            return;
        }

        await DeferAsync(ephemeral: true);
        var (count, problems, first) = await tierRoles.SyncEveryoneAsync();
        await FollowupAsync(problems == 0 ? $"Checked {count} member(s). Tier roles are up to date." : $"Checked {count} member(s). {first}",
            ephemeral: true);
    }

    [ComponentInteraction("accounts:set-tier-role:*", ignoreGroupNames: true)]
    public async Task SetTierRoleAsync(int level, string[] selected)
    {
        if (!await IsServerManagerAsync() || !ulong.TryParse(selected.FirstOrDefault(), out var roleId))
        {
            return;
        }

        if (Context.Guild.GetRole(roleId) is { } role && (role.IsManaged || role.Id == Context.Guild.EveryoneRole.Id))
        {
            await RespondAsync("That role belongs to Discord or another bot and can't be handed out. Pick a normal role.", ephemeral: true);
            return;
        }

        await access.SetTierRoleAsync(level, roleId);
        await RedrawSettingsAsync("Tier role saved. Press **Fix everyone's tier roles** in My account to apply it to existing members.");
    }

    [ComponentInteraction("accounts:clear-tier-roles", ignoreGroupNames: true)]
    public async Task ClearTierRolesAsync()
    {
        if (!await IsServerManagerAsync())
        {
            return;
        }

        foreach (var tier in accounts.Tiers)
        {
            await access.SetTierRoleAsync(tier.Level, 0);
        }

        await RedrawSettingsAsync("Tier roles cleared. Nobody's roles were changed.");
    }

    private async Task RedrawSettingsAsync(string notice)
    {
        var page = await menu.BuildSettingsPageAsync(notice, CancellationToken.None);
        await ((SocketMessageComponent)Context.Interaction).UpdateAsync(m =>
        {
            m.Embed = page.Embed;
            m.Components = page.Components;
        });
    }

    private async Task<bool> IsFinanceAsync()
    {
        if (Context.User is IGuildUser member && await access.IsFinanceAsync(member))
        {
            return true;
        }

        await RespondAsync("Only Finance or server admins can do that.", ephemeral: true);
        return false;
    }

    private async Task<bool> IsServerManagerAsync()
    {
        if (Context.User is IGuildUser { GuildPermissions.ManageGuild: true })
        {
            return true;
        }

        await RespondAsync("Only people with **Manage Server** can change settings.", ephemeral: true);
        return false;
    }
}
