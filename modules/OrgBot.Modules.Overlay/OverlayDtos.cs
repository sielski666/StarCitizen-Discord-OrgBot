using Discord;

namespace OrgBot.Modules.Overlay;

// JSON shapes sent to the overlay app. Discord ids are strings so JavaScript doesn't round them.

public sealed record OverlayChannel(string Id, string Name, string? Category, int Position, bool CanSend, string? Topic,
    DateTimeOffset? LastActivity = null);

public sealed record OverlayMessage(
    string Id,
    string ChannelId,
    string AuthorId,
    string AuthorName,
    string AvatarUrl,
    string Content,
    DateTimeOffset Timestamp,
    bool IsBot,
    bool ViaOverlay,
    IReadOnlyList<string> Attachments,
    IReadOnlyList<OverlayEmbed> Embeds,
    IReadOnlyList<string>? MentionUserIds = null,
    IReadOnlyList<string>? MentionRoleIds = null,
    bool MentionsEveryone = false);

public sealed record OverlayEmbed(string? Title, string? Description, string? Color);

/// <param name="CanJoin">The member may connect to it.</param>
/// <param name="JoinUrl">Opens the channel in the member's Discord app (discord://).</param>
public sealed record OverlayVoiceChannel(string Id, string Name, IReadOnlyList<OverlayVoiceMember> Members,
    bool CanJoin = false, string? JoinUrl = null);

/// <summary>Result of Join: moved straight there, or open <c>Url</c> in Discord to connect.</summary>
public sealed record JoinVoiceResult(bool Moved, string Url, string? Note = null);

/// <summary>Result of Leave: disconnected (or weren't connected), or why not.</summary>
public sealed record LeaveVoiceResult(bool Left, string? Note = null);

public sealed record OverlayVoiceMember(string Id, string Name, string AvatarUrl, bool Muted, bool Deafened);

/// <summary>Someone to @mention: the overlay inserts <c>@Username</c>, which the bot turns into a real ping.</summary>
public sealed record OverlayMemberSuggestion(string Id, string Name, string Username, string AvatarUrl);

public sealed record SendMessageRequest(string Content);

/// <summary>Every WebSocket frame is <c>{ "type": "...", "data": ... }</c>.</summary>
public sealed record OverlayFrame(string Type, object? Data);

internal static class OverlayMapping
{
    public static string NameOf(IUser user) =>
        (user as IGuildUser)?.DisplayName ?? user.GlobalName ?? user.Username;

    /// <param name="sender">For an overlay message: the member who sent it (Discord only knows the webhook).</param>
    public static OverlayMessage ToDto(IMessage message, bool viaOverlay, ulong? sender = null) => new(
        message.Id.ToString(),
        message.Channel.Id.ToString(),
        (sender ?? message.Author.Id).ToString(),
        NameOf(message.Author),
        message.Author.GetDisplayAvatarUrl(size: 64),
        message.CleanContent.Replace("\u200b", ""), // Discord.Net puts zero-width spaces in @everyone/@here
        message.Timestamp,
        message.Author.IsBot && !viaOverlay,
        viaOverlay,
        message.Attachments.Select(a => a.Url).ToList(),
        message.Embeds.Select(e => new OverlayEmbed(e.Title, e.Description, e.Color is { } c ? c.ToString() : null)).ToList(),
        message.MentionedUserIds.Select(id => id.ToString()).ToList(),
        message.MentionedRoleIds.Select(id => id.ToString()).ToList(),
        message.MentionedEveryone); // true for @everyone and @here

    public static OverlayVoiceMember ToDto(IGuildUser user) => new(
        user.Id.ToString(),
        NameOf(user),
        user.GetDisplayAvatarUrl(size: 64),
        user.IsSelfMuted || user.IsMuted,
        user.IsSelfDeafened || user.IsDeafened);
}
