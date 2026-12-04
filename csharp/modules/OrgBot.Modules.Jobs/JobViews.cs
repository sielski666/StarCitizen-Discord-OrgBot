using Discord;
using OrgBot.Abstractions.Capabilities;
using OrgBot.Abstractions.Ui;

namespace OrgBot.Modules.Jobs;

/// <summary>Every jobs screen. Pure functions of their inputs, so they can be tested.</summary>
public static class JobViews
{
    public const string AddonId = JobsAccess.AddonId;

    public static readonly Color Amber = new(0xF2, 0xA9, 0x3B);
    public static readonly Color Blue = new(0x4F, 0xD1, 0xE8);
    public static readonly Color Green = new(0x4A, 0xDE, 0x80);
    public static readonly Color Purple = new(0xB0, 0x8C, 0xFF);

    public static string Id(string action, params object[] args) => CustomIds.For(AddonId, action, args);

    public static string KindKey(JobKind kind) => kind == JobKind.Event ? "event" : "job";

    public static JobKind ParseKind(string key) => key == "event" ? JobKind.Event : JobKind.Job;

    /// <summary>The public card. Buttons depend only on the job's state; who may press them is checked on click.</summary>
    /// <param name="requirement">Tier needed to join, e.g. "🟦 Contractor (level 5+)", or null for anyone.</param>
    public static MenuPage Card(Job job, string? requirement = null)
    {
        var (statusText, color) = job.Status switch
        {
            JobStatus.Open when job.IsEvent => ("Open · sign up below", Purple),
            JobStatus.Open => (job.IsFull ? "Open · crew full" : "Open · looking for crew", Amber),
            JobStatus.Completed => ("Done · waiting for Finance to pay", Blue),
            JobStatus.Paid => ("Paid", Green),
            _ => ("Cancelled", Color.DarkGrey),
        };

        var embed = new EmbedBuilder()
            .WithTitle($"{(job.IsEvent ? "Event" : "Job")} #{job.Id}: {job.Title}")
            .WithDescription(job.Description ?? "")
            .AddField("Status", statusText, inline: true)
            .AddField("Reward", job.Reward > 0 ? $"{job.Reward:N0} aUEC{(job.IsEvent ? " shared" : "")}" : "None", inline: true)
            .AddField("Posted by", $"<@{job.PostedBy}>", inline: true)
            .AddField("Area", JobAreas.Name(job.Area), inline: true)
            .AddField("Who can join", requirement ?? "Anyone", inline: true)
            .WithColor(color);
        if (job.StartsAt is { } start)
        {
            embed.AddField("Starts", $"{TimestampTag.FromDateTimeOffset(start, TimestampTagStyles.LongDateTime)} ({TimestampTag.FromDateTimeOffset(start, TimestampTagStyles.Relative)})" +
                                     (job.DurationHours > 0 ? $" · about {job.DurationHours}h" : ""), inline: false);
        }

        var crewTitle = job.IsEvent ? $"Going ({job.Crew.Count})" : $"Crew {job.Crew.Count}/{job.CrewSize}";
        var crewText = job.Crew.Count == 0 ? "Nobody yet" : string.Join(' ', job.Crew.Take(60).Select(c => $"<@{c}>")) +
                                                           (job.Crew.Count > 60 ? $" +{job.Crew.Count - 60} more" : "");
        embed.AddField(crewTitle, crewText)
            .WithFooter(job.Status switch
            {
                JobStatus.Open when job.IsEvent => "Press I'm going (or Interested on the Discord event). The reward is shared by everyone who turns up.",
                JobStatus.Open => "Press Join crew to sign up. The poster presses Mark complete when the job is done.",
                JobStatus.Completed => "Finance presses Approve payout to pay everyone.",
                _ => $"{(job.IsEvent ? "Event" : "Job")} #{job.Id}",
            });

        var components = new ComponentBuilder();
        switch (job.Status)
        {
            case JobStatus.Open:
                components
                    .WithButton(job.IsEvent ? "I'm going" : "Join crew", Id("join", job.Id), ButtonStyle.Success, disabled: job.IsFull, row: 0)
                    .WithButton(job.IsEvent ? "Can't go" : "Leave crew", Id("leave", job.Id), ButtonStyle.Secondary, row: 0)
                    .WithButton("Mark complete", Id("complete", job.Id), ButtonStyle.Primary, row: 1)
                    .WithButton(job.IsEvent ? "Manage attendees" : "Manage crew", Id("crew", job.Id), ButtonStyle.Secondary, row: 1)
                    .WithButton(job.IsEvent ? "Cancel event" : "Cancel job", Id("cancel", job.Id), ButtonStyle.Danger, row: 1);
                break;
            case JobStatus.Completed:
                components
                    .WithButton("Approve payout", Id("approve", job.Id), ButtonStyle.Success)
                    .WithButton(job.IsEvent ? "Remove no-shows" : "Manage crew", Id("crew", job.Id), ButtonStyle.Secondary)
                    .WithButton(job.IsEvent ? "Cancel event" : "Cancel job", Id("cancel", job.Id), ButtonStyle.Danger);
                break;
        }

        return new MenuPage(embed.Build(), components.Build());
    }

