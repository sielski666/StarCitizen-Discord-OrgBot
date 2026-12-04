using System.Collections.ObjectModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OrgBot.Overlay.Client;

namespace OrgBot.Overlay.ViewModels;

public sealed partial class ChannelItem(Channel channel) : ObservableObject
{
    public Channel Channel { get; } = channel;

    public string Id => Channel.Id;

    public string Label => (Channel.Category is { Length: > 0 } c ? c.ToUpperInvariant() + " · " : "") + "#" + Channel.Name;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUnread))]
    private int _unread;

    public bool HasUnread => Unread > 0;
}

public sealed class MessageItem
{
    private static readonly IBrush[] Palette =
        new[] { "#2BD4FF", "#F2A93B", "#7CE08A", "#C792EA", "#FF7A85", "#6FB3FF", "#E6D36B" }.Select(c => (IBrush)Brush.Parse(c)).ToArray();

    public MessageItem(Message message, bool mentionsMe, bool continues)
    {
        Message = message;
        MentionsMe = mentionsMe;
        Continues = continues;
        var extras = message.Attachments.Count > 0 ? $"\n📎 {message.Attachments.Count} attachment(s)" : "";
        var embeds = string.Join("\n", message.Embeds.Select(e => "▌ " + string.Join(" — ", new[] { e.Title, e.Description }.Where(s => !string.IsNullOrWhiteSpace(s)))));
        Text = message.Content + (embeds.Length > 0 ? (message.Content.Length > 0 ? "\n" : "") + embeds : "") + extras;
    }

    public Message Message { get; }

    public string Author => Message.AuthorName + (Message.ViaOverlay ? " ◈" : "") + (Message.IsBot ? " [BOT]" : "");

    public string Time => Message.Timestamp.ToLocalTime().ToString("HH:mm");

    public string Text { get; }

    public bool MentionsMe { get; }

    /// <summary>Same author as the message above within a few minutes: hide the name line.</summary>
    public bool Continues { get; }

    public bool ShowHeader => !Continues;

    public IBrush AuthorBrush => Palette[(int)((ulong.TryParse(Message.AuthorId, out var id) ? id : 0) % (ulong)Palette.Length)];
}

public sealed class VoiceChannelItem(VoiceChannel channel, string? meId)
{
    public string Name => channel.Name;

    public string Count => channel.Members.Count == 0 ? "" : channel.Members.Count.ToString();

    public bool IsEmpty => channel.Members.Count == 0;

    public bool HasMe => channel.Members.Any(m => m.Id == meId);

    public IReadOnlyList<VoiceMemberItem> Members { get; } = channel.Members.Select(m => new VoiceMemberItem(m, m.Id == meId)).ToList();
}

public sealed class VoiceMemberItem(VoiceMember member, bool isMe)
{
    public string Name => member.Name + (isMe ? " (you)" : "");

    public string Status => member.Deafened ? "🔇 deafened" : member.Muted ? "🎙 muted" : "";

    public bool IsMe => isMe;
}

public sealed partial class JobItem : ObservableObject
{
    public JobItem(Job job, string? meId, int? myLevel, Func<JobItem, Task> join, Func<JobItem, Task> leave)
    {
        Job = job;
        IsMine = meId is not null && job.Crew.Contains(meId);
        TooLow = job.MinLevel > 0 && myLevel is { } level && level < job.MinLevel;
        JoinCommand = new AsyncRelayCommand(() => join(this), () => CanJoin);
        LeaveCommand = new AsyncRelayCommand(() => leave(this), () => IsMine && !Busy);
    }

    public Job Job { get; }

    public string Id => Job.Id;

    public string Kicker => (Job.IsEvent ? "EVENT" : "JOB") + $" #{Job.Id} · {AreaName(Job.Area).ToUpperInvariant()}";

    public string Title => Job.Title;

    public string? Description => Job.Description;

    public bool HasDescription => !string.IsNullOrWhiteSpace(Job.Description);

    public string Reward => Job.Reward > 0 ? $"{Job.Reward:N0} aUEC" : "No reward";

    public string Crew => Job.IsEvent ? $"{Job.Crew.Count} going" : $"Crew {Job.Crew.Count}/{Job.CrewSize}";

    public string? When => Job.StartsAt?.ToLocalTime().ToString("ddd d MMM · HH:mm");

    public bool HasWhen => Job.StartsAt is not null;

    public string? Requirement => Job.MinLevel > 0 ? $"Level {Job.MinLevel}+" : null;

    public bool HasRequirement => Job.MinLevel > 0;

    public bool IsMine { get; }

    public bool TooLow { get; }

    public bool CanJoin => !IsMine && !Job.IsFull && !TooLow && !Busy;

    public string JoinLabel => TooLow ? "Level too low" : Job.IsFull ? "Full" : Job.IsEvent ? "I'm going" : "Join crew";

    public string LeaveLabel => Job.IsEvent ? "Can't go" : "Leave crew";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(JoinCommand), nameof(LeaveCommand))]
    private bool _busy;

    [ObservableProperty]
    private string? _error;

    public IAsyncRelayCommand JoinCommand { get; }

    public IAsyncRelayCommand LeaveCommand { get; }

    public static string AreaName(string area) => area switch
    {
        "hauling" => "Hauling",
        "mining" => "Mining",
        "salvage" => "Salvage",
        "combat" => "Combat",
        "exploration" => "Exploration",
        _ => "General",
    };
}

public sealed class ToastItem(Toast toast)
{
    public Toast Toast { get; } = toast;

    public string Title => Toast.Title;

    public string Text => Toast.Text;

    public bool Important => Toast.Important;
}

public sealed class SummaryLine(string label, string value, string? note = null)
{
    public string Label => label;

    public string Value => value;

    public string? Note => note;

    public bool HasNote => !string.IsNullOrEmpty(note);
}

internal static class CollectionExtensions
{
    public static void ReplaceWith<T>(this ObservableCollection<T> collection, IEnumerable<T> items)
    {
        collection.Clear();
        foreach (var item in items)
        {
            collection.Add(item);
        }
    }
}
