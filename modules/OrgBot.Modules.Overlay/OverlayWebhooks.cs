using Discord.WebSocket;
using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Discord;
using Discord.Webhook;
using Microsoft.Extensions.Options;

namespace OrgBot.Modules.Overlay;

/// <summary>
/// Posts members' overlay messages through one bot-owned webhook per channel, so they appear
/// under the member's name and avatar. The bot needs the Manage Webhooks permission in those channels.
/// </summary>
public sealed partial class OverlayWebhooks(IOptionsMonitor<OverlayOptions> options) : IDisposable
{
    private readonly ConcurrentDictionary<ulong, DiscordWebhookClient> _clients = new();
    private readonly ConcurrentDictionary<ulong, byte> _webhookIds = new();
    private readonly ConcurrentDictionary<ulong, byte> _scannedChannels = new();
    private readonly SemaphoreSlim _createLock = new(1, 1);
    private readonly SenderLog _senders = new();

    /// <summary>The member who sent an overlay message (null for anything else, or one too old to remember).</summary>
    public ulong? SenderOf(IMessage message) =>
        IsOverlayWebhook(message.Author) ? _senders.SenderOf(message.Id, message.Channel.Id, message.Content) : null;

    /// <summary>True if a message author is one of our overlay webhooks.</summary>
    public bool IsOverlayWebhook(IUser author) =>
        author is IWebhookUser webhookUser && _webhookIds.ContainsKey(webhookUser.WebhookId);

    /// <summary>Learns the channel's existing overlay webhook (once), so older overlay messages are labelled too.</summary>
    public async Task DiscoverAsync(ITextChannel channel)
    {
        if (!_scannedChannels.TryAdd(channel.Id, 0))
        {
            return;
        }

        try
        {
            await FindExistingAsync(channel);
        }
        catch (Discord.Net.HttpException)
        {
            // Missing Manage Webhooks: labels just won't show until the first send fails loudly.
        }
    }

    public async Task<ulong> SendAsync(ITextChannel channel, IGuildUser author, string content)
    {
        var client = await GetClientAsync(channel);
        if (author.Guild is SocketGuild guild)
        {
            content = Mentions.Link(content, guild.Users.Select(u => (u.Id, OverlayMapping.NameOf(u), u.Username)));
        }

        _senders.Expect(channel.Id, content, author.Id);
        try
        {
            var id = await client.SendMessageAsync(
                text: content,
                username: SafeUsername(OverlayMapping.NameOf(author)),
                avatarUrl: author.GetDisplayAvatarUrl(size: 128),
                allowedMentions: new AllowedMentions(AllowedMentionTypes.Users)); // never @everyone or role pings from the overlay
            _senders.Sent(channel.Id, content, id, author.Id);
            return id;
        }
        catch
        {
            _senders.Failed(channel.Id, content);
            throw;
        }
    }

    private async Task<DiscordWebhookClient> GetClientAsync(ITextChannel channel)
    {
        if (_clients.TryGetValue(channel.Id, out var existing))
        {
            return existing;
        }

        await _createLock.WaitAsync();
        try
        {
            if (_clients.TryGetValue(channel.Id, out existing))
            {
                return existing;
            }

            var webhook = await FindExistingAsync(channel) ?? await channel.CreateWebhookAsync(options.CurrentValue.WebhookName);
            _webhookIds[webhook.Id] = 0;
            var client = new DiscordWebhookClient(webhook);
            _clients[channel.Id] = client;
            return client;
        }
        finally
        {
            _createLock.Release();
        }
    }

    private async Task<IWebhook?> FindExistingAsync(ITextChannel channel)
    {
        var name = options.CurrentValue.WebhookName;
        var botId = (await channel.Guild.GetCurrentUserAsync()).Id;
        var webhook = (await channel.GetWebhooksAsync()).FirstOrDefault(w => w.Name == name && w.Creator?.Id == botId);
        if (webhook is not null)
        {
            _webhookIds[webhook.Id] = 0;
        }

        return webhook;
    }

    /// <summary>Discord rejects webhook names over 80 characters or containing "discord" / "clyde".</summary>
    public static string SafeUsername(string name)
    {
        var cleaned = ReservedWords().Replace(name, m => m.Value[0] + "​" + m.Value[1..]).Trim();
        if (cleaned.Length == 0)
        {
            cleaned = "Org member";
        }

        return cleaned.Length > 80 ? cleaned[..80] : cleaned;
    }

    [GeneratedRegex("discord|clyde", RegexOptions.IgnoreCase)]
    private static partial Regex ReservedWords();

    public void Dispose()
    {
        foreach (var client in _clients.Values)
        {
            client.Dispose();
        }

        _createLock.Dispose();
    }
}
