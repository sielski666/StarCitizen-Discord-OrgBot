using Discord;
using Discord.Interactions;
using Discord.WebSocket;
using OrgBot.Abstractions.Ui;

namespace OrgBot.Modules.Jobs;

/// <summary>The "Post a job" form.</summary>
public sealed class PostJobForm : IModal
{
    public string Title => "Post a job";

    [InputLabel("What's the job?")]
    [ModalTextInput("title", TextInputStyle.Short, placeholder: "e.g. Cargo haul to Hurston", maxLength: 100)]
    public string JobTitle { get; set; } = "";

    [InputLabel("Reward for the whole crew (aUEC)")]
    [RequiredInput(false)]
    [ModalTextInput("reward", TextInputStyle.Short, placeholder: "e.g. 250000, 250k or 1.5m. Leave empty for none", maxLength: 20)]
    public string? Reward { get; set; }

    [InputLabel("How many crew do you need?")]
    [ModalTextInput("crew", TextInputStyle.Short, placeholder: "e.g. 3", maxLength: 3)]
    public string Crew { get; set; } = "";

    [InputLabel("Details (where, when, what ship)")]
    [RequiredInput(false)]
    [ModalTextInput("details", TextInputStyle.Paragraph, placeholder: "e.g. Meet at Area18 hangar 20:00 UTC, bring a Cutlass", maxLength: 1000)]
    public string? Details { get; set; }
}

