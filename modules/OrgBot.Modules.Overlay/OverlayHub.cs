using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using Discord;
using Discord.WebSocket;
using Microsoft.Extensions.Logging;
using OrgBot.Abstractions.Events;

namespace OrgBot.Modules.Overlay;

/// <summary>
/// Keeps every connected overlay up to date over a WebSocket. Pushes:
/// <list type="bullet">
/// <item><c>message.created</c>, <c>message.updated</c>, <c>message.deleted</c>: chat in channels that member can read</item>
/// <item><c>voice.updated</c>: someone joined, left or muted in a voice channel that member can see</item>
/// <item><c>channels.changed</c>: a channel or role changed, so the member's channel list may have too (the app fetches it again)</item>
/// <item><c>org.event</c>: anything other modules publish on the event bus (jobs, events, treasury...)</item>
/// </list>
/// </summary>
public sealed class OverlayHub(
    DiscordSocketClient client,
    IOrgEventBus events,
    OrgBot.Abstractions.Discord.IOrgGuild orgGuild,
    ChannelAccess access,
    OverlayWebhooks webhooks,
    ChannelActivity activity,
    ILogger<OverlayHub> logger)
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly ConcurrentDictionary<Guid, Connection> _connections = new();
    private IDisposable? _eventSubscription;
    private int _channelsChangePending;

    /// <summary>How long to gather channel changes before telling overlays (reordering channels fires one event per channel).</summary>
    public static TimeSpan ChannelChangeDelay { get; set; } = TimeSpan.FromSeconds(1);

    public int ConnectionCount => _connections.Count;

    public void Attach()
    {
        client.MessageReceived += OnMessageReceived;
        client.MessageUpdated += OnMessageUpdated;
        client.MessageDeleted += OnMessageDeleted;
        client.UserVoiceStateUpdated += OnVoiceStateUpdated;
        client.ChannelCreated += OnChannelChanged;
        client.ChannelDestroyed += OnChannelChanged;
        client.ChannelUpdated += OnChannelUpdated;
        client.RoleUpdated += OnRoleUpdated;
        client.RoleDeleted += OnRoleChanged;
        client.GuildMemberUpdated += OnMemberUpdated;
        _eventSubscription = events.Subscribe(OnOrgEventAsync);
    }

    public async Task DetachAsync()
    {
        client.MessageReceived -= OnMessageReceived;
        client.MessageUpdated -= OnMessageUpdated;
        client.MessageDeleted -= OnMessageDeleted;
        client.UserVoiceStateUpdated -= OnVoiceStateUpdated;
        client.ChannelCreated -= OnChannelChanged;
        client.ChannelDestroyed -= OnChannelChanged;
        client.ChannelUpdated -= OnChannelUpdated;
        client.RoleUpdated -= OnRoleUpdated;
        client.RoleDeleted -= OnRoleChanged;
        client.GuildMemberUpdated -= OnMemberUpdated;
        _eventSubscription?.Dispose();

        foreach (var connection in _connections.Values)
        {
            try
            {
                await connection.Socket.CloseOutputAsync(WebSocketCloseStatus.EndpointUnavailable, "Server shutting down", CancellationToken.None);
            }
            catch (Exception e) when (e is WebSocketException or ObjectDisposedException)
            {
            }
        }
    }

    /// <summary>Runs one overlay connection until it closes.</summary>
    public async Task RunAsync(WebSocket socket, ulong userId, string displayName, CancellationToken ct)
    {
        var connection = new Connection(userId, socket);
        var id = Guid.NewGuid();
        _connections[id] = connection;
        logger.LogInformation("Overlay connected: {User} ({Count} online)", displayName, _connections.Count);

        try
        {
            // Role ids let the overlay tell when a role you have is @mentioned.
            var roles = orgGuild.Guild?.GetUser(userId)?.Roles.Where(r => !r.IsEveryone).Select(r => r.Id.ToString()).ToList() ?? [];
            await SendAsync(connection, Serialize(new OverlayFrame("hello", new { userId = userId.ToString(), name = displayName, roleIds = roles })));
            var buffer = new byte[4096];
            while (socket.State == WebSocketState.Open && !ct.IsCancellationRequested)
            {
                var result = await socket.ReceiveAsync(buffer, ct);
                if (result.MessageType == WebSocketMessageType.Close)
                {
                    await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, CancellationToken.None);
                    break;
                }

                // The only thing clients send is a heartbeat; everything else goes through the REST API.
                if (result.MessageType == WebSocketMessageType.Text && result.EndOfMessage &&
                    Encoding.UTF8.GetString(buffer, 0, result.Count).Contains("\"ping\"", StringComparison.Ordinal))
                {
                    await SendAsync(connection, Serialize(new OverlayFrame("pong", null)));
                }
            }
        }
        catch (Exception e) when (e is WebSocketException or OperationCanceledException)
        {
        }
        finally
        {
            _connections.TryRemove(id, out _);
            logger.LogInformation("Overlay disconnected: {User} ({Count} online)", displayName, _connections.Count);
        }
    }

    private Task OnMessageReceived(SocketMessage message)
    {
        if (message.Channel is SocketGuildChannel channel)
        {
            activity.Note(channel.Id, message.Timestamp);
            var frame = new OverlayFrame("message.created", OverlayMapping.ToDto(message, webhooks.IsOverlayWebhook(message.Author), webhooks.SenderOf(message)));
            Broadcast(userId => access.CanReadCached(userId, channel), frame);
        }

        return Task.CompletedTask;
    }

    private Task OnMessageUpdated(Cacheable<IMessage, ulong> before, SocketMessage after, ISocketMessageChannel channel)
    {
        if (channel is SocketGuildChannel guildChannel)
        {
            var frame = new OverlayFrame("message.updated", OverlayMapping.ToDto(after, webhooks.IsOverlayWebhook(after.Author), webhooks.SenderOf(after)));
            Broadcast(userId => access.CanReadCached(userId, guildChannel), frame);
        }

        return Task.CompletedTask;
    }

    private Task OnMessageDeleted(Cacheable<IMessage, ulong> message, Cacheable<IMessageChannel, ulong> channel)
    {
        if (client.GetChannel(channel.Id) is SocketGuildChannel guildChannel)
        {
            var frame = new OverlayFrame("message.deleted", new { id = message.Id.ToString(), channelId = channel.Id.ToString() });
            Broadcast(userId => access.CanReadCached(userId, guildChannel), frame);
        }

        return Task.CompletedTask;
    }

    private Task OnVoiceStateUpdated(SocketUser user, SocketVoiceState before, SocketVoiceState after)
    {
        if (user is not SocketGuildUser member)
        {
            return Task.CompletedTask;
        }

        var frame = new OverlayFrame("voice.updated", new
        {
            member = OverlayMapping.ToDto(member),
            fromChannelId = before.VoiceChannel?.Id.ToString(),
            toChannelId = after.VoiceChannel?.Id.ToString(),
        });
        Broadcast(userId =>
            (before.VoiceChannel is { } from && access.CanSeeVoiceCached(userId, from)) ||
            (after.VoiceChannel is { } to && access.CanSeeVoiceCached(userId, to)), frame);
        return Task.CompletedTask;
    }

    private Task OnOrgEventAsync(OrgEvent orgEvent, CancellationToken ct)
    {
        var frame = new OverlayFrame("org.event", new { source = orgEvent.Source, type = orgEvent.Type, data = orgEvent.Data, occurredAt = orgEvent.OccurredAt });
        Broadcast(userId => orgEvent.Audience is null || orgEvent.Audience.Contains(userId), frame);
        return Task.CompletedTask;
    }

    private Task OnChannelChanged(SocketChannel channel)
    {
        if (channel is SocketGuildChannel c && c.Guild.Id == orgGuild.GuildId)
        {
            ChannelsChanged();
        }

        return Task.CompletedTask;
    }

    private Task OnChannelUpdated(SocketChannel before, SocketChannel after) => OnChannelChanged(after);

    private Task OnRoleChanged(SocketRole role)
    {
        if (role.Guild.Id == orgGuild.GuildId)
        {
            ChannelsChanged();
        }

        return Task.CompletedTask;
    }

    private Task OnRoleUpdated(SocketRole before, SocketRole after) =>
        before.Permissions.RawValue != after.Permissions.RawValue ? OnRoleChanged(after) : Task.CompletedTask;

    /// <summary>A member got or lost a role: only their own channel list can have changed.</summary>
    private Task OnMemberUpdated(Cacheable<SocketGuildUser, ulong> before, SocketGuildUser after)
    {
        if (after.Guild.Id == orgGuild.GuildId && before.HasValue && !before.Value.Roles.Select(r => r.Id).ToHashSet().SetEquals(after.Roles.Select(r => r.Id)))
        {
            Broadcast(userId => userId == after.Id, new OverlayFrame("channels.changed", new { reason = "roles" }));
        }

        return Task.CompletedTask;
    }

    /// <summary>Tells every overlay once, a moment after the last of a burst of changes.</summary>
    public void ChannelsChanged()
    {
        if (Interlocked.Exchange(ref _channelsChangePending, 1) == 1)
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            await Task.Delay(ChannelChangeDelay);
            Interlocked.Exchange(ref _channelsChangePending, 0);
            Broadcast(_ => true, new OverlayFrame("channels.changed", new { reason = "channels" }));
        });
    }

    /// <summary>Sends in the background so Discord's gateway thread is never held up by a slow client.</summary>
    private void Broadcast(Func<ulong, bool> canSee, OverlayFrame frame)
    {
        if (_connections.IsEmpty)
        {
            return;
        }

        ArraySegment<byte>? payload = null;
        foreach (var (id, connection) in _connections)
        {
            bool allowed;
            try
            {
                allowed = canSee(connection.UserId);
            }
            catch (Exception e)
            {
                logger.LogWarning(e, "Permission check failed for {Frame}", frame.Type);
                continue;
            }

            if (!allowed)
            {
                continue;
            }

            payload ??= Serialize(frame);
            var bytes = payload.Value;
            _ = Task.Run(async () =>
            {
                try
                {
                    await SendAsync(connection, bytes);
                }
                catch (Exception e) when (e is WebSocketException or ObjectDisposedException or OperationCanceledException)
                {
                    _connections.TryRemove(id, out _);
                }
            });
        }
    }

    private static ArraySegment<byte> Serialize(OverlayFrame frame) => JsonSerializer.SerializeToUtf8Bytes(frame, Json);

    private static async Task SendAsync(Connection connection, ArraySegment<byte> payload)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await connection.SendLock.WaitAsync(timeout.Token);
        try
        {
            await connection.Socket.SendAsync(payload, WebSocketMessageType.Text, true, timeout.Token);
        }
        finally
        {
            connection.SendLock.Release();
        }
    }

    private sealed record Connection(ulong UserId, WebSocket Socket)
    {
        public SemaphoreSlim SendLock { get; } = new(1, 1);
    }
}
