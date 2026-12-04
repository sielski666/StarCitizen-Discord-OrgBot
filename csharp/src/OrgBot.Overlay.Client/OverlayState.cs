using System.Text.Json;

namespace OrgBot.Overlay.Client;

/// <summary>What changed after a frame, so the window only redraws what it must.</summary>
[Flags]
public enum Changed
{
    None = 0,
    Channels = 1,
    Messages = 2,
    Unread = 4,
    Voice = 8,
    Jobs = 16,
    Treasury = 32,
    Account = 64,
    Market = 128,
    /// <summary>The bot says channels or permissions changed: fetch the channel and voice lists again.</summary>
    ChannelList = 512,
    /// <summary>Something happened the window can't apply by itself (e.g. IOUs paid): fetch the member's details again.</summary>
    NeedsRefresh = 256,
}

/// <summary>A pop-up for the member. <see cref="Important"/> ones (mentions, level-ups) also play a sound.</summary>
public sealed record Toast(string Title, string Text, bool Important = false, string? ChannelId = null);

public sealed record FrameResult(Changed Changed, Toast? Toast = null)
{
    public static readonly FrameResult Nothing = new(Changed.None);
}

/// <summary>
/// Everything the overlay shows, kept up to date by the live feed. Not thread-safe: the window applies frames on its UI thread.
/// </summary>
public sealed class OverlayState
{
    public const int MessagesKept = 200;

    private readonly Dictionary<string, List<Message>> _messages = [];
    private readonly Dictionary<string, int> _unread = [];
    private readonly Dictionary<string, Job> _jobs = [];
    private List<VoiceChannel> _voice = [];
    private List<Channel> _channels = [];

    public Me? Me { get; set; }

    public IReadOnlyList<Addon> Addons { get; set; } = [];

    public IReadOnlyList<Channel> Channels => _channels;

    public IReadOnlyList<VoiceChannel> Voice => _voice;

    public IEnumerable<Job> OpenJobs => _jobs.Values.Where(j => j.Status == "open").OrderBy(j => j.StartsAt ?? j.CreatedAt);

    public TreasuryStatus? Treasury { get; set; }

    public Account? Account { get; set; }

    public IReadOnlyList<Bond> Bonds { get; set; } = [];

    public Market? Market { get; set; }

    public Holding? Holding { get; set; }

    /// <summary>The channel on screen; it never counts as unread.</summary>
    public string? SelectedChannelId { get; private set; }

    /// <summary>Channel ids that pop up on any message, not just mentions.</summary>
    public HashSet<string> LoudChannels { get; } = [];

    public bool IsOn(string addonId) => Addons.Any(a => a.Id == addonId && a.Active);

    public IReadOnlyList<Message> MessagesIn(string channelId) => _messages.TryGetValue(channelId, out var list) ? list : [];

    public int UnreadIn(string channelId) => _unread.GetValueOrDefault(channelId);

    public int TotalUnread => _unread.Values.Sum();

    public bool HasHistory(string channelId) => _messages.ContainsKey(channelId);

    public void SetChannels(IEnumerable<Channel> channels) =>
        _channels = channels.OrderBy(c => c.Category ?? "").ThenBy(c => c.Position).ToList();

    public void SetVoice(IEnumerable<VoiceChannel> voice) => _voice = voice.ToList();

    public void SetJobs(IEnumerable<Job> jobs)
    {
        _jobs.Clear();
        foreach (var job in jobs)
        {
            _jobs[job.Id] = job;
        }
    }

    public void Select(string? channelId)
    {
        SelectedChannelId = channelId;
        if (channelId is not null)
        {
            _unread.Remove(channelId);
        }
    }

    /// <summary>Puts loaded history in front of what's already there (for "load older" too).</summary>
    public void AddHistory(string channelId, IEnumerable<Message> older)
    {
        var list = _messages.TryGetValue(channelId, out var existing) ? existing : _messages[channelId] = [];
        var known = list.Select(m => m.Id).ToHashSet();
        list.InsertRange(0, older.Where(m => !known.Contains(m.Id)).OrderBy(m => m.Timestamp));
    }

