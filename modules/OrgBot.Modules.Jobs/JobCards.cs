using Discord;
using Discord.WebSocket;
using Microsoft.Extensions.Logging;
using OrgBot.Abstractions.Events;
using OrgBot.Abstractions.Ui;

namespace OrgBot.Modules.Jobs;

/// <summary>Posts job cards and keeps them up to date whenever a job changes (from buttons, the overlay or the API).</summary>
public sealed class JobCards(DiscordSocketClient client, JobsService jobs, JobsAccess access, IOrgEventBus events, ILogger<JobCards> logger)
{
    public IDisposable Start() => events.Subscribe((orgEvent, ct) =>
    {
        if (orgEvent.Data is JobEventData data && long.TryParse(data.Job.Id, out var id))
        {
            // Off the caller's path: editing a Discord message can be slow and must not hold up the button reply.
            _ = Task.Run(() => RefreshAsync(id));
        }

        return Task.CompletedTask;
    }, "job.");

    public MenuPage Build(Job job) => JobViews.Card(job, jobs.Requirement(job.MinLevel));

    /// <summary>Posts a new job's card in its area's channel, else the job board, else <paramref name="fallback"/>.</summary>
    public async Task<IUserMessage?> PostAsync(Job job, IMessageChannel fallback)
    {
        var channelId = await access.GetChannelForAsync(job.Area);
        var channel = channelId != 0 && client.GetChannel(channelId) is IMessageChannel board ? board : fallback;
        var card = Build(job);
        var message = await channel.SendMessageAsync(embed: card.Embed, components: card.Components, allowedMentions: AllowedMentions.None);
        await jobs.SetCardAsync(job.Id, channel.Id, message.Id);
        return message;
    }

    public async Task RefreshAsync(long jobId)
    {
        try
        {
            if (await jobs.GetAsync(jobId) is not { CardMessageId: > 0 } job ||
                client.GetChannel(job.CardChannelId) is not IMessageChannel channel ||
                await channel.GetMessageAsync(job.CardMessageId) is not IUserMessage message)
            {
                return;
            }

            var card = Build(job);
            await message.ModifyAsync(m =>
            {
                m.Embed = card.Embed;
                m.Components = card.Components;
                m.AllowedMentions = AllowedMentions.None;
            });
        }
        catch (Exception e)
        {
            logger.LogWarning(e, "Could not update the card for job {JobId}", jobId);
        }
    }

    public static string? LinkTo(Job job, ulong guildId) =>
        job.CardMessageId == 0 ? null : $"https://discord.com/channels/{guildId}/{job.CardChannelId}/{job.CardMessageId}";
}
