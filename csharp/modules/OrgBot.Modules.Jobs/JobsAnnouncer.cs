using System.Text.Json;
using Discord;
using Discord.WebSocket;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OrgBot.Abstractions.Events;

namespace OrgBot.Modules.Jobs;

/// <summary>Posts new jobs to the announcement channel. Listens on the event bus, like any other module could.</summary>
public sealed class JobsAnnouncer(DiscordSocketClient client, IOrgEventBus events, IOptions<JobsOptions> options, ILogger<JobsAnnouncer> logger)
{
    public IDisposable Start() => events.Subscribe(OnJobPostedAsync, "job.posted");

    private async Task OnJobPostedAsync(OrgEvent orgEvent, CancellationToken ct)
    {
        var channelId = options.Value.AnnounceChannelId;
        if (channelId == 0 || orgEvent.Data is not JobDto job)
        {
            return;
        }

        if (client.GetChannel(channelId) is not ITextChannel channel)
        {
            logger.LogWarning("Jobs announce channel {ChannelId} not found or not a text channel", channelId);
            return;
        }

        await channel.SendMessageAsync(embed: JobEmbeds.Build(job, $"<@{job.PostedBy}>"),
            allowedMentions: AllowedMentions.None, options: new RequestOptions { CancelToken = ct });
    }
}

internal static class JobEmbeds
{
    public static Embed Build(JobDto job, string postedBy) => new EmbedBuilder()
        .WithTitle($"Job #{job.Id}: {job.Title}")
        .WithDescription(job.Description ?? "")
        .AddField("Reward", $"{job.Reward:N0} aUEC", inline: true)
        .AddField("Crew", $"{job.Crew.Count}/{job.CrewSize}", inline: true)
        .AddField("Posted by", postedBy, inline: true)
        .WithFooter($"/job accept id:{job.Id}")
        .WithColor(job.Status == "open" ? new Color(0xF2, 0xA9, 0x3B) : Color.DarkGrey)
        .Build();
}
