using Discord;
using Discord.WebSocket;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OrgBot.Abstractions.Events;

namespace OrgBot.Modules.Treasury;

/// <summary>Posts every treasury change to the configured channel.</summary>
public sealed class TreasuryAnnouncer(
    DiscordSocketClient client, IOrgEventBus events, IOptionsMonitor<TreasuryOptions> options, ILogger<TreasuryAnnouncer> logger)
{
    public IDisposable Start() => events.Subscribe(OnUpdatedAsync, "treasury.updated");

    private async Task OnUpdatedAsync(OrgEvent orgEvent, CancellationToken ct)
    {
        var channelId = options.CurrentValue.AnnounceChannelId;
        if (channelId == 0 || orgEvent.Data is not TreasuryEntryDto entry)
        {
            return;
        }

        if (client.GetChannel(channelId) is not ITextChannel channel)
        {
            logger.LogWarning("Treasury announce channel {ChannelId} not found or not a text channel", channelId);
            return;
        }

        await channel.SendMessageAsync(embed: TreasuryEmbeds.Change(entry), allowedMentions: AllowedMentions.None,
            options: new RequestOptions { CancelToken = ct });
    }
}
