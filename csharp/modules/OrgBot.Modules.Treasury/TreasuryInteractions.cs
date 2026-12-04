using Discord;
using Discord.Interactions;
using Discord.WebSocket;
using OrgBot.Abstractions.Ui;

namespace OrgBot.Modules.Treasury;

/// <summary>The form shown by "Add money", "Take money out" and "Correct the balance".</summary>
public sealed class AmountForm : IModal
{
    public string Title => "Treasury";

    [InputLabel("Amount in aUEC")]
    [ModalTextInput("amount", TextInputStyle.Short, placeholder: "e.g. 250000, 250k or 1.5m", maxLength: 20)]
    public string Amount { get; set; } = "";

    [InputLabel("Note (what is it for?)")]
    [RequiredInput(false)]
    [ModalTextInput("note", TextInputStyle.Short, placeholder: "e.g. Cargo run profits", maxLength: TreasuryService.MaxNoteLength)]
    public string? Note { get; set; }
}

/// <summary>Every treasury button, form and dropdown.</summary>
public sealed class TreasuryInteractions(TreasuryService treasury, TreasuryAccess access) : InteractionModuleBase<SocketInteractionContext>
{
    [ComponentInteraction("treasury:earnings", ignoreGroupNames: true)]
    public async Task EarningsAsync() =>
        await RespondAsync(TreasuryViews.Earnings(await treasury.GetEarningsAsync(Context.User.Id)), ephemeral: true);

    [ComponentInteraction("treasury:history", ignoreGroupNames: true)]
    public async Task HistoryAsync()
    {
        if (!await IsFinanceAsync())
        {
            return;
        }

        await RespondAsync(TreasuryViews.History(await treasury.GetHistoryAsync(15)), ephemeral: true, allowedMentions: AllowedMentions.None);
    }

    [ComponentInteraction("treasury:reconcile", ignoreGroupNames: true)]
    public async Task ReconcileAsync()
    {
        if (await IsFinanceAsync())
        {
            await RespondAsync(TreasuryViews.Reconcile(await treasury.ReconcileAsync()), ephemeral: true);
        }
    }

    [ComponentInteraction("treasury:form:*", ignoreGroupNames: true)]
    public async Task OpenFormAsync(string kind)
    {
        if (!await IsFinanceAsync())
        {
            return;
        }

        var title = kind switch { "deposit" => "Add money", "withdraw" => "Take money out", _ => "Correct the balance" };
        await Context.Interaction.RespondWithModalAsync<AmountForm>(TreasuryViews.Id("submit", kind), modifyModal: m => m.WithTitle(title));
    }

    [ModalInteraction("treasury:submit:*", ignoreGroupNames: true)]
    public async Task SubmitAsync(string kind, AmountForm form)
    {
        if (!await IsFinanceAsync())
        {
            return;
        }

        if (!AmountParser.TryParse(form.Amount, out var amount))
        {
            await RespondAsync($"\"{form.Amount}\" isn't an amount I understand. Try something like `250000`, `250k` or `1.5m`.", ephemeral: true);
            return;
        }

        var result = kind switch
        {
            "deposit" => await treasury.DepositAsync(amount, Context.User.Id, form.Note),
            "withdraw" => await treasury.WithdrawAsync(amount, Context.User.Id, form.Note),
            _ => await treasury.SetAsync(amount, Context.User.Id, form.Note),
        };

        var page = TreasuryViews.Home(await treasury.GetStatusAsync(), isFinance: true, notice: (result.Succeeded ? "Done. " : "Not saved: ") + result.Message);
        await RespondAsync(embed: page.Embed, components: page.Components, ephemeral: true);
    }

    [ComponentInteraction("treasury:set-finance-role", ignoreGroupNames: true)]
    public async Task SetFinanceRoleAsync(string[] selected)
    {
        if (await IsAdminAsync() && ulong.TryParse(selected.FirstOrDefault(), out var roleId))
        {
            await access.SetFinanceRoleAsync(roleId);
            await RedrawSettingsAsync("Finance role saved.");
        }
    }

    [ComponentInteraction("treasury:set-announce-channel", ignoreGroupNames: true)]
    public async Task SetAnnounceChannelAsync(string[] selected)
    {
        if (await IsAdminAsync() && ulong.TryParse(selected.FirstOrDefault(), out var channelId))
        {
            await access.SetAnnounceChannelAsync(channelId);
            await RedrawSettingsAsync("Announcement channel saved. Make sure the bot can post there.");
        }
    }

    [ComponentInteraction("treasury:clear:*", ignoreGroupNames: true)]
    public async Task ClearAsync(string what)
    {
        if (!await IsAdminAsync())
        {
            return;
        }

        if (what == "finance-role")
        {
            await access.SetFinanceRoleAsync(0);
        }
        else
        {
            await access.SetAnnounceChannelAsync(0);
        }

        await RedrawSettingsAsync("Cleared.");
    }

    private async Task RedrawSettingsAsync(string notice)
    {
        var page = TreasuryViews.Settings(await access.GetFinanceRoleAsync(), await access.GetAnnounceChannelAsync(), notice);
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
