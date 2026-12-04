using Discord;
using OrgBot.Abstractions.Ui;

namespace OrgBot.Modules.Treasury;

/// <summary>Checks the Finance role and the announcement channel.</summary>
public sealed class TreasuryHealth(TreasuryAccess access) : IAddonHealth
{
    public string AddonId => TreasuryAccess.AddonId;

    public async Task<IReadOnlyList<HealthItem>> CheckAsync(IGuild guild, CancellationToken cancellationToken) =>
    [
        Health.Role("finance-role", "Finance role", await access.GetFinanceRoleAsync(cancellationToken),
            "Not set: only server admins can change the treasury and approve payouts. Pick one in Treasury settings."),
        await Health.ChannelAsync(guild, "announce", "Treasury log channel", await access.GetAnnounceChannelAsync(cancellationToken),
            "Not set: treasury changes aren't posted anywhere."),
    ];

    public async Task<string> FixAsync(IGuild guild, string key, CancellationToken cancellationToken)
    {
        if (key != "announce")
        {
            return "Nothing to do.";
        }

        var channel = await Health.CreateChannelAsync(guild, "treasury-log", "Every change to the org treasury.", isPublic: false);
        await access.SetAnnounceChannelAsync(channel.Id, cancellationToken);
        return $"Created {channel.Mention} (private) for the treasury log. Give your Finance role access to it.";
    }
}