    public static MenuPage Home(int openCount, int waitingCount, int mineCount, bool canApprove, string? notice = null)
    {
        var embed = new EmbedBuilder()
            .WithTitle("Jobs & events")
            .WithDescription((notice is null ? "" : notice + "\n\n") +
                             $"**{openCount}** open job(s) and event(s).\nYou're involved in **{mineCount}** unfinished one(s).")
            .WithColor(Amber);
        if (canApprove)
        {
            embed.AddField("Waiting for payout", waitingCount == 0 ? "Nothing to approve." : $"**{waitingCount}** need your approval.");
        }

        var components = new ComponentBuilder()
            .WithButton("Post a job", Id("new", "job"), ButtonStyle.Success, row: 0)
            .WithButton("Post an event", Id("new", "event"), ButtonStyle.Success, row: 0)
            .WithButton("Find a job", Id("list", "open"), ButtonStyle.Primary, row: 1)
            .WithButton("My jobs", Id("list", "mine"), ButtonStyle.Secondary, row: 1);
        if (canApprove)
        {
            components.WithButton("Approve payouts", Id("list", "payout"), ButtonStyle.Secondary, disabled: waitingCount == 0, row: 1);
        }

        return new MenuPage(embed.Build(), components.Build());
    }

    /// <summary>
    /// Step 1 of posting: pick the kind, area, tier and template from dropdowns (all pre-filled), then press Next.
    /// The current choices travel in the ids, so nothing needs to be remembered between clicks.
    /// </summary>
    public static MenuPage Draft(JobKind kind, string area, int minLevel, long templateId, IReadOnlyList<AccountTier>? tiers,
        IReadOnlyList<JobTemplate> templates, string? notice = null)
    {
        var state = new object[] { KindKey(kind), area, minLevel, templateId };
        var template = templates.FirstOrDefault(t => t.Id == templateId);
        var embed = new EmbedBuilder()
            .WithTitle(kind == JobKind.Event ? "Post an event" : "Post a job")
            .WithDescription((notice is null ? "" : notice + "\n\n") +
                             "Check the choices below, then press **Next: fill in the details**.\n" +
                             (kind == JobKind.Event
                                 ? "An event gets a Discord event too. Everyone who signs up shares the reward."
                                 : "A job has a crew of a set size. The crew shares the reward."))
            .AddField("Area", JobAreas.Name(area), inline: true)
            .AddField("Who can join", minLevel <= 0 ? "Anyone" : tiers?.LastOrDefault(t => t.Level <= minLevel)?.Display ?? $"Level {minLevel}+", inline: true)
            .WithColor(kind == JobKind.Event ? Purple : Amber);
        if (template is not null)
        {
            embed.AddField("Template", $"{template.Name}: the form will be filled in from it.", inline: true);
        }

        var components = new ComponentBuilder()
            .WithSelectMenu(new SelectMenuBuilder()
                .WithCustomId(Id("draft", ["kind", .. state]))
                .WithOptions(
                [
                    new SelectMenuOptionBuilder("A job (fixed crew size)", "job", isDefault: kind == JobKind.Job, emote: new Emoji("🛠️")),
                    new SelectMenuOptionBuilder("An event (date and time, anyone can sign up)", "event", isDefault: kind == JobKind.Event, emote: new Emoji("📅")),
                ]), row: 0)
            .WithSelectMenu(new SelectMenuBuilder()
                .WithCustomId(Id("draft", ["area", .. state]))
                .WithOptions(JobAreas.All.Select(a => new SelectMenuOptionBuilder(a.Name, a.Key, isDefault: a.Key == area, emote: new Emoji(a.Emoji))).ToList()),
                row: 1);
        var row = 2;
        if (tiers is { Count: > 1 })
        {
            components.WithSelectMenu(new SelectMenuBuilder()
                .WithCustomId(Id("draft", ["level", .. state]))
                .WithOptions(tiers.Take(25).Select(t => new SelectMenuOptionBuilder(
                    Trim(t.Level <= 0 ? $"Anyone ({t.Name})" : $"{t.Name} and up", 100), t.Level.ToString(),
                    t.Level <= 0 ? "No level needed" : $"Needs level {t.Level}+", isDefault: t.Level == minLevel)).ToList()), row: row++);
        }

        if (templates.Count > 0)
        {
            var options = new List<SelectMenuOptionBuilder> { new("No template", "0", "Start from an empty form", isDefault: templateId == 0) };
            options.AddRange(templates.Take(24).Select(t => new SelectMenuOptionBuilder(Trim(t.Name, 100), t.Id.ToString(),
                Trim($"{(t.Kind == JobKind.Event ? "Event" : "Job")} · {t.Title}", 100), isDefault: t.Id == templateId)));
            components.WithSelectMenu(new SelectMenuBuilder().WithCustomId(Id("draft", ["template", .. state])).WithOptions(options), row: row++);
        }

        components.WithButton("Next: fill in the details", Id("draft-next", state), ButtonStyle.Success, row: row);
        return new MenuPage(embed.Build(), components.Build());
    }

