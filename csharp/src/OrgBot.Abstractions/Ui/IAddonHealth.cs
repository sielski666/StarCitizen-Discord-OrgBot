using Discord;

namespace OrgBot.Abstractions.Ui;

/// <summary>
/// Optional: an add-on's part of the admin "Health check". Lists what still needs setting up, and can fix the simple
/// things itself (usually by creating a channel and saving it).
/// </summary>
/// <remarks>Register with <c>services.AddSingleton&lt;IAddonHealth, MyHealth&gt;()</c>.</remarks>
public interface IAddonHealth
{
    string AddonId { get; }

    Task<IReadOnlyList<HealthItem>> CheckAsync(IGuild guild, CancellationToken cancellationToken);

    /// <summary>Fixes one item that has <see cref="HealthItem.CanAutoFix"/>. Returns what was done.</summary>
    Task<string> FixAsync(IGuild guild, string key, CancellationToken cancellationToken) => Task.FromResult("Nothing to do.");
}

/// <param name="Key">Passed back to <see cref="IAddonHealth.FixAsync"/>.</param>
/// <param name="Label">What is being checked, e.g. "Job board channel".</param>
/// <param name="Ok">False if something needs attention.</param>
/// <param name="Detail">What is wrong and how to fix it, or what it is set to.</param>
/// <param name="CanAutoFix">True if the bot can fix it with the "Fix it for me" button.</param>
public sealed record HealthItem(string Key, string Label, bool Ok, string Detail, bool CanAutoFix = false);

/// <summary>Helpers shared by add-on health checks.</summary>
public static class Health
{
    /// <summary>Checks a saved channel still exists and the bot can post there.</summary>
    public static async Task<HealthItem> ChannelAsync(IGuild guild, string key, string label, ulong channelId, string whenMissing,
        bool canCreate = true)
    {
        if (channelId == 0)
        {
            return new HealthItem(key, label, false, whenMissing, canCreate);
        }

        if (await guild.GetChannelAsync(channelId) is not ITextChannel channel)
        {
            return new HealthItem(key, label, false, "The saved channel was deleted. Pick another one in settings.", canCreate);
        }

        var me = await guild.GetCurrentUserAsync();
        var perms = me.GetPermissions(channel);
        return perms is { ViewChannel: true, SendMessages: true, EmbedLinks: true }
            ? new HealthItem(key, label, true, $"<#{channelId}>")
            : new HealthItem(key, label, false, $"<#{channelId}>: the bot needs View Channel, Send Messages and Embed Links there.");
    }

    public static HealthItem Role(string key, string label, ulong roleId, string whenMissing) =>
        roleId == 0 ? new HealthItem(key, label, false, whenMissing) : new HealthItem(key, label, true, $"<@&{roleId}>");

    /// <summary>Creates a text channel only staff and the bot can see (or everyone, if <paramref name="isPublic"/>).</summary>
    public static async Task<ITextChannel> CreateChannelAsync(IGuild guild, string name, string topic, bool isPublic)
    {
        var me = await guild.GetCurrentUserAsync();
        var channel = await guild.CreateTextChannelAsync(name, c => c.Topic = topic);
        if (!isPublic)
        {
            await channel.AddPermissionOverwriteAsync(guild.EveryoneRole, new OverwritePermissions(viewChannel: PermValue.Deny));
        }

        await channel.AddPermissionOverwriteAsync(me, new OverwritePermissions(
            viewChannel: PermValue.Allow, sendMessages: PermValue.Allow, embedLinks: PermValue.Allow,
            readMessageHistory: PermValue.Allow, createPublicThreads: PermValue.Allow, sendMessagesInThreads: PermValue.Allow));
        return channel;
    }
}
