using Discord;
using Discord.Interactions;
using Discord.WebSocket;

namespace OrgBot.Modules.Jobs;

[Group("job", "Org job board")]
public sealed class JobCommands(JobsService jobs) : InteractionModuleBase<SocketInteractionContext>
{
    [SlashCommand("post", "Post a job for org members to crew.")]
    public async Task PostAsync(
        [Summary(description: "What's the job?"), MaxLength(100)] string title,
        [Summary(description: "Reward in aUEC"), MinValue(0)] long reward,
        [Summary(description: "How many crew are needed"), MinValue(1), MaxValue(50)] int crew,
        [Summary(description: "Details, meeting point, ship...")] string? details = null)
    {
        var job = await jobs.PostAsync(title, details, reward, crew, Context.User.Id);
        await RespondAsync(embed: JobEmbeds.Build(JobDto.From(job), Context.User.Mention), allowedMentions: AllowedMentions.None);
    }

    [SlashCommand("list", "Show open jobs.")]
    public async Task ListAsync()
    {
        var open = await jobs.ListOpenAsync();
        if (open.Count == 0)
        {
            await RespondAsync("No open jobs right now. Post one with `/job post`.", ephemeral: true);
            return;
        }

        var lines = open.Take(25).Select(j => $"**#{j.Id}** {j.Title} · {j.Reward:N0} aUEC · crew {j.Crew.Count}/{j.CrewSize}");
        await RespondAsync(string.Join('\n', lines), ephemeral: true);
    }

    [SlashCommand("accept", "Join a job's crew.")]
    public async Task AcceptAsync([Summary(description: "Job number")] long id)
    {
        var result = await jobs.AcceptAsync(id, Context.User.Id);
        await RespondAsync(result.Succeeded
            ? $"You're on the crew for **#{id} {result.Job!.Title}** ({result.Job.Crew.Count}/{result.Job.CrewSize})."
            : result.Message, ephemeral: true);
    }

    [SlashCommand("leave", "Leave a job's crew.")]
    public async Task LeaveAsync([Summary(description: "Job number")] long id)
    {
        var result = await jobs.LeaveAsync(id, Context.User.Id);
        await RespondAsync(result.Succeeded ? $"You left the crew for **#{id}**." : result.Message, ephemeral: true);
    }

    [SlashCommand("close", "Close a job you posted.")]
    public async Task CloseAsync([Summary(description: "Job number")] long id)
    {
        var canManage = Context.User is SocketGuildUser member && member.GuildPermissions.ManageGuild;
        var result = await jobs.CloseAsync(id, Context.User.Id, canManage);
        await RespondAsync(result.Succeeded ? $"Job **#{id}** closed." : result.Message, ephemeral: true);
    }
}
