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

/// <summary>The "Post an event" form.</summary>
public sealed class PostEventForm : IModal
{
    public string Title => "Post an event";

    [InputLabel("What's the event?")]
    [ModalTextInput("title", TextInputStyle.Short, placeholder: "e.g. Org mining op at Aberdeen", maxLength: 100)]
    public string EventTitle { get; set; } = "";

    [InputLabel("When does it start? (UTC)")]
    [ModalTextInput("when", TextInputStyle.Short, placeholder: "e.g. tomorrow 20:00, sat 19:30, in 2h, 2026-12-24 18:00", maxLength: 40)]
    public string When { get; set; } = "";

    [InputLabel("How many hours will it run?")]
    [ModalTextInput("hours", TextInputStyle.Short, placeholder: "e.g. 2", maxLength: 2, initValue: "2")]
    public string Hours { get; set; } = "2";

    [InputLabel("Reward shared by everyone who comes (aUEC)")]
    [RequiredInput(false)]
    [ModalTextInput("reward", TextInputStyle.Short, placeholder: "e.g. 1m. Leave empty for none", maxLength: 20)]
    public string? Reward { get; set; }

    [InputLabel("Details (meeting point, ships, what to bring)")]
    [RequiredInput(false)]
    [ModalTextInput("details", TextInputStyle.Paragraph, placeholder: "e.g. Meet at Everus Harbor, bring a Prospector", maxLength: 1000)]
    public string? Details { get; set; }
}

/// <summary>Name for a saved template.</summary>
public sealed class TemplateNameForm : IModal
{
    public string Title => "Save as template";

    [InputLabel("Template name")]
    [ModalTextInput("name", TextInputStyle.Short, placeholder: "e.g. Weekly cargo run", maxLength: 50)]
    public string Name { get; set; } = "";
}