    public FrameResult Apply(Frame frame)
    {
        try
        {
            return frame.Type switch
            {
                "hello" => Hello(frame.Data),
                "message.created" => Created(Read<Message>(frame.Data)),
                "message.updated" => Updated(Read<Message>(frame.Data)),
                "message.deleted" => Deleted(frame.Data.GetProperty("id").GetString()!, frame.Data.GetProperty("channelId").GetString()!),
                "voice.updated" => VoiceMoved(frame.Data),
                "org.event" => OrgEvent(frame.Data),
                "channels.changed" => new FrameResult(Changed.ChannelList),
                _ => FrameResult.Nothing,
            };
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return FrameResult.Nothing; // a frame from a newer bot that this overlay doesn't understand
        }
    }

    /// <summary>True if the message pings this member: @their name, @everyone or @here.</summary>
    public bool Mentions(Message message)
    {
        if (Me is null || message.AuthorId == Me.Id)
        {
            return false;
        }

        var text = message.Content;
        return text.Contains("@everyone", StringComparison.OrdinalIgnoreCase) ||
               text.Contains("@here", StringComparison.OrdinalIgnoreCase) ||
               (!string.IsNullOrEmpty(Me.Name) && text.Contains("@" + Me.Name, StringComparison.OrdinalIgnoreCase)) ||
               text.Contains($"<@{Me.Id}>", StringComparison.Ordinal);
    }

    private FrameResult Hello(JsonElement data)
    {
        Me = new Me(data.GetProperty("userId").GetString()!, data.TryGetProperty("name", out var name) ? name.GetString() : Me?.Name);
        return FrameResult.Nothing;
    }

    private FrameResult Created(Message message)
    {
        if (_messages.TryGetValue(message.ChannelId, out var list))
        {
            if (list.Any(m => m.Id == message.Id))
            {
                return FrameResult.Nothing;
            }

            list.Add(message);
            if (list.Count > MessagesKept)
            {
                list.RemoveRange(0, list.Count - MessagesKept);
            }
        }

        var changed = Changed.Messages;
        if (message.ChannelId != SelectedChannelId && message.AuthorId != Me?.Id)
        {
            _unread[message.ChannelId] = UnreadIn(message.ChannelId) + 1;
            changed |= Changed.Unread;
        }

        var channel = _channels.FirstOrDefault(c => c.Id == message.ChannelId)?.Name ?? "a channel";
        Toast? toast = null;
        if (Mentions(message))
        {
            toast = new Toast($"{message.AuthorName} in #{channel}", Snip(message.Content), Important: true, message.ChannelId);
        }
        else if (LoudChannels.Contains(message.ChannelId) && message.ChannelId != SelectedChannelId && message.AuthorId != Me?.Id)
        {
            toast = new Toast($"{message.AuthorName} in #{channel}", Snip(message.Content), ChannelId: message.ChannelId);
        }

        return new FrameResult(changed, toast);
    }

    private FrameResult Updated(Message message)
    {
        if (!_messages.TryGetValue(message.ChannelId, out var list) || list.FindIndex(m => m.Id == message.Id) is var i && i < 0)
        {
            return FrameResult.Nothing;
        }

        list[i] = message;
        return new FrameResult(Changed.Messages);
    }

    private FrameResult Deleted(string id, string channelId) =>
        _messages.TryGetValue(channelId, out var list) && list.RemoveAll(m => m.Id == id) > 0
            ? new FrameResult(Changed.Messages)
            : FrameResult.Nothing;

    private FrameResult VoiceMoved(JsonElement data)
    {
        var member = Read<VoiceMember>(data.GetProperty("member"));
        var to = data.TryGetProperty("toChannelId", out var t) ? t.GetString() : null;
        var wasWith = Me is not null && _voice.Any(c => c.Id == to && c.Members.Any(m => m.Id == Me.Id));
        _voice = _voice.Select(c =>
        {
            var members = c.Members.Where(m => m.Id != member.Id).ToList();
            if (c.Id == to)
            {
                members.Add(member);
            }

            return c with { Members = members };
        }).ToList();

        var joinedMe = wasWith && member.Id != Me?.Id && data.TryGetProperty("fromChannelId", out var f) && f.GetString() != to;
        var channel = _voice.FirstOrDefault(c => c.Id == to)?.Name;
        return new FrameResult(Changed.Voice, joinedMe ? new Toast("Voice", $"{member.Name} joined {channel}") : null);
    }

