using Discord;
using OrgBot.Abstractions.Ui;

namespace OrgBot.Modules.Jobs;

/// <summary>Checks the job board channel and the permissions events need.</summary>
public sealed class JobsHealth(JobsAccess access) : IAddonHealth
{
    public string AddonId => JobsAccess.AddonId;

    public async Task<IReadOnlyList<HealthItem>> CheckAsync(IGuild guild, CancellationToken cancellationToken)
    {
        var items = new List<HealthItem>
        {
            await Health.ChannelAsync(guild, "board", "Job board channel", await access.GetBoardChannelAsync(cancellationToken),
                "Not set: job cards are posted wherever someone presses Post a job."),
            Health.Role("admin-role", "Job admin role", await access.GetAdminRoleAsync(cancellationToken),
                "Not set (optional): only Manage Server can manage other people's jobs.") with { Ok = true },
        };

        foreach (var (key, name, _) in JobAreas.All)
        {
            if (await access.GetAreaChannelAsync(key, cancellationToken) is > 0 and var channelId)
            {
                items.Add(await Health.ChannelAsync(guild, $"area:{key}", $"{name} channel", channelId, "", canCreate: false));
            }
        }

        var me = await guild.GetCurrentUserAsync();
        items.Add(me.GuildPermissions.ManageEvents
            ? new HealthItem("events", "Discord events", true, "The bot can create Discord events for event jobs.")
            : new HealthItem("events", "Discord events", false, "Give the bot **Manage Events** so event jobs also appear in Discord's Events list."));
        return items;
    }

    public async Task<string> FixAsync(IGuild guild, string key, CancellationToken cancellationToken)
    {
        if (key != "board")
        {
            return "Nothing to do.";
        }

        var channel = await Health.CreateChannelAsync(guild, "job-board", "Org jobs and events. Sign up with the buttons on each card.", isPublic: true);
        await access.SetBoardChannelAsync(channel.Id, cancellationToken);
        return $"Created {channel.Mention} for the job board.";
    }
}
