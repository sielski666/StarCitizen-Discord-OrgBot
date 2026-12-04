namespace OrgBot.Overlay.Client;

// The bot's JSON, as the overlay reads it. Discord ids arrive as strings.

public sealed record Me(string Id, string? Name);

public sealed record Addon(string Id, string Name, string Version, string Description, bool Active);

public sealed record Channel(string Id, string Name, string? Category, int Position, bool CanSend, string? Topic);

public sealed record Embed(string? Title, string? Description, string? Color);

public sealed record Message(
    string Id, string ChannelId, string AuthorId, string AuthorName, string AvatarUrl, string Content,
    DateTimeOffset Timestamp, bool IsBot, bool ViaOverlay, IReadOnlyList<string> Attachments, IReadOnlyList<Embed> Embeds);

public sealed record VoiceMember(string Id, string Name, string AvatarUrl, bool Muted, bool Deafened);

public sealed record VoiceChannel(string Id, string Name, IReadOnlyList<VoiceMember> Members);

public sealed record Job(
    string Id, string Title, string? Description, long Reward, int CrewSize, string PostedBy, string Status,
    DateTimeOffset CreatedAt, IReadOnlyList<string> Crew, string Kind, string Area, int MinLevel, DateTimeOffset? StartsAt)
{
    public bool IsEvent => Kind == "event";

    public bool IsFull => CrewSize > 0 && Crew.Count >= CrewSize;
}

public sealed record TreasuryStatus(long Balance, string? UpdatedBy, DateTimeOffset? UpdatedAt);

public sealed record Account(string UserId, long Credits, long Reputation, int Level, string Tier, long ReputationToNextLevel);

public sealed record Bond(string Id, string UserId, long Amount, string Description, string Status, DateTimeOffset CreatedAt);

public sealed record Market(long Price, long DayOpen, int ChangeTodayBps, int ChangeWeekBps, long TotalShares);

public sealed record Holding(long Shares, long Locked, long Available);
