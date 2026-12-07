using System.Net;
using Discord;
using Discord.Net;
using Discord.WebSocket;
using Microsoft.Extensions.Options;
using OrgBot.Abstractions.Discord;
using OrgBot.Core.Configuration;

namespace OrgBot.Core.Discord;

/// <summary>
/// The org's server. If <c>Discord:GuildId</c> is set, that one. Otherwise the bot works it out: the server it has
/// been invited to, or, while it is in several (moving the org to a new server), the one it joined most recently.
/// </summary>
public sealed class OrgGuild(DiscordSocketClient client, IOptions<DiscordOptions> options) : IOrgGuild
{
    public ulong GuildId => Choose(options.Value.GuildId,
        client.Guilds.Select(g => new GuildSeat(g.Id, g.CurrentUser?.JoinedAt)));

    public SocketGuild? Guild => GuildId is var id and not 0 ? client.GetGuild(id) : null;

    /// <summary>True when the server is chosen automatically (no <c>Discord:GuildId</c>).</summary>
    public bool IsAutomatic => options.Value.GuildId == 0;

    /// <summary>A server the bot is in, and when it joined.</summary>
    public readonly record struct GuildSeat(ulong Id, DateTimeOffset? JoinedAt);

    /// <summary>
    /// Picks the org's server: the configured one; else the only server the bot is in; else the one it joined last
    /// (ties and unknown join times go to the higher id, which Discord hands out in time order). 0 while connecting.
    /// </summary>
    public static ulong Choose(ulong configured, IEnumerable<GuildSeat> servers) =>
        configured != 0
            ? configured
            : servers.OrderByDescending(s => s.JoinedAt ?? DateTimeOffset.MinValue).ThenByDescending(s => s.Id)
                .Select(s => s.Id).FirstOrDefault();

    public async Task<IGuildUser?> GetMemberAsync(ulong userId, CancellationToken cancellationToken = default)
    {
        var guildId = GuildId;
        if (guildId == 0)
        {
            return null;
        }

        if (client.GetGuild(guildId)?.GetUser(userId) is { } cached)
        {
            return cached;
        }

        if (client.LoginState != LoginState.LoggedIn)
        {
            return null;
        }

        try
        {
            return await client.Rest.GetGuildUserAsync(guildId, userId, new RequestOptions { CancelToken = cancellationToken });
        }
        catch (HttpException e) when (e.HttpCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }
}
