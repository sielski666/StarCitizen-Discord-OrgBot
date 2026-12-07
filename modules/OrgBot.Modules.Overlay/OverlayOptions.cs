namespace OrgBot.Modules.Overlay;

/// <summary><c>Modules:Settings:overlay</c></summary>
public sealed class OverlayOptions
{
    /// <summary>
    /// Channels the overlay may show. Empty = every text channel the member can see in Discord.
    /// Discord's own permissions always apply on top of this list.
    /// </summary>
    public List<ulong> ChannelIds { get; set; } = [];

    /// <summary>Name of the webhook the bot creates in each channel to post members' overlay messages.</summary>
    public string WebhookName { get; set; } = "OrgBot Overlay";

    /// <summary>Messages returned per history request (max 100).</summary>
    public int HistoryLimit { get; set; } = 50;
}
