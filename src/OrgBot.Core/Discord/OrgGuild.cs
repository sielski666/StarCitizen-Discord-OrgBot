using System.Net;
using Discord;
using Discord.Net;
using Discord.WebSocket;
using Microsoft.Extensions.Options;
using OrgBot.Abstractions.Discord;
using OrgBot.Core.Configuration;

namespace OrgBot.Core.Discord;

public sealed class OrgGuild(DiscordSocketClient client, IOptions<DiscordOptions> options) : IOrgGuild
{
    public ulong GuildId => options.Value.GuildId;

    public SocketGuild? Guild => GuildId == 0 ? null : client.GetGuild(GuildId);

    public async Task<IGuildUser?> GetMemberAsync(ulong userId, CancellationToken cancellationToken = default)
    {
        if (GuildId == 0)
        {
            return null;
        }

        if (Guild?.GetUser(userId) is { } cached)
        {
            return cached;
        }

        if (client.LoginState != LoginState.LoggedIn)
        {
            return null;
        }

        try
        {
            return await client.Rest.GetGuildUserAsync(GuildId, userId, new RequestOptions { CancelToken = cancellationToken });
        }
        catch (HttpException e) when (e.HttpCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }
}
