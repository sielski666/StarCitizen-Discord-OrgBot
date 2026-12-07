using Discord;
using Discord.WebSocket;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using OrgBot.Abstractions.Discord;
using OrgBot.Abstractions.Modules;
using OrgBot.Abstractions.Security;

namespace OrgBot.Modules.Overlay;

/// <summary>
/// Backend for the in-game overlay app. Members sign in through the core's <c>/auth/login</c>, then:
/// <code>
/// GET  /overlay/api/channels                     channels they can read
/// GET  /overlay/api/channels/{id}/messages       recent history (?before=messageId for older)
/// POST /overlay/api/channels/{id}/messages       { "content": "..." }  posted under their name via webhook
/// GET  /overlay/api/channels/{id}/members?q=   who you can @mention there (for the @ popup)
/// GET  /overlay/api/voice                        voice channels and who is in them
/// POST /overlay/api/voice/{id}/join              moves them there if they're already in voice, else gives the discord:// link
/// POST /overlay/api/voice/leave                  disconnects them from voice
/// GET  /overlay/ws?access_token=...              live updates (WebSocket)
/// </code>
/// Who is <em>speaking</em> isn't visible to bots; the overlay app reads that from the member's own Discord client (local RPC).
/// </summary>
public sealed class OverlayModule : IWebModule
{
    public ModuleInfo Info { get; } = new("overlay", "Overlay Bridge", "1.0.0",
        "Feeds the in-game overlay: channels, live chat, voice roster and org events.");

    public void ConfigureServices(IServiceCollection services, ModuleContext context)
    {
        services.Configure<OverlayOptions>(context.Configuration);
        services.AddSingleton<ChannelAccess>();
        services.AddSingleton<ChannelActivity>();
        services.AddSingleton<OverlayWebhooks>();
        services.AddSingleton<OverlayHub>();
        services.AddSingleton<OrgBot.Abstractions.Ui.IAddonHealth, OverlayHealth>();
    }