/// <summary>Every jobs button, dropdown and form.</summary>
public sealed class JobInteractions(JobsService jobs, JobsAccess access, JobCards cards, JobEvents discordEvents, JobsMenu menu)
    : InteractionModuleBase<SocketInteractionContext>
{
    // ---- Posting: pick options, then fill in a form ----

    [ComponentInteraction("jobs:new:*", ignoreGroupNames: true)]
    public async Task NewAsync(string kind)
    {
        var page = await menu.BuildDraftAsync(JobViews.ParseKind(kind), JobAreas.Default, 0, 0, null, CancellationToken.None);
        await RespondAsync(embed: page.Embed, components: page.Components, ephemeral: true);
    }

    [ComponentInteraction("jobs:draft:*:*:*:*:*", ignoreGroupNames: true)]
    public async Task DraftChangedAsync(string field, string kind, string area, int level, long templateId, string[] selected)
    {
        var value = selected.FirstOrDefault() ?? "";
        var draftKind = JobViews.ParseKind(kind);
        string? notice = null;
        switch (field)
        {
            case "kind":
                draftKind = JobViews.ParseKind(value);
                break;
            case "area":
                area = JobAreas.Normalize(value);
                break;
            case "level":
                level = int.TryParse(value, out var l) ? Math.Max(0, l) : 0;
                break;
            case "template":
                templateId = long.TryParse(value, out var t) ? t : 0;
                if (await jobs.GetTemplateAsync(templateId) is { } template)
                {
                    (draftKind, area, level) = (template.Kind, template.Area, template.MinLevel);
                    notice = $"Using **{template.Name}**.";
                }

                break;
        }

        var page = await menu.BuildDraftAsync(draftKind, area, level, templateId, notice, CancellationToken.None);
        await ((SocketMessageComponent)Context.Interaction).UpdateAsync(m =>
        {
            m.Embed = page.Embed;
            m.Components = page.Components;
        });
    }

    [ComponentInteraction("jobs:draft-next:*:*:*:*", ignoreGroupNames: true)]
    public async Task DraftNextAsync(string kind, string area, int level, long templateId)
    {
        var template = templateId > 0 ? await jobs.GetTemplateAsync(templateId) : null;
        if (JobViews.ParseKind(kind) == JobKind.Event)
        {
            await Context.Interaction.RespondWithModalAsync<PostEventForm>(JobViews.Id("post-event", area, level), modifyModal: m =>
            {
                if (template is not null)
                {
                    m.UpdateTextInput("title", t => t.Value = template.Title);
                    m.UpdateTextInput("hours", t => t.Value = Math.Max(1, template.DurationHours).ToString());
                    m.UpdateTextInput("reward", t => t.Value = template.Reward > 0 ? template.Reward.ToString() : null);
                    m.UpdateTextInput("details", t => t.Value = template.Description);
                }
            });
            return;
        }

        await Context.Interaction.RespondWithModalAsync<PostJobForm>(JobViews.Id("post-form", area, level), modifyModal: m =>
        {
            if (template is not null)
            {
                m.UpdateTextInput("title", t => t.Value = template.Title);
                m.UpdateTextInput("crew", t => t.Value = template.CrewSize.ToString());
                m.UpdateTextInput("reward", t => t.Value = template.Reward > 0 ? template.Reward.ToString() : null);
                m.UpdateTextInput("details", t => t.Value = template.Description);
            }
        });
    }

    [ModalInteraction("jobs:post-form:*:*", ignoreGroupNames: true)]
    public async Task PostFormAsync(string area, int level, PostJobForm form)
    {
        var problems = new List<string>();
        var reward = ParseReward(form.Reward, problems);
        if (!int.TryParse(form.Crew.Trim(), out var crew))
        {
            crew = 0; // reported by Validate
        }

        await PostAsync(new JobDraft(JobKind.Job, form.JobTitle, form.Details, reward, crew, area, level), problems, "Post a job");
    }

    [ModalInteraction("jobs:post-event:*:*", ignoreGroupNames: true)]
    public async Task PostEventAsync(string area, int level, PostEventForm form)
    {
        var problems = new List<string>();
        var reward = ParseReward(form.Reward, problems);
        DateTimeOffset? start = null;
        if (EventTime.TryParse(form.When, jobs.Now, out var parsed))
        {
            start = parsed;
        }
        else
        {
            problems.Add($"Start time: \"{form.When}\" isn't a time I understand, or it's in the past. Try {EventTime.Examples}.");
        }

        if (!int.TryParse(form.Hours.Trim(), out var hours))
        {
            hours = 0; // reported by Validate
        }

        await PostAsync(new JobDraft(JobKind.Event, form.EventTitle, form.Details, reward, 0, area, level, start, hours), problems, "Post an event");
    }

    private async Task PostAsync(JobDraft draft, List<string> problems, string buttonName)
    {
        // Skip the generic start-time message if the form handler already explained what was wrong with it.
        var alreadyExplained = problems.Any(p => p.StartsWith("Start time", StringComparison.Ordinal));
        problems.AddRange(jobs.Validate(draft).Where(p => !(alreadyExplained && p.StartsWith("Start time", StringComparison.Ordinal))));
        if (problems.Count > 0)
        {
            await RespondAsync($"Nothing was posted. Please fix this and press **{buttonName}** again:\n• " + string.Join("\n• ", problems), ephemeral: true);
            return;
        }

        await DeferAsync(ephemeral: true);
        var job = await jobs.PostAsync(draft, Context.User.Id);
        string? problem = null;
        if (job.IsEvent)
        {
            problem = await discordEvents.CreateDiscordEventAsync(job);
        }

        var message = await cards.PostAsync(job, Context.Channel);
        var text = $"Posted **{(job.IsEvent ? "Event" : "Job")} #{job.Id}**{(message is null ? "" : $": {message.GetJumpUrl()}")}";
        if (job.StartsAt is { } start)
        {
            text += $"\nIt starts {TimestampTag.FromDateTimeOffset(start, TimestampTagStyles.LongDateTime)} in your time zone " +
                    $"({TimestampTag.FromDateTimeOffset(start, TimestampTagStyles.Relative)}). Wrong? Cancel it and post again.";
        }

        if (problem is not null)
        {
            text += "\n⚠️ " + problem;
        }

        await FollowupAsync(text, components: JobViews.AfterPost(job, await IsJobAdminAsync()), ephemeral: true);
    }

    private static long ParseReward(string? text, List<string> problems)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return 0;
        }

        if (AmountParser.TryParse(text, out var reward) && reward >= 0)
        {
            return reward;
        }

        problems.Add($"Reward: \"{text}\" isn't an amount. Try `250000`, `250k` or `1.5m`.");
        return 0;
    }

    // ---- Finding jobs ----

    [ComponentInteraction("jobs:list:*", ignoreGroupNames: true)]
    public async Task ListAsync(string which)
    {
        var page = which switch
        {
            "mine" => JobViews.List("My jobs & events", await jobs.ListMineAsync(Context.User.Id),
                "You're not on anything unfinished. Press **Find a job** to join one."),
            "payout" => await CanApproveAsync()
                ? JobViews.List("Waiting for payout", await jobs.ListWaitingForPayoutAsync(), "Nothing is waiting for payout.")
                : null,
            _ => JobViews.List("Open jobs & events", await jobs.ListOpenAsync(), "Nothing open right now. Press **Post a job** to make one."),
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

        var card = cards.Build(job);
        var link = JobCards.LinkTo(job, Context.Guild.Id);
        await RespondAsync(link is null ? null : $"Posted here: {link}", embed: card.Embed, components: card.Components,
            ephemeral: true, allowedMentions: AllowedMentions.None);
    }

    // ---- Card buttons ----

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
            await RespondAsync($"Only the person who posted the {job.Noun}, or a job admin, can cancel it.", ephemeral: true);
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
            await RespondAsync("That isn't waiting for payout any more.", ephemeral: true);
            return;
        }

        var page = JobViews.ConfirmPayout(await jobs.PreviewPayoutAsync(job));
        await RespondAsync(embed: page.Embed, components: page.Components, ephemeral: true, allowedMentions: AllowedMentions.None);
    }

    [ComponentInteraction("jobs:approve-yes:*", ignoreGroupNames: true)]
    public async Task ApproveConfirmedAsync(long id)
    {
        if (await CanApproveAsync())
        {
            await ReplyAsync(jobs.ApproveAsync(id, Context.User.Id), updateConfirmation: true);
        }
    }

    // ---- Crew / attendees ----

    [ComponentInteraction("jobs:crew:*", ignoreGroupNames: true)]
    public async Task CrewAsync(long id)
    {
        if (await jobs.GetAsync(id) is not { } job)
        {
            await RespondAsync("That job doesn't exist any more.", ephemeral: true);
            return;
        }

        if (job.PostedBy != Context.User.Id && !await IsJobAdminAsync())
        {
            await RespondAsync($"Only the person who posted the {job.Noun}, or a job admin, can manage who's on it.", ephemeral: true);
            return;
        }

        var page = JobViews.ManageCrew(job, Names(job));
        await RespondAsync(embed: page.Embed, components: page.Components, ephemeral: true, allowedMentions: AllowedMentions.None);
    }

    [ComponentInteraction("jobs:crew-add:*", ignoreGroupNames: true)]
    public async Task CrewAddAsync(long id, string[] selected)
    {
        if (!ulong.TryParse(selected.FirstOrDefault(), out var userId))
        {
            return;
        }

        if (Context.Guild.GetUser(userId) is { IsBot: true })
        {
            await RespondAsync("Bots can't join jobs.", ephemeral: true);
            return;
        }

        await RedrawCrewAsync(await jobs.AddByOrganiserAsync(id, userId, Context.User.Id, await IsJobAdminAsync()), id);
    }

    [ComponentInteraction("jobs:crew-remove:*", ignoreGroupNames: true)]
    public async Task CrewRemoveAsync(long id, string[] selected)
    {
        if (ulong.TryParse(selected.FirstOrDefault(), out var userId))
        {
            await RedrawCrewAsync(await jobs.RemoveByOrganiserAsync(id, userId, Context.User.Id, await IsJobAdminAsync()), id);
        }
    }

    private async Task RedrawCrewAsync(JobActionResult result, long id)
    {
        if (result.Outcome is JobOutcome.NotAllowed or JobOutcome.NotFound || await jobs.GetAsync(id) is not { } job)
        {
            await RespondAsync(result.Message, ephemeral: true);
            return;
        }

        var page = JobViews.ManageCrew(job, Names(job), (result.Succeeded ? "" : "Couldn't do that: ") + result.Message);
        await ((SocketMessageComponent)Context.Interaction).UpdateAsync(m =>
        {
            m.Embed = page.Embed;
            m.Components = page.Components;
            m.AllowedMentions = AllowedMentions.None;
        });
    }

    private Dictionary<ulong, string> Names(Job job) => job.Crew
        .Select(id => (id, user: Context.Guild.GetUser(id)))
        .Where(x => x.user is not null)
        .ToDictionary(x => x.id, x => x.user!.DisplayName);

    // ---- Templates ----

    [ComponentInteraction("jobs:save-template:*", ignoreGroupNames: true)]
    public async Task SaveTemplateAsync(long id)
    {
        if (await RequireJobAdminAsync())
        {
            await Context.Interaction.RespondWithModalAsync<TemplateNameForm>(JobViews.Id("template-name", id));
        }
    }

    [ModalInteraction("jobs:template-name:*", ignoreGroupNames: true)]
    public async Task TemplateNameAsync(long id, TemplateNameForm form)
    {
        if (!await RequireJobAdminAsync())
        {
            return;
        }

        if (await jobs.GetAsync(id) is not { } job || string.IsNullOrWhiteSpace(form.Name))
        {
            await RespondAsync("Nothing saved: the job is gone or the name was empty.", ephemeral: true);
            return;
        }

        var template = await jobs.SaveTemplateAsync(form.Name, job);
        await RespondAsync($"Saved template **{template.Name}**. Pick it from the list next time you press **Post a job**.", ephemeral: true);
    }

    [ComponentInteraction("jobs:templates", ignoreGroupNames: true)]
    public async Task TemplatesAsync()
    {
        if (await RequireJobAdminAsync())
        {
            var page = JobViews.Templates(await jobs.ListTemplatesAsync());
            await RespondAsync(embed: page.Embed, components: page.Components, ephemeral: true);
        }
    }

    [ComponentInteraction("jobs:template-delete", ignoreGroupNames: true)]
    public async Task DeleteTemplateAsync(string[] selected)
    {
        if (!await RequireJobAdminAsync() || !long.TryParse(selected.FirstOrDefault(), out var id))
        {
            return;
        }

        var name = (await jobs.GetTemplateAsync(id))?.Name;
        await jobs.DeleteTemplateAsync(id);
        var page = JobViews.Templates(await jobs.ListTemplatesAsync(), name is null ? null : $"Deleted **{name}**.");
        await ((SocketMessageComponent)Context.Interaction).UpdateAsync(m =>
        {
            m.Embed = page.Embed;
            m.Components = page.Components;
        });
    }

    // ---- Settings ----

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

    [ComponentInteraction("jobs:areas", ignoreGroupNames: true)]
    public async Task AreasAsync()
    {
        if (await IsServerManagerAsync())
        {
            var page = await menu.BuildAreasAsync(null, CancellationToken.None);
            await RespondAsync(embed: page.Embed, components: page.Components, ephemeral: true);
        }
    }

    [ComponentInteraction("jobs:areas-back", ignoreGroupNames: true)]
    public async Task AreasBackAsync()
    {
        if (await IsServerManagerAsync())
        {
            await UpdateWithAsync(await menu.BuildAreasAsync(null, CancellationToken.None));
        }
    }

    [ComponentInteraction("jobs:area-pick", ignoreGroupNames: true)]
    public async Task AreaPickAsync(string[] selected)
    {
        if (!await IsServerManagerAsync())
        {
            return;
        }

        var area = JobAreas.Normalize(selected.FirstOrDefault());
        await UpdateWithAsync(JobViews.AreaChannel(area, await access.GetAreaChannelAsync(area)));
    }

    [ComponentInteraction("jobs:set-area:*", ignoreGroupNames: true)]
    public async Task SetAreaAsync(string area, string[] selected)
    {
        if (await IsServerManagerAsync() && ulong.TryParse(selected.FirstOrDefault(), out var channelId))
        {
            await access.SetAreaChannelAsync(JobAreas.Normalize(area), channelId);
            await UpdateWithAsync(await menu.BuildAreasAsync($"Saved: {JobAreas.Name(area)} jobs now go to <#{channelId}>.", CancellationToken.None));
        }
    }

    [ComponentInteraction("jobs:clear-area:*", ignoreGroupNames: true)]
    public async Task ClearAreaAsync(string area)
    {
        if (await IsServerManagerAsync())
        {
            await access.SetAreaChannelAsync(JobAreas.Normalize(area), 0);
            await UpdateWithAsync(await menu.BuildAreasAsync($"{JobAreas.Name(area)} jobs now go to the job board.", CancellationToken.None));
        }
    }

    // ---- Helpers ----

    /// <summary>Runs an action and tells only the clicker what happened. The public card updates itself.</summary>
    private async Task ReplyAsync(Task<JobActionResult> action, bool updateConfirmation = false)
    {
        var component = (SocketMessageComponent)Context.Interaction;
        await DeferAsync(ephemeral: true);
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

    private Task UpdateWithAsync(MenuPage page) => ((SocketMessageComponent)Context.Interaction).UpdateAsync(m =>
    {
        m.Embed = page.Embed;
        m.Components = page.Components;
    });

    private async Task RedrawSettingsAsync(string notice) => await UpdateWithAsync(await menu.BuildSettingsPageAsync(notice, CancellationToken.None));

    private async Task<bool> IsJobAdminAsync() => Context.User is IGuildUser member && await access.IsJobAdminAsync(member);

    private async Task<bool> RequireJobAdminAsync()
    {
        if (await IsJobAdminAsync())
        {
            return true;
        }

        await RespondAsync("Only job admins (or people with Manage Server) can manage templates.", ephemeral: true);
        return false;
    }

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
