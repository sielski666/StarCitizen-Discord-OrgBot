using Discord;
using Discord.WebSocket;

namespace OrgBot.Abstractions.Discord;

/// <summary>
/// Access to the org's Discord server: the one set in <c>Discord:GuildId</c>, or if that is empty the server the bot
/// was invited to (the newest one while it is in several). 0 / null while the bot is still connecting.
/// </summary>
public interface IOrgGuild
{
    ulong GuildId { get; }

    /// <summary>The cached guild, or null while the bot is still connecting.</summary>
    SocketGuild? Guild { get; }

    /// <summary>Looks a member up in the cache, falling back to the Discord API. Null if they are not in the server.</summary>
    Task<IGuildUser?> GetMemberAsync(ulong userId, CancellationToken cancellationToken = default);
}