    /// <summary>A private list of jobs with a dropdown to open one.</summary>
    public static MenuPage List(string title, IReadOnlyList<Job> jobs, string emptyText)
    {
        var embed = new EmbedBuilder().WithTitle(title).WithColor(Amber);
        var components = new ComponentBuilder();
        if (jobs.Count == 0)
        {
            embed.WithDescription(emptyText);
            return new MenuPage(embed.Build(), components.Build());
        }

        embed.WithDescription(string.Join('\n', jobs.Take(25).Select(j => $"**{Label(j)}** · {Summary(j)}")) +
                              (jobs.Count > 25 ? $"\n…and {jobs.Count - 25} more." : "") + "\n\nPick one below to see it and its buttons.");
        var menu = new SelectMenuBuilder().WithCustomId(Id("view")).WithPlaceholder("Choose one");
        foreach (var job in jobs.Take(25))
        {
            menu.AddOption(Trim(Label(job), 100), job.Id.ToString(), Trim(Summary(job), 100), new Emoji(job.IsEvent ? "📅" : "🛠️"));
        }

        components.WithSelectMenu(menu);
        return new MenuPage(embed.Build(), components.Build());
    }

    private static string Label(Job j) => $"#{j.Id} {j.Title}";

    private static string Summary(Job j) =>
        $"{(j.Reward > 0 ? $"{j.Reward:N0} aUEC" : "no reward")} · " +
        (j.IsEvent ? $"{j.Crew.Count} going" + (j.StartsAt is { } s ? $" · {s:ddd d MMM HH:mm} UTC" : "") : $"crew {j.Crew.Count}/{j.CrewSize}") +
        (j.MinLevel > 0 ? $" · level {j.MinLevel}+" : "");

    public static MenuPage ConfirmPayout(PayoutPreview preview)
    {
        var job = preview.Job;
        var embed = new EmbedBuilder()
            .WithTitle($"Approve payout for #{job.Id}?")
            .WithColor(Green)
            .AddField(job.IsEvent ? "Event" : "Job", job.Title)
            .AddField(job.IsEvent ? "Attendees get" : "Crew gets",
                preview.Payouts.Count == 0 ? "—" : Trim(string.Join('\n', preview.Payouts.Select(p => $"<@{p.UserId}>: {p.Amount:N0} aUEC")), 1024));
        if (preview.TreasuryBalance is { } balance)
        {
            var into = preview.CreditsOn ? " into everyone's Org Credits" : "";
            embed.WithDescription($"**{job.Reward:N0} aUEC** will be paid from the treasury (now {balance:N0} aUEC){into}.");
            if (preview.Shortfall > 0)
            {
                embed.AddField("Not enough money", preview.BondsOn
                    ? $"The treasury is {preview.Shortfall:N0} aUEC short. What's there is paid now and the rest becomes IOUs."
                    : "The treasury can't cover this yet. Add money in **Treasury** first (or turn on the IOUs feature).");
            }
        }
        else
        {
            embed.WithDescription("The Treasury feature is off, so this only marks it as paid. **Pay everyone in-game yourself.**");
        }

        var components = new ComponentBuilder()
            .WithButton(preview.TreasuryBalance is null ? "Yes, mark as paid" : "Yes, pay them", Id("approve-yes", job.Id), ButtonStyle.Success,
                disabled: preview.Blocked);
        return new MenuPage(embed.Build(), components.Build());
    }

