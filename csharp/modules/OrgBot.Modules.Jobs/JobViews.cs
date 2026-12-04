using Discord;
using OrgBot.Abstractions.Ui;

namespace OrgBot.Modules.Jobs;

/// <summary>Every jobs screen. Pure functions of their inputs, so they can be tested.</summary>
public static class JobViews
{
    public const string AddonId = JobsAccess.AddonId;

    public static readonly Color Amber = new(0xF2, 0xA9, 0x3B);
    public static readonly Color Blue = new(0x4F, 0xD1, 0xE8);
    public static readonly Color Green = new(0x4A, 0xDE, 0x80);

    public static string Id(string action, params object[] args) => CustomIds.For(AddonId, action, args);

    /// <summary>The public job card. Buttons depend only on the job's state; who may press them is checked on click.</summary>
    public static MenuPage Card(Job job)
    {
        var (statusText, color) = job.Status switch
        {
            JobStatus.Open => (job.IsFull ? "Open · crew full" : "Open · looking for crew", Amber),
            JobStatus.Completed => ("Done · waiting for Finance to pay", Blue),
            JobStatus.Paid => ("Paid", Green),
            _ => ("Cancelled", Color.DarkGrey),
        };

        var embed = new EmbedBuilder()
            .WithTitle($"Job #{job.Id}: {job.Title}")
            .WithDescription(job.Description ?? "")
            .AddField("Status", statusText, inline: true)
            .AddField("Reward", job.Reward > 0 ? $"{job.Reward:N0} aUEC" : "None", inline: true)
            .AddField("Posted by", $"<@{job.PostedBy}>", inline: true)
            .AddField($"Crew {job.Crew.Count}/{job.CrewSize}", job.Crew.Count == 0 ? "Nobody yet" : string.Join(' ', job.Crew.Select(c => $"<@{c}>")))
            .WithColor(color)
            .WithFooter(job.Status switch
            {
                JobStatus.Open => "Press Join crew to sign up. The poster presses Mark complete when the job is done.",
                JobStatus.Completed => "Finance presses Approve payout to pay the crew from the treasury.",
                _ => $"Job #{job.Id}",
            })
            .Build();

        var components = new ComponentBuilder();
        switch (job.Status)
        {
            case JobStatus.Open:
                components
                    .WithButton("Join crew", Id("join", job.Id), ButtonStyle.Success, disabled: job.IsFull)
                    .WithButton("Leave crew", Id("leave", job.Id), ButtonStyle.Secondary)
                    .WithButton("Mark complete", Id("complete", job.Id), ButtonStyle.Primary)
                    .WithButton("Cancel job", Id("cancel", job.Id), ButtonStyle.Danger);
                break;
            case JobStatus.Completed:
                components
                    .WithButton("Approve payout", Id("approve", job.Id), ButtonStyle.Success)
                    .WithButton("Cancel job", Id("cancel", job.Id), ButtonStyle.Danger);
                break;
        }

        return new MenuPage(embed, components.Build());
    }

