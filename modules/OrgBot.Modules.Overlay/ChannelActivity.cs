using System.Collections.Concurrent;
using Discord;
using Discord.WebSocket;

namespace OrgBot.Modules.Overlay;

/// <summary>
/// When each channel last had a message, so the overlay can list channels by recent activity. Kept up to date from
/// the live feed; a channel the bot hasn't seen a message in since it started is looked up once (its newest message).
/// </summary>
public sealed class ChannelActivity
{
    private readonly ConcurrentDictionary<ulong, DateTimeOffset?> _last = new();
    private readonly SemaphoreSlim _lookups = new(4, 4);

    /// <summary>A message arrived (from the live feed).</summary>
    public void Note(ulong channelId, DateTimeOffset at) =>
        _last.AddOrUpdate(channelId, at, (_, old) => old is { } o && o > at ? o : at);

    /// <summary>What's known so far, without looking anything up.</summary>
    public DateTimeOffset? Known(ulong channelId) => _last.TryGetValue(channelId, out var at) ? at : null;

    /// <summary>When the channel last had a message, or null if it never has (or it can't be read).</summary>
    public async Task<DateTimeOffset?> LastAsync(SocketTextChannel channel, CancellationToken ct)
    {
        if (_last.TryGetValue(channel.Id, out var known))
        {
            return known;
        }

        await _lookups.WaitAsync(ct);
        try
        {
            if (_last.TryGetValue(channel.Id, out known))
            {
                return known;
            }

            DateTimeOffset? at = null;
            try
            {
                var newest = await channel.GetMessagesAsync(1, options: new RequestOptions { CancelToken = ct }).FlattenAsync();
                at = newest.FirstOrDefault()?.Timestamp;
            }
            catch (Discord.Net.HttpException)
            {
                // The bot can't read its history: leave it without a time.
            }

            return _last.GetOrAdd(channel.Id, at);
        }
        finally
        {
            _lookups.Release();
        }
    }
}
