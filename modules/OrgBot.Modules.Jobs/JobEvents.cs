using Discord;
using Discord.WebSocket;
using Microsoft.Extensions.Logging;
using OrgBot.Abstractions.Discord;
using OrgBot.Abstractions.Events;

namespace OrgBot.Modules.Jobs;

/// <summary>
/// Links event jobs to Discord's own scheduled events: creates one when an event is posted, signs people up when they
/// press "Interested" there, and cancels it when the event is cancelled.
/// </summary>
public sealed class JobEvents(DiscordSocketClient client, JobsService jobs, IOrgGuild guild, IOrgEventBus events, ILogger<JobEvents> logger)
{
    public IDisposable Start()
    {
        client.GuildScheduledEventUserAdd += OnInterestedAsync;
        client.GuildScheduledEventUserRemove += OnNotInterestedAsync;
        var cancelled = events.Subscribe((orgEvent, ct) =>
        {
            if (orgEvent.Data is JobEventData data && long.TryParse(data.Job.Id, out var id))
            {
                _ = Task.Run(() => CancelDiscordEventAsync(id));
            }

            return Task.CompletedTask;
        }, "job.cancelled");
        return new Unhook(() =>
        {
            client.GuildScheduledEventUserAdd -= OnInterestedAsync;
            client.GuildScheduledEventUserRemove -= OnNotInterestedAsync;
            cancelled.Dispose();
        });
    }

    /// <summary>Creates the Discord event for an event job. Returns a problem to show the poster, or null if it worked.</summary>
    public async Task<string?> CreateDiscordEventAsync(Job job)
    {
        if (job is not { IsEvent: true, StartsAt: { } start } || guild.Guild is not { } server)
        {
            return null;
        }

        try
        {
            var created = await server.CreateEventAsync(
                name: job.Title,
                startTime: start,
                type: GuildScheduledEventType.External,
                privacyLevel: GuildScheduledEventPrivacyLevel.Private,
                description: Trim($"{job.Description}\n\nSign up on the event card or press Interested here. Reward: " +
                                  (job.Reward > 0 ? $"{job.Reward:N0} aUEC shared." : "none."), 1000),
                endTime: start.AddHours(Math.Max(1, job.DurationHours)),
                location: Trim($"{JobAreas.Name(job.Area)} · Event #{job.Id}", 100));
            await jobs.SetScheduledEventAsync(job.Id, created.Id);
            return null;
        }
        catch (Exception e)
        {
            logger.LogWarning(e, "Could not create the Discord event for job {JobId}", job.Id);
            return "The Discord event couldn't be created (the bot needs the **Manage Events** permission). The event card still works.";
        }
    }

    private async Task OnInterestedAsync(Cacheable<SocketUser, global::Discord.Rest.RestUser, IUser, ulong> user, SocketGuildEvent discordEvent)
    {
        try
        {
            if (await jobs.FindByScheduledEventAsync(discordEvent.Id) is { Status: JobStatus.Open } job)
            {
                var result = await jobs.AcceptAsync(job.Id, user.Id);
                if (result.Outcome == JobOutcome.LevelTooLow && await user.GetOrDownloadAsync() is { } member)
                {
                    await member.SendMessageAsync($"You can't sign up for **{job.Title}** yet: {result.Message}");
                }
            }
        }
        catch (Exception e)
        {
            logger.LogInformation(e, "Could not sync Interested for event {EventId}", discordEvent.Id);
        }
    }

    private async Task OnNotInterestedAsync(Cacheable<SocketUser, global::Discord.Rest.RestUser, IUser, ulong> user, SocketGuildEvent discordEvent)
    {
        try
        {
            if (await jobs.FindByScheduledEventAsync(discordEvent.Id) is { Status: JobStatus.Open } job)
            {
                await jobs.LeaveAsync(job.Id, user.Id);
            }
        }
        catch (Exception e)
        {
            logger.LogInformation(e, "Could not sync Not interested for event {EventId}", discordEvent.Id);
        }
    }

    private async Task CancelDiscordEventAsync(long jobId)
    {
        try
        {
            if (await jobs.GetAsync(jobId) is { ScheduledEventId: > 0 } job && guild.Guild?.GetEvent(job.ScheduledEventId) is { } discordEvent)
            {
                await discordEvent.DeleteAsync();
            }
        }
        catch (Exception e)
        {
            logger.LogInformation(e, "Could not cancel the Discord event for job {JobId}", jobId);
        }
    }

    private static string Trim(string text, int max) => text.Length <= max ? text : text[..(max - 1)] + "…";

    private sealed class Unhook(Action action) : IDisposable
    {
        public void Dispose() => action();
    }
}