    public static MenuPage ConfirmCancel(Job job) => new(
        new EmbedBuilder()
            .WithTitle($"Cancel {job.Noun} #{job.Id}?")
            .WithDescription($"**{job.Title}** will be closed and nobody will be paid." +
                             (job.ScheduledEventId != 0 ? " Its Discord event is cancelled too." : "") + " This can't be undone.")
            .WithColor(Color.Red)
            .Build(),
        new ComponentBuilder().WithButton($"Yes, cancel the {job.Noun}", Id("cancel-yes", job.Id), ButtonStyle.Danger).Build());

    /// <summary>Organiser's page to add or remove people.</summary>
    /// <param name="names">Display names for the remove list; ids are shown for anyone missing.</param>
    public static MenuPage ManageCrew(Job job, IReadOnlyDictionary<ulong, string>? names = null, string? notice = null)
    {
        var who = job.IsEvent ? "attendees" : "crew";
        var embed = new EmbedBuilder()
            .WithTitle($"{(job.IsEvent ? "Attendees" : "Crew")} of #{job.Id}: {job.Title}")
            .WithDescription((notice is null ? "" : notice + "\n\n") +
                             (job.Status == JobStatus.Open
                                 ? $"Add someone with the first list, or remove someone with the second."
                                 : $"The {job.Noun} is marked complete: you can still remove no-shows so they aren't paid."))
            .AddField($"Current {who} ({job.Crew.Count})", job.Crew.Count == 0 ? "Nobody" : Trim(string.Join(' ', job.Crew.Select(c => $"<@{c}>")), 1024))
            .WithColor(job.IsEvent ? Purple : Amber);

        var components = new ComponentBuilder();
        if (job.Status == JobStatus.Open && !job.IsFull)
        {
            components.WithSelectMenu(new SelectMenuBuilder()
                .WithCustomId(Id("crew-add", job.Id))
                .WithType(ComponentType.UserSelect)
                .WithPlaceholder($"Add someone to the {who}")
                .WithMinValues(1).WithMaxValues(1), row: 0);
        }

        if (job.Crew.Count > 0 && job.Status is JobStatus.Open or JobStatus.Completed)
        {
            components.WithSelectMenu(new SelectMenuBuilder()
                .WithCustomId(Id("crew-remove", job.Id))
                .WithPlaceholder($"Remove someone from the {who}")
                .WithOptions(job.Crew.Take(25).Select(c => new SelectMenuOptionBuilder(
                    Trim(names is not null && names.TryGetValue(c, out var name) ? name : $"User {c}", 100), c.ToString())).ToList()), row: 1);
        }

        return new MenuPage(embed.Build(), components.Build());
    }

    public static MenuPage Settings(ulong boardChannelId, ulong adminRoleId, int templateCount, string? notice = null)
    {
        var embed = new EmbedBuilder()
            .WithTitle("Jobs settings")
            .WithDescription(notice ?? "Pick from the lists below. Changes save straight away.")
            .AddField("Job board channel", boardChannelId == 0 ? "Not set: jobs are posted where **Post a job** was pressed." : $"<#{boardChannelId}>")
            .AddField("Job admin role", adminRoleId == 0
                ? "Not set: only people with Manage Server can complete or cancel other people's jobs."
                : $"<@&{adminRoleId}> can complete or cancel any job, and save templates.")
            .AddField("Templates", templateCount == 0 ? "None yet. After posting a job, press **Save as template** to reuse it." : $"{templateCount} saved.")
            .WithColor(Amber)
            .Build();

        var components = new ComponentBuilder()
            .WithSelectMenu(new SelectMenuBuilder()
                .WithCustomId(Id("set-board"))
                .WithType(ComponentType.ChannelSelect)
                .WithChannelTypes(ChannelType.Text, ChannelType.News)
                .WithPlaceholder("Choose the job board channel")
                .WithMinValues(1).WithMaxValues(1), row: 0)
            .WithSelectMenu(new SelectMenuBuilder()
                .WithCustomId(Id("set-admin-role"))
                .WithType(ComponentType.RoleSelect)
                .WithPlaceholder("Choose the job admin role")
                .WithMinValues(1).WithMaxValues(1), row: 1)
            .WithButton("Clear board channel", Id("clear", "board"), ButtonStyle.Secondary, disabled: boardChannelId == 0, row: 2)
            .WithButton("Clear admin role", Id("clear", "admin-role"), ButtonStyle.Secondary, disabled: adminRoleId == 0, row: 2)
            .WithButton("Channel per area", Id("areas"), ButtonStyle.Primary, row: 3)
            .WithButton("Templates", Id("templates"), ButtonStyle.Primary, disabled: templateCount == 0, row: 3);
        return new MenuPage(embed, components.Build());
    }

