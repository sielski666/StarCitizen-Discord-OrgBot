using Discord;
using Microsoft.Extensions.Logging;
using OrgBot.Abstractions.Capabilities;
using OrgBot.Abstractions.Discord;
using OrgBot.Abstractions.Events;

namespace OrgBot.Modules.Accounts;

/// <summary>
/// Gives each member exactly one tier role: the one for the highest tier they've reached. Also sends the level-up message.
/// </summary>
public sealed class TierRoles(
    AccountsService accounts, AccountsAccess access, IOrgGuild guild, IOrgEventBus events,
    Microsoft.Extensions.Options.IOptionsMonitor<AccountsOptions> options, ILogger<TierRoles> logger)
{
    public IDisposable Start() => events.Subscribe((orgEvent, ct) =>
    {
        if (orgEvent.Data is LevelUp levelUp)
        {
            _ = Task.Run(() => OnLevelUpAsync(levelUp)); // role changes and DMs are slow; keep them off the caller's path
        }

        return Task.CompletedTask;
    }, "account.level_up");

    /// <summary>Which roles to add and remove so the member holds only <paramref name="target"/>'s role.</summary>
    public static (IReadOnlyList<ulong> Add, IReadOnlyList<ulong> Remove) Plan(
        IReadOnlyCollection<ulong> memberRoles, IReadOnlyDictionary<int, ulong> tierRoles, AccountTier target)
    {
        tierRoles.TryGetValue(target.Level, out var want);
        var remove = tierRoles.Values.Where(r => r != want && memberRoles.Contains(r)).Distinct().ToList();
        var add = want != 0 && !memberRoles.Contains(want) ? new List<ulong> { want } : [];
        return (add, remove);
    }

    /// <summary>Puts the member's tier role right. Returns a short description, or an error explaining what the bot is missing.</summary>
    public async Task<string> SyncAsync(IGuildUser member, CancellationToken ct = default)
    {
        var account = await accounts.GetAsync(member.Id, ct);
        var roles = await access.GetTierRolesAsync(accounts.Tiers, ct);
        if (roles.Count == 0)
        {
            return "No tier roles are set up.";
        }

        var (add, remove) = Plan(member.RoleIds.ToList(), roles, account.Tier);
        if (add.Count == 0 && remove.Count == 0)
        {
            return "Already correct.";
        }

        try
        {
            var options = new RequestOptions { AuditLogReason = $"Tier: {account.Tier.Name} (level {account.Level})", CancelToken = ct };
            if (remove.Count > 0)
            {
                await member.RemoveRolesAsync(remove, options);
            }

            if (add.Count > 0)
            {
                await member.AddRolesAsync(add, options);
            }

            return $"Now {account.Tier.Name}.";
        }
        catch (Discord.Net.HttpException e) when (e.HttpCode == System.Net.HttpStatusCode.Forbidden)
        {
            return "The bot can't change these roles. Give it **Manage Roles** and drag its role above the tier roles.";
        }
    }

    /// <summary>Syncs every member who has an account or holds a tier role.</summary>
    public async Task<(int Checked, int Problems, string? FirstProblem)> SyncEveryoneAsync(CancellationToken ct = default)
    {
        if (guild.Guild is not { } server)
        {
            return (0, 1, "The bot isn't connected yet. Try again in a minute.");
        }

        var tierRoleIds = (await access.GetTierRolesAsync(accounts.Tiers, ct)).Values.ToHashSet();
        var ids = (await accounts.ListReputationAsync(ct)).Select(r => r.UserId).ToHashSet();
        ids.UnionWith(server.Users.Where(u => u.Roles.Any(r => tierRoleIds.Contains(r.Id))).Select(u => u.Id));

        var (count, problems, first) = (0, 0, (string?)null);
        foreach (var id in ids)
        {
            if (await guild.GetMemberAsync(id, ct) is not { } member || member.IsBot)
            {
                continue;
            }

            count++;
            var result = await SyncAsync(member, ct);
            if (result.StartsWith("The bot", StringComparison.Ordinal))
            {
                problems++;
                first ??= result;
            }
        }

        return (count, problems, first);
    }

    private async Task OnLevelUpAsync(LevelUp levelUp)
    {
        try
        {
            if (await guild.GetMemberAsync(levelUp.UserId) is not { } member)
            {
                return;
            }

            await SyncAsync(member);
            if (options.CurrentValue.MessageOnLevelUp)
            {
                var text = $"🎉 You reached **level {levelUp.ToLevel}** in **{member.Guild.Name}**!" +
                           (levelUp.NewTier ? $"\nYou're now **{levelUp.Tier.Emoji} {levelUp.Tier.Name}**, which unlocks more jobs." : "");
                await member.SendMessageAsync(text);
            }
        }
        catch (Exception e)
        {
            // Members can block DMs from server members; that's fine.
            logger.LogInformation(e, "Level-up follow-up for {UserId} did not fully complete", levelUp.UserId);
        }
    }
}
