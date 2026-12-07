using System.Collections.Concurrent;

namespace OrgBot.Modules.Overlay;

/// <summary>
/// Remembers which member sent each overlay message. Discord shows them as posted by the webhook, so without this the
/// overlay would think your own overlay messages came from someone else (and notify you about them), and treat them
/// differently from the same text typed in Discord.
/// </summary>
public sealed class SenderLog
{
    /// <summary>Messages remembered by id; older ones are forgotten (they just show as the webhook's).</summary>
    public const int Kept = 5000;

    private readonly ConcurrentDictionary<ulong, ulong> _byMessage = new();
    private readonly ConcurrentQueue<ulong> _order = new();
    private readonly ConcurrentDictionary<(ulong Channel, string Content), ulong> _inFlight = new();

    /// <summary>Before sending: Discord's live event can arrive before the send itself returns the message id.</summary>
    public void Expect(ulong channelId, string content, ulong memberId) => _inFlight[(channelId, content)] = memberId;

    public void Sent(ulong channelId, string content, ulong messageId, ulong memberId)
    {
        _inFlight.TryRemove((channelId, content), out _);
        if (_byMessage.TryAdd(messageId, memberId))
        {
            _order.Enqueue(messageId);
            while (_order.Count > Kept && _order.TryDequeue(out var old))
            {
                _byMessage.TryRemove(old, out _);
            }
        }
    }

    public void Failed(ulong channelId, string content) => _inFlight.TryRemove((channelId, content), out _);

    public ulong? SenderOf(ulong messageId, ulong channelId, string content) =>
        _byMessage.TryGetValue(messageId, out var member) ? member
        : _inFlight.TryGetValue((channelId, content), out member) ? member
        : null;
}