    public Task StartAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        services.GetRequiredService<OverlayHub>().Attach();
        return Task.CompletedTask;
    }

    public Task StopAsync(IServiceProvider services, CancellationToken cancellationToken) =>
        services.GetRequiredService<OverlayHub>().DetachAsync();

    /// <summary>Opens the channel in the Discord app; for a voice channel that's where you click to connect.</summary>
    public static string JoinUrl(ulong guildId, ulong channelId) => $"discord://-/channels/{guildId}/{channelId}";

    private const string NoMoveMembers = "The bot can't move people between voice channels yet: an admin needs to give it Move Members.";

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        var api = endpoints.MapGroup("/overlay/api").RequireAuthorization(OrgPolicies.Member).WithTags("overlay");

        api.MapGet("/channels", async (HttpContext http, ChannelAccess access, ChannelActivity activity, CancellationToken ct) =>
        {
            var visible = await access.VisibleChannelsAsync(http.User.GetDiscordUserId(), ct);
            var last = await Task.WhenAll(visible.Select(x => activity.LastAsync(x.Channel, ct)));
            return visible.Select((x, i) => new OverlayChannel(x.Channel.Id.ToString(), x.Channel.Name, x.Channel.Category?.Name,
                x.Channel.Position, x.CanSend, x.Channel.Topic, last[i]));
        });

        api.MapGet("/channels/{channelId}/messages", async (
            ulong channelId, ulong? before, HttpContext http, ChannelAccess access, OverlayWebhooks webhooks,
            IOptionsMonitor<OverlayOptions> options, CancellationToken ct) =>
        {
            if (await access.GetReadableAsync(http.User.GetDiscordUserId(), channelId, ct) is not { } target)
            {
                return Results.NotFound();
            }

            await webhooks.DiscoverAsync(target.Channel);
            var limit = Math.Clamp(options.CurrentValue.HistoryLimit, 1, 100);
            var request = new RequestOptions { CancelToken = ct };
            var pages = before is { } beforeId
                ? ((IMessageChannel)target.Channel).GetMessagesAsync(beforeId, Direction.Before, limit, options: request)
                : ((IMessageChannel)target.Channel).GetMessagesAsync(limit, options: request);
            var messages = await pages.FlattenAsync();
            return Results.Ok(messages
                .OrderBy(m => m.Timestamp)
                .Select(m => OverlayMapping.ToDto(m, webhooks.IsOverlayWebhook(m.Author), webhooks.SenderOf(m))));
        });

        api.MapGet("/channels/{channelId}/members", async (ulong channelId, string? q, HttpContext http, ChannelAccess access, CancellationToken ct) =>
        {
            if (await access.GetReadableAsync(http.User.GetDiscordUserId(), channelId, ct) is not { } target)
            {
                return Results.NotFound();
            }

            // Only people who can see the channel: pinging anyone else does nothing in Discord either.
            var candidates = target.Channel.Guild.Users.Where(u => !u.IsBot && u.Id != target.Member.Id && ChannelAccess.CanRead(u, target.Channel));
            return Results.Ok(Mentions.Suggest(candidates, q, OverlayMapping.NameOf, u => u.Username)
                .Select(u => new OverlayMemberSuggestion(u.Id.ToString(), OverlayMapping.NameOf(u), u.Username, u.GetDisplayAvatarUrl(size: 64))));
        });

        api.MapPost("/channels/{channelId}/messages", async (
            ulong channelId, SendMessageRequest body, HttpContext http, ChannelAccess access, OverlayWebhooks webhooks,
            CancellationToken ct) =>
        {
            var content = body.Content?.Trim() ?? "";
            if (content.Length is 0 or > DiscordConfig.MaxMessageSize)
            {
                return Results.BadRequest($"Message must be 1 to {DiscordConfig.MaxMessageSize} characters.");
            }

            if (await access.GetReadableAsync(http.User.GetDiscordUserId(), channelId, ct) is not { } target)
            {
                return Results.NotFound();
            }

            if (!ChannelAccess.CanSend(target.Member, target.Channel))
            {
                return Results.Forbid();
            }

            var messageId = await webhooks.SendAsync(target.Channel, target.Member, content);
            return Results.Ok(new { id = messageId.ToString() });
        });

        api.MapGet("/voice", async (HttpContext http, IOrgGuild orgGuild, CancellationToken ct) =>
        {
            if (orgGuild.Guild is not { } guild || await orgGuild.GetMemberAsync(http.User.GetDiscordUserId(), ct) is not { } member)
            {
                return Results.Ok(Array.Empty<OverlayVoiceChannel>());
            }

            return Results.Ok(guild.VoiceChannels
                .Where(c => member.GetPermissions(c).ViewChannel)
                .OrderBy(c => c.Category?.Position ?? -1).ThenBy(c => c.Position)
                .Select(c => new OverlayVoiceChannel(c.Id.ToString(), c.Name,
                    c.ConnectedUsers.Select(OverlayMapping.ToDto).ToList(),
                    member.GetPermissions(c).Connect, JoinUrl(guild.Id, c.Id))));
        });

        api.MapPost("/voice/{channelId}/join", async (ulong channelId, HttpContext http, IOrgGuild orgGuild, CancellationToken ct) =>
        {
            if (orgGuild.Guild is not { } guild || guild.GetVoiceChannel(channelId) is not { } channel ||
                await orgGuild.GetMemberAsync(http.User.GetDiscordUserId(), ct) is not { } member ||
                !member.GetPermissions(channel).ViewChannel)
            {
                return Results.NotFound();
            }

            if (!member.GetPermissions(channel).Connect)
            {
                return Results.Forbid();
            }

            var url = JoinUrl(guild.Id, channel.Id);
            if (guild.GetUser(member.Id)?.VoiceChannel is not { } current)
            {
                return Results.Ok(new JoinVoiceResult(false, url)); // not in voice: Discord itself has to connect them
            }

            if (current.Id == channel.Id)
            {
                return Results.Ok(new JoinVoiceResult(true, url, "You're already there."));
            }

            try
            {
                await member.ModifyAsync(m => m.ChannelId = channel.Id, new RequestOptions { CancelToken = ct });
                return Results.Ok(new JoinVoiceResult(true, url));
            }
            catch (Discord.Net.HttpException)
            {
                // The bot lacks Move Members: fall back to opening the channel in Discord.
                return Results.Ok(new JoinVoiceResult(false, url, NoMoveMembers + " Discord was opened instead: click Join there."));
            }
        });

        api.MapPost("/voice/leave", async (HttpContext http, IOrgGuild orgGuild, CancellationToken ct) =>
        {
            if (orgGuild.Guild is not { } guild || await orgGuild.GetMemberAsync(http.User.GetDiscordUserId(), ct) is not { } member)
            {
                return Results.NotFound();
            }

            if (guild.GetUser(member.Id)?.VoiceChannel is null)
            {
                return Results.Ok(new LeaveVoiceResult(true, "You're not in a voice channel."));
            }

            try
            {
                await member.ModifyAsync(m => m.Channel = new Optional<IVoiceChannel>(null), new RequestOptions { CancelToken = ct });
                return Results.Ok(new LeaveVoiceResult(true));
            }
            catch (Discord.Net.HttpException)
            {
                return Results.Ok(new LeaveVoiceResult(false, NoMoveMembers + " Leave from Discord instead."));
            }
        });

        endpoints.MapGet("/overlay/ws", async (HttpContext http, OverlayHub hub) =>
        {
            if (!http.WebSockets.IsWebSocketRequest)
            {
                return Results.BadRequest("Connect with a WebSocket.");
            }

            using var socket = await http.WebSockets.AcceptWebSocketAsync();
            await hub.RunAsync(socket, http.User.GetDiscordUserId(),
                http.User.FindFirst(OrgClaims.DisplayName)?.Value ?? "member", http.RequestAborted);
            return Results.Empty;
        }).RequireAuthorization(OrgPolicies.Member);
    }
}

/// <summary>Checks the bot can post overlay messages under members' names.</summary>
public sealed class OverlayHealth(IOptionsMonitor<OverlayOptions> options) : OrgBot.Abstractions.Ui.IAddonHealth
{
    public string AddonId => "overlay";

    public async Task<IReadOnlyList<OrgBot.Abstractions.Ui.HealthItem>> CheckAsync(IGuild guild, CancellationToken cancellationToken)
    {
        var me = await guild.GetCurrentUserAsync();
        var channels = options.CurrentValue.ChannelIds;
        return
        [
            me.GuildPermissions.ManageWebhooks
                ? new("webhooks", "Replies from the overlay", true, "The bot can post members' replies under their own names.")
                : new("webhooks", "Replies from the overlay", false, "Give the bot **Manage Webhooks** so members can reply from the overlay."),
            me.GuildPermissions.MoveMembers
                ? new("voice", "Join and leave voice from the overlay", true, "The bot can move members between voice channels and disconnect them.")
                : new("voice", "Join and leave voice from the overlay", false, "Give the bot **Move Members** so JOIN and LEAVE work (without it, JOIN only opens Discord)."),
            new("channels", "Channels shown", true, channels.Count == 0
                ? "Every text channel each member can see (limit it with `Modules:Settings:overlay:ChannelIds`)."
                : $"{channels.Count} chosen channel(s), filtered by each member's Discord permissions."),
        ];
    }
}