    public static MenuPage AreaSettings(IReadOnlyDictionary<string, ulong> areaChannels, string? notice = null)
    {
        var embed = new EmbedBuilder()
            .WithTitle("Channel per area")
            .WithDescription((notice ?? "Jobs go to their area's channel if it has one, otherwise to the job board.") +
                             "\n\nPick an area below to change its channel.")
            .WithColor(Amber);
        foreach (var (key, name, emoji) in JobAreas.All)
        {
            embed.AddField($"{emoji} {name}", areaChannels.TryGetValue(key, out var c) && c != 0 ? $"<#{c}>" : "Job board", inline: true);
        }

        var components = new ComponentBuilder().WithSelectMenu(new SelectMenuBuilder()
            .WithCustomId(Id("area-pick"))
            .WithPlaceholder("Choose an area")
            .WithOptions(JobAreas.All.Select(a => new SelectMenuOptionBuilder(a.Name, a.Key, emote: new Emoji(a.Emoji))).ToList()));
        return new MenuPage(embed.Build(), components.Build());
    }

    public static MenuPage AreaChannel(string area, ulong channelId) => new(
        new EmbedBuilder()
            .WithTitle($"{JobAreas.Name(area)} channel")
            .WithDescription(channelId == 0 ? "Not set: these jobs go to the job board." : $"Now: <#{channelId}>")
            .WithColor(Amber)
            .Build(),
        new ComponentBuilder()
            .WithSelectMenu(new SelectMenuBuilder()
                .WithCustomId(Id("set-area", area))
                .WithType(ComponentType.ChannelSelect)
                .WithChannelTypes(ChannelType.Text, ChannelType.News)
                .WithPlaceholder($"Choose the channel for {JobAreas.Name(area)} jobs")
                .WithMinValues(1).WithMaxValues(1), row: 0)
            .WithButton("Use the job board instead", Id("clear-area", area), ButtonStyle.Secondary, disabled: channelId == 0, row: 1)
            .WithButton("Back", Id("areas-back"), ButtonStyle.Secondary, row: 1)
            .Build());

    public static MenuPage Templates(IReadOnlyList<JobTemplate> templates, string? notice = null)
    {
        var embed = new EmbedBuilder()
            .WithTitle("Job templates")
            .WithDescription((notice is null ? "" : notice + "\n\n") +
                             (templates.Count == 0
                                 ? "No templates. After posting a job, press **Save as template** to reuse it."
                                 : string.Join('\n', templates.Select(t => $"**{t.Name}** · {(t.Kind == JobKind.Event ? "event" : "job")} · {t.Title} · " +
                                                                         (t.Reward > 0 ? $"{t.Reward:N0} aUEC" : "no reward")))))
            .WithColor(Amber);
        var components = new ComponentBuilder();
        if (templates.Count > 0)
        {
            components.WithSelectMenu(new SelectMenuBuilder()
                .WithCustomId(Id("template-delete"))
                .WithPlaceholder("Delete a template")
                .WithOptions(templates.Take(25).Select(t => new SelectMenuOptionBuilder(Trim(t.Name, 100), t.Id.ToString(), Trim(t.Title, 100))).ToList()));
        }

        return new MenuPage(embed.Build(), components.Build());
    }

    /// <summary>Shown to the poster after posting.</summary>
    public static MessageComponent AfterPost(Job job, bool canSaveTemplate) => canSaveTemplate
        ? new ComponentBuilder().WithButton("Save as template", Id("save-template", job.Id), ButtonStyle.Secondary).Build()
        : new ComponentBuilder().Build();

    private static string Trim(string text, int max) => text.Length <= max ? text : text[..(max - 1)] + "…";
}
