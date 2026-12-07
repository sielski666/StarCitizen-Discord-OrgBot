using Discord;
using Discord.WebSocket;
using Microsoft.Extensions.Logging;
using OrgBot.Abstractions.Events;

namespace OrgBot.Modules.Treasury;

/// <summary>Posts every treasury change to the configured channel.</summary>
public sealed class TreasuryAnnouncer(
    DiscordSocketClient client, IOrgEventBus events, TreasuryAccess access, ILogger<TreasuryAnnouncer> logger)
{
    public IDisposable Start() => events.Subscribe(OnUpdatedAsync, "treasury.updated");

    private async Task OnUpdatedAsync(OrgEvent orgEvent, CancellationToken ct)
    {
        if (orgEvent.Data is not TreasuryEntryDto entry || await access.GetAnnounceChannelAsync(ct) is not (> 0 and var channelId))
        {
            return;
        }

        if (client.GetChannel(channelId) is not ITextChannel channel)
        {
            logger.LogWarning("Treasury announce channel {ChannelId} not found or not a text channel", channelId);
            return;
        }

        await channel.SendMessageAsync(embed: TreasuryViews.Change(entry), allowedMentions: AllowedMentions.None,
            options: new RequestOptions { CancelToken = ct });
    }
}
