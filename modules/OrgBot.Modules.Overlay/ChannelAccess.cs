using Discord;
using Discord.WebSocket;
using Microsoft.Extensions.Options;
using OrgBot.Abstractions.Discord;

namespace OrgBot.Modules.Overlay;

/// <summary>
/// Decides what a member may see and do in the overlay. It mirrors Discord's own permissions,
/// so the overlay never shows someone a channel they couldn't open in Discord.
/// </summary>
public sealed class ChannelAccess(IOrgGuild orgGuild, IOptionsMonitor<OverlayOptions> options)
{
    public bool IsListed(ulong channelId)
    {
        var allow = options.CurrentValue.ChannelIds;
        return allow.Count == 0 || allow.Contains(channelId);
    }

    /// <summary>Plain text and announcement channels (not threads, not text-in-voice).</summary>
    public static bool IsChatChannel(SocketGuildChannel channel) =>
        channel is SocketTextChannel and not SocketThreadChannel and not SocketVoiceChannel;

    public static bool CanRead(IGuildUser member, IGuildChannel channel)
    {
        var perms = member.GetPermissions(channel);
        return perms.ViewChannel && perms.ReadMessageHistory;
    }

    public static bool CanSend(IGuildUser member, IGuildChannel channel)
    {
        var perms = member.GetPermissions(channel);
        return perms.ViewChannel && perms.SendMessages;
    }

    public async Task<IReadOnlyList<(SocketTextChannel Channel, bool CanSend)>> VisibleChannelsAsync(ulong userId, CancellationToken ct)
    {
        if (orgGuild.Guild is not { } guild || await orgGuild.GetMemberAsync(userId, ct) is not { } member)
        {
            return [];
        }

        return guild.TextChannels
            .Where(c => IsChatChannel(c) && IsListed(c.Id) && CanRead(member, c))
            .OrderBy(c => c.Category?.Position ?? -1).ThenBy(c => c.Position)
            .Select(c => (c, CanSend(member, c)))
            .ToList();
    }

    /// <summary>The channel, if the member may read it through the overlay.</summary>
    public async Task<(SocketTextChannel Channel, IGuildUser Member)?> GetReadableAsync(ulong userId, ulong channelId, CancellationToken ct)
    {
        if (orgGuild.Guild?.GetTextChannel(channelId) is not { } channel || !IsChatChannel(channel) || !IsListed(channelId))
        {
            return null;
        }

        var member = await orgGuild.GetMemberAsync(userId, ct);
        return member is not null && CanRead(member, channel) ? (channel, member) : null;
    }

    /// <summary>Fast, cache-only check used for live pushes.</summary>
    public bool CanReadCached(ulong userId, SocketGuildChannel channel) =>
        IsChatChannel(channel) && IsListed(channel.Id) && channel.Guild.GetUser(userId) is { } member && CanRead(member, channel);

    public bool CanSeeVoiceCached(ulong userId, SocketGuildChannel channel) =>
        channel.Guild.GetUser(userId) is { } member && member.GetPermissions(channel).ViewChannel;
}