/// <summary>Every jobs button, dropdown and form.</summary>
public sealed class JobInteractions(JobsService jobs, JobsAccess access, JobCards cards)
    : InteractionModuleBase<SocketInteractionContext>
{
    [ComponentInteraction("jobs:post", ignoreGroupNames: true)]
    public Task PostAsync() => Context.Interaction.RespondWithModalAsync<PostJobForm>(JobViews.Id("post-form"));

    [ModalInteraction("jobs:post-form", ignoreGroupNames: true)]
    public async Task PostFormAsync(PostJobForm form)
    {
        var problems = new List<string>();
        var reward = 0L;
        if (!string.IsNullOrWhiteSpace(form.Reward) && (!AmountParser.TryParse(form.Reward, out reward) || reward < 0))
        {
            problems.Add($"Reward: \"{form.Reward}\" isn't an amount. Try `250000`, `250k` or `1.5m`.");
        }

        if (!int.TryParse(form.Crew.Trim(), out var crew) || crew < 1 || crew > jobs.MaxCrewSize)
        {
            problems.Add($"Crew: enter a number from 1 to {jobs.MaxCrewSize}.");
        }

        if (string.IsNullOrWhiteSpace(form.JobTitle))
        {
            problems.Add("Job: give it a name.");
        }

        if (problems.Count > 0)
        {
            await RespondAsync("Nothing was posted. Please fix this and press **Post a job** again:\n• " + string.Join("\n• ", problems), ephemeral: true);
            return;
        }

        await DeferAsync(ephemeral: true);
        var job = await jobs.PostAsync(form.JobTitle, form.Details, reward, crew, Context.User.Id);
        var message = await cards.PostAsync(job, Context.Channel);
        await FollowupAsync($"Posted **Job #{job.Id}**{(message is null ? "" : $": {message.GetJumpUrl()}")}", ephemeral: true);
    }

    [ComponentInteraction("jobs:list:*", ignoreGroupNames: true)]
    public async Task ListAsync(string which)
    {
        var page = which switch
        {
            "mine" => JobViews.List("My jobs", await jobs.ListMineAsync(Context.User.Id),
                "You're not on any unfinished jobs. Press **Find a job** to join one."),
            "payout" => await CanApproveAsync()
                ? JobViews.List("Waiting for payout", await jobs.ListWaitingForPayoutAsync(), "Nothing is waiting for payout.")
                : null,
            _ => JobViews.List("Open jobs", await jobs.ListOpenAsync(), "No open jobs right now. Press **Post a job** to make one."),
        };
        if (page is not null)
        {
            await RespondAsync(embed: page.Embed, components: page.Components, ephemeral: true);
        }
    }

    [ComponentInteraction("jobs:view", ignoreGroupNames: true)]
    public async Task ViewAsync(string[] selected)
    {
        if (!long.TryParse(selected.FirstOrDefault(), out var id) || await jobs.GetAsync(id) is not { } job)
        {
            await RespondAsync("That job doesn't exist any more.", ephemeral: true);
            return;
        }

        var card = JobViews.Card(job);
        var link = JobCards.LinkTo(job, Context.Guild.Id);
        await RespondAsync(link is null ? null : $"Posted here: {link}", embed: card.Embed, components: card.Components,
            ephemeral: true, allowedMentions: AllowedMentions.None);
    }

    [ComponentInteraction("jobs:join:*", ignoreGroupNames: true)]
    public Task JoinAsync(long id) => ReplyAsync(jobs.AcceptAsync(id, Context.User.Id));

    [ComponentInteraction("jobs:leave:*", ignoreGroupNames: true)]
    public Task LeaveAsync(long id) => ReplyAsync(jobs.LeaveAsync(id, Context.User.Id));

    [ComponentInteraction("jobs:complete:*", ignoreGroupNames: true)]
    public async Task CompleteAsync(long id) =>
        await ReplyAsync(jobs.CompleteAsync(id, Context.User.Id, await IsJobAdminAsync()));

    [ComponentInteraction("jobs:cancel:*", ignoreGroupNames: true)]
    public async Task CancelAsync(long id)
    {
        if (await jobs.GetAsync(id) is not { } job)
        {
            await RespondAsync("That job doesn't exist any more.", ephemeral: true);
            return;
        }

        if (job.PostedBy != Context.User.Id && !await IsJobAdminAsync())
        {
            await RespondAsync("Only the person who posted the job, or a job admin, can cancel it.", ephemeral: true);
            return;
        }

        var page = JobViews.ConfirmCancel(job);
        await RespondAsync(embed: page.Embed, components: page.Components, ephemeral: true);
    }

    [ComponentInteraction("jobs:cancel-yes:*", ignoreGroupNames: true)]
    public async Task CancelConfirmedAsync(long id) =>
        await ReplyAsync(jobs.CancelAsync(id, Context.User.Id, await IsJobAdminAsync()), updateConfirmation: true);

    [ComponentInteraction("jobs:approve:*", ignoreGroupNames: true)]
    public async Task ApproveAsync(long id)
    {
        if (!await CanApproveAsync())
        {
            return;
        }

        if (await jobs.GetAsync(id) is not { Status: JobStatus.Completed } job)
        {
            await RespondAsync("That job isn't waiting for payout any more.", ephemeral: true);
            return;
        }

        var balance = access.Wallet is { } wallet ? await wallet.GetBalanceAsync() : (long?)null;
        var page = JobViews.ConfirmPayout(job, JobsService.SplitReward(job.Reward, job.Crew), balance);
        await RespondAsync(embed: page.Embed, components: page.Components, ephemeral: true, allowedMentions: AllowedMentions.None);
    }

    [ComponentInteraction("jobs:approve-yes:*", ignoreGroupNames: true)]
    public async Task ApproveConfirmedAsync(long id)
    {
        if (await CanApproveAsync())
        {
            await ReplyAsync(jobs.ApproveAsync(id, Context.User.Id, access.Wallet), updateConfirmation: true);
        }
    }

    [ComponentInteraction("jobs:set-board", ignoreGroupNames: true)]
    public async Task SetBoardAsync(string[] selected)
    {
        if (await IsServerManagerAsync() && ulong.TryParse(selected.FirstOrDefault(), out var channelId))
        {
            await access.SetBoardChannelAsync(channelId);
            await RedrawSettingsAsync("Job board channel saved. Make sure the bot can post there.");
        }
    }

    [ComponentInteraction("jobs:set-admin-role", ignoreGroupNames: true)]
    public async Task SetAdminRoleAsync(string[] selected)
    {
        if (await IsServerManagerAsync() && ulong.TryParse(selected.FirstOrDefault(), out var roleId))
        {
            await access.SetAdminRoleAsync(roleId);
            await RedrawSettingsAsync("Job admin role saved.");
        }
    }

    [ComponentInteraction("jobs:clear:*", ignoreGroupNames: true)]
    public async Task ClearAsync(string what)
    {
        if (!await IsServerManagerAsync())
        {
            return;
        }

        if (what == "board")
        {
            await access.SetBoardChannelAsync(0);
        }
        else
        {
            await access.SetAdminRoleAsync(0);
        }

        await RedrawSettingsAsync("Cleared.");
    }

    /// <summary>Runs an action and tells only the clicker what happened. The public card updates itself.</summary>
    private async Task ReplyAsync(Task<JobActionResult> action, bool updateConfirmation = false)
    {
        var component = (SocketMessageComponent)Context.Interaction;
        if (updateConfirmation)
        {
            await component.DeferAsync(ephemeral: true);
        }
        else
        {
            await DeferAsync(ephemeral: true);
        }

        var result = await action;
        var text = (result.Succeeded ? "" : "Couldn't do that: ") + result.Message;
        if (updateConfirmation)
        {
            // Replace the "Are you sure?" box so its button can't be pressed twice.
            await component.ModifyOriginalResponseAsync(m =>
            {
                m.Content = text;
                m.Embeds = Array.Empty<Embed>();
                m.Components = new ComponentBuilder().Build();
                m.AllowedMentions = AllowedMentions.None;
            });
        }
        else
        {
            await FollowupAsync(text, ephemeral: true, allowedMentions: AllowedMentions.None);
        }
    }

    private async Task RedrawSettingsAsync(string notice)
    {
        var page = JobViews.Settings(await access.GetBoardChannelAsync(), await access.GetAdminRoleAsync(), notice);
        await ((SocketMessageComponent)Context.Interaction).UpdateAsync(m =>
        {
            m.Embed = page.Embed;
            m.Components = page.Components;
        });
    }

    private async Task<bool> IsJobAdminAsync() => Context.User is IGuildUser member && await access.IsJobAdminAsync(member);

    private async Task<bool> CanApproveAsync()
    {
        if (Context.User is IGuildUser member && await access.CanApprovePayoutAsync(member))
        {
            return true;
        }

        await RespondAsync(access.Wallet is null
            ? "Only job admins can mark jobs as paid."
            : "Only Finance or server admins can approve payouts.", ephemeral: true);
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
