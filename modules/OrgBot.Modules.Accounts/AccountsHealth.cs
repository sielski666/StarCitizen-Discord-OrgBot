using Discord;
using OrgBot.Abstractions.Ui;

namespace OrgBot.Modules.Accounts;

/// <summary>Checks the bot can hand out tier roles.</summary>
public sealed class AccountsHealth(AccountsService accounts, AccountsAccess access) : IAddonHealth
{
    public string AddonId => AccountsAccess.AddonId;

    public async Task<IReadOnlyList<HealthItem>> CheckAsync(IGuild guild, CancellationToken cancellationToken)
    {
        var roles = await access.GetTierRolesAsync(accounts.Tiers, cancellationToken);
        if (roles.Count == 0)
        {
            return [new HealthItem("tier-roles", "Tier roles", true, "None set (optional). Pick them in Accounts settings to show tiers as roles.")];
        }

        var me = await guild.GetCurrentUserAsync();
        if (!me.GuildPermissions.ManageRoles)
        {
            return [new HealthItem("tier-roles", "Tier roles", false, "The bot needs the **Manage Roles** permission to give tier roles.")];
        }

        var top = me.RoleIds.Select(guild.GetRole).Where(r => r is not null).Select(r => r!.Position).DefaultIfEmpty(0).Max();
        var tooHigh = roles.Values.Select(guild.GetRole).Where(r => r is not null && r.Position >= top).ToList();
        return tooHigh.Count == 0
            ? [new HealthItem("tier-roles", "Tier roles", true, string.Join(' ', roles.Values.Select(r => $"<@&{r}>")))]
            : [new HealthItem("tier-roles", "Tier roles", false,
                $"Drag the bot's role above {string.Join(", ", tooHigh.Select(r => r!.Mention))} in Server Settings → Roles.")];
    }
}