    public static MenuPage Home(int openCount, int waitingCount, int mineCount, bool canApprove, string? notice = null)
    {
        var embed = new EmbedBuilder()
            .WithTitle("Jobs")
            .WithDescription((notice is null ? "" : notice + "\n\n") +
                             $"**{openCount}** open job(s) looking for crew.\nYou're involved in **{mineCount}** unfinished job(s).")
            .WithColor(Amber);
        if (canApprove)
        {
            embed.AddField("Waiting for payout", waitingCount == 0 ? "Nothing to approve." : $"**{waitingCount}** job(s) need your approval.");
        }

        var components = new ComponentBuilder()
            .WithButton("Post a job", Id("post"), ButtonStyle.Success)
            .WithButton("Find a job", Id("list", "open"), ButtonStyle.Primary)
            .WithButton("My jobs", Id("list", "mine"), ButtonStyle.Secondary);
        if (canApprove)
        {
            components.WithButton("Approve payouts", Id("list", "payout"), ButtonStyle.Secondary, disabled: waitingCount == 0);
        }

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

        embed.WithDescription(string.Join('\n', jobs.Take(25).Select(j =>
            $"**#{j.Id} {j.Title}** · {(j.Reward > 0 ? $"{j.Reward:N0} aUEC" : "no reward")} · crew {j.Crew.Count}/{j.CrewSize}")) +
            (jobs.Count > 25 ? $"\n…and {jobs.Count - 25} more." : "") + "\n\nPick one below to see it and its buttons.");
        var menu = new SelectMenuBuilder().WithCustomId(Id("view")).WithPlaceholder("Choose a job");
        foreach (var job in jobs.Take(25))
        {
            menu.AddOption(Trim($"#{job.Id} {job.Title}", 100), job.Id.ToString(),
                Trim($"{(job.Reward > 0 ? $"{job.Reward:N0} aUEC" : "No reward")} · crew {job.Crew.Count}/{job.CrewSize}", 100));
        }

        components.WithSelectMenu(menu);
        return new MenuPage(embed.Build(), components.Build());
    }

    public static MenuPage ConfirmPayout(Job job, IReadOnlyList<CrewPayout> payouts, long? treasuryBalance)
    {
        var embed = new EmbedBuilder()
            .WithTitle($"Approve payout for job #{job.Id}?")
            .WithColor(Green)
            .AddField("Job", job.Title)
            .AddField("Crew gets", payouts.Count == 0 ? "—" : string.Join('\n', payouts.Select(p => $"<@{p.UserId}>: {p.Amount:N0} aUEC")));
        if (treasuryBalance is { } balance)
        {
            embed.WithDescription($"**{job.Reward:N0} aUEC** will be taken from the treasury (now {balance:N0} aUEC).");
            if (balance < job.Reward)
            {
                embed.AddField("Not enough money", "The treasury can't cover this yet. Add money in **Treasury** first.");
            }
        }
        else
        {
            embed.WithDescription("The Treasury feature is off, so this only marks the job as paid. **Pay the crew in-game yourself.**");
        }

        var components = new ComponentBuilder()
            .WithButton(treasuryBalance is null ? "Yes, mark as paid" : "Yes, pay the crew", Id("approve-yes", job.Id), ButtonStyle.Success,
                disabled: treasuryBalance is { } b && b < job.Reward);
        return new MenuPage(embed.Build(), components.Build());
    }

    public static MenuPage ConfirmCancel(Job job) => new(
        new EmbedBuilder()
            .WithTitle($"Cancel job #{job.Id}?")
            .WithDescription($"**{job.Title}** will be closed and nobody will be paid. This can't be undone.")
            .WithColor(Color.Red)
            .Build(),
        new ComponentBuilder().WithButton("Yes, cancel the job", Id("cancel-yes", job.Id), ButtonStyle.Danger).Build());

    public static MenuPage Settings(ulong boardChannelId, ulong adminRoleId, string? notice = null)
    {
        var embed = new EmbedBuilder()
            .WithTitle("Jobs settings")
            .WithDescription(notice ?? "Pick from the lists below. Changes save straight away.")
            .AddField("Job board channel", boardChannelId == 0 ? "Not set: jobs are posted where **Post a job** was pressed." : $"<#{boardChannelId}>")
            .AddField("Job admin role", adminRoleId == 0
                ? "Not set: only people with Manage Server can complete or cancel other people's jobs."
                : $"<@&{adminRoleId}> can complete or cancel any job.")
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
            .WithButton("Clear admin role", Id("clear", "admin-role"), ButtonStyle.Secondary, disabled: adminRoleId == 0, row: 2);
        return new MenuPage(embed, components.Build());
    }

    private static string Trim(string text, int max) => text.Length <= max ? text : text[..(max - 1)] + "…";
}