    private FrameResult OrgEvent(JsonElement data)
    {
        var type = data.GetProperty("type").GetString();
        var payload = data.TryGetProperty("data", out var d) ? d : default;
        switch (type)
        {
            case "job.posted":
            case "job.crew_joined":
            case "job.crew_left":
            case "job.completed":
            case "job.paid":
            case "job.cancelled":
            {
                var job = Read<Job>(payload.GetProperty("job"));
                _jobs[job.Id] = job;
                Toast? toast = type switch
                {
                    "job.posted" => new Toast(job.IsEvent ? "New event" : "New job",
                        $"{job.Title}" + (job.Reward > 0 ? $" · {job.Reward:N0} aUEC" : "")),
                    "job.paid" when Me is not null && job.Crew.Contains(Me.Id) => new Toast("Paid", $"{job.Title} has been paid out.", Important: true),
                    _ => null,
                };
                return new FrameResult(Changed.Jobs | (type == "job.paid" ? Changed.NeedsRefresh : 0), toast);
            }

            case "treasury.updated":
                Treasury = new TreasuryStatus(payload.GetProperty("balanceAfter").GetInt64(),
                    payload.TryGetProperty("actor", out var actor) ? actor.GetString() : null,
                    payload.TryGetProperty("createdAt", out var at) ? at.GetDateTimeOffset() : DateTimeOffset.UtcNow);
                return new FrameResult(Changed.Treasury);

            case "account.changed":
                Account = Read<Account>(payload);
                return new FrameResult(Changed.Account);

            case "account.level_up":
                var level = payload.GetProperty("toLevel").GetInt32();
                return new FrameResult(Changed.NeedsRefresh, new Toast("Level up!", $"You reached level {level}.", Important: true));

            case "bonds.issued":
                return new FrameResult(Changed.NeedsRefresh, new Toast("IOU", "The treasury was short, so part of your pay is an IOU. Cash it in from IOUs later."));

            case "bonds.redeemed":
                return new FrameResult(Changed.NeedsRefresh, new Toast("IOU paid", "One or more of your IOUs has been paid.", Important: true));

            case "stocks.market":
                var price = payload.GetProperty("price").GetInt64();
                Market = Market is null
                    ? new Market(price, payload.GetProperty("dayOpen").GetInt64(), payload.GetProperty("changeTodayBps").GetInt32(), 0, 0)
                    : Market with { Price = price, DayOpen = payload.GetProperty("dayOpen").GetInt64(), ChangeTodayBps = payload.GetProperty("changeTodayBps").GetInt32() };
                return new FrameResult(Changed.Market);

            case "stocks.cashout":
                var status = payload.GetProperty("status").GetString();
                return new FrameResult(Changed.NeedsRefresh, status switch
                {
                    "approved" => new Toast("Cash-out approved", $"Cash-out #{payload.GetProperty("id").GetString()} was approved."),
                    "paid" => new Toast("Cash-out paid", $"{payload.GetProperty("payout").GetInt64():N0} aUEC is on its way.", Important: true),
                    "rejected" => new Toast("Cash-out turned down", "Your stocks are unlocked. See Discord for the reason.", Important: true),
                    _ => null,
                });

            case "addon.enabled":
            case "addon.disabled":
                return new FrameResult(Changed.NeedsRefresh);

            default:
                return FrameResult.Nothing;
        }
    }

    private static T Read<T>(JsonElement element) => element.Deserialize<T>(OrgApi.Json) ?? throw new JsonException("empty");

    private static string Snip(string text) => text.Length <= 140 ? text : text[..139] + "…";
}
