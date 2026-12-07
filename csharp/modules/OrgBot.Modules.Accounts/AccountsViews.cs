using Discord;
using OrgBot.Abstractions.Capabilities;
using OrgBot.Abstractions.Ui;

namespace OrgBot.Modules.Accounts;

/// <summary>Account screens. Pure functions of their inputs, so they can be tested.</summary>
public static class AccountsViews
{
    public const string AddonId = AccountsAccess.AddonId;

    public static readonly Color Violet = new(0x9B, 0x8C, 0xFF);

    public static string Id(string action, params object[] args) => CustomIds.For(AddonId, action, args);

    /// <summary>A member's own account page.</summary>
    public static MenuPage Mine(MemberAccount account, IReadOnlyList<SummaryLine> extra, bool isFinance, string? notice = null)
    {
        var embed = AccountEmbed("My account", account, extra, notice);
        var components = new ComponentBuilder()
            .WithButton("My history", Id("history", account.UserId), ButtonStyle.Primary, row: 0)
            .WithButton("Leaderboard", Id("top"), ButtonStyle.Secondary, row: 0);
        if (isFinance)
        {
            components
                .WithSelectMenu(new SelectMenuBuilder()
                    .WithCustomId(Id("lookup"))
                    .WithType(ComponentType.UserSelect)
                    .WithPlaceholder("Finance: look up a member")
                    .WithMinValues(1).WithMaxValues(1), row: 1)
                .WithButton("Fix everyone's tier roles", Id("sync-all"), ButtonStyle.Secondary, row: 2);
        }

        return new MenuPage(embed, components.Build());
    }

    /// <summary>Finance's view of someone else's account, with buttons to adjust it.</summary>
    public static MenuPage Member(MemberAccount account, IReadOnlyList<SummaryLine> extra, string? notice = null)
    {
        var embed = AccountEmbed("Member account", account, extra, notice, $"<@{account.UserId}>");
        var components = new ComponentBuilder()
            .WithButton("Give credits", Id("adjust-form", "give", account.UserId), ButtonStyle.Success, row: 0)
            .WithButton("Take credits", Id("adjust-form", "take", account.UserId), ButtonStyle.Danger, row: 0)
            .WithButton("Give reputation", Id("adjust-form", "rep-up", account.UserId), ButtonStyle.Success, row: 1)
            .WithButton("Take reputation", Id("adjust-form", "rep-down", account.UserId), ButtonStyle.Danger, row: 1)
            .WithButton("History", Id("history", account.UserId), ButtonStyle.Secondary, row: 2)
            .WithButton("Fix tier role", Id("sync", account.UserId), ButtonStyle.Secondary, row: 2);
        return new MenuPage(embed, components.Build());
    }

    public static Embed AccountEmbed(string title, MemberAccount account, IReadOnlyList<SummaryLine> extra, string? notice, string? who = null)
    {
        var description = string.Join("\n\n", new[] { notice, who }.Where(s => !string.IsNullOrEmpty(s)));
        var embed = new EmbedBuilder()
            .WithTitle(title)
            .WithColor(Violet)
            .AddField("Org Credits", $"{account.Credits:N0}", inline: true)
            .AddField("Reputation", $"{account.Reputation:N0}", inline: true)
            .AddField("Level", $"{account.Level}", inline: true)
            .AddField("Tier", account.Tier.Display, inline: true)
            .AddField("Next level", $"{account.ReputationToNextLevel:N0} more reputation", inline: true)
            .WithFooter("Earn reputation by finishing jobs. Higher tiers unlock more jobs. " +
                        "Org Credits are in-game only and have no real-world value.");
        if (description.Length > 0)
        {
            embed.WithDescription(description);
        }

        foreach (var line in extra.Take(25 - embed.Fields.Count))
        {
            embed.AddField(line.Label, string.IsNullOrEmpty(line.Value) ? "—" : line.Value, inline: true);
        }

        return embed.Build();
    }

    public static string History(ulong userId, IReadOnlyList<AccountEntry> entries) =>
        entries.Count == 0
            ? $"Nothing has happened on <@{userId}>'s account yet."
            : $"Latest on <@{userId}>'s account:\n" + string.Join('\n', entries.Select(Line));

    public static string Line(AccountEntry e)
    {
        var parts = new List<string>();
        if (e.CreditsDelta != 0)
        {
            parts.Add($"{Signed(e.CreditsDelta)} credits → **{e.CreditsAfter:N0}**");
        }

        if (e.ReputationDelta != 0)
        {
            parts.Add($"{Signed(e.ReputationDelta)} rep");
        }

        return $"{TimestampTag.FromDateTimeOffset(e.CreatedAt, TimestampTagStyles.ShortDate)} · {Describe(e.Kind)} · " +
               string.Join(" · ", parts) + (string.IsNullOrEmpty(e.Reference) ? "" : $" · {e.Reference}");
    }

    public static string Top(IReadOnlyList<(ulong UserId, long Credits, long Reputation)> rows, int perLevel, IReadOnlyList<AccountTier> tiers) =>
        rows.Count == 0
            ? "Nobody has earned reputation yet. Finish a job to be first!"
            : "**Top members by reputation**\n" + string.Join('\n', rows.Select((r, i) =>
            {
                var level = AccountsService.LevelFor(r.Reputation, perLevel);
                return $"{i + 1}. <@{r.UserId}> · level {level} {AccountsService.TierFor(level, tiers).Emoji} · {r.Reputation:N0} rep";
            }));

    public static MenuPage Settings(IReadOnlyList<AccountTier> tiers, IReadOnlyDictionary<int, ulong> roles, int repPerJob, int repPerLevel,
        string? notice = null)
    {
        var withRoles = tiers.Where(t => t.Level > 0).Take(4).ToList(); // Discord allows 5 rows; the last is for buttons
        var embed = new EmbedBuilder()
            .WithTitle("Accounts settings")
            .WithDescription((notice ?? "Pick a role for each tier. Members get the role for the highest tier they reach, and lose the others.") +
                             $"\n\nMembers get **{repPerJob} reputation** per paid job, and level up every **{repPerLevel}**. " +
                             "(Change these in appsettings: `Modules:Settings:accounts`.)")
            .WithColor(Violet);
        foreach (var tier in tiers)
        {
            embed.AddField(tier.Display, roles.TryGetValue(tier.Level, out var role) ? $"<@&{role}>" : "No role", inline: true);
        }

        var components = new ComponentBuilder();
        var row = 0;
        foreach (var tier in withRoles)
        {
            components.WithSelectMenu(new SelectMenuBuilder()
                .WithCustomId(Id("set-tier-role", tier.Level))
                .WithType(ComponentType.RoleSelect)
                .WithPlaceholder($"Role for {tier.Name} (level {tier.Level}+)")
                .WithMinValues(1).WithMaxValues(1), row: row++);
        }

        components.WithButton("Remove all tier roles from settings", Id("clear-tier-roles"), ButtonStyle.Secondary, disabled: roles.Count == 0, row: row);
        return new MenuPage(embed.Build(), components.Build());
    }

    private static string Describe(string kind) => kind switch
    {
        "job" => "job",
        "payout" => "job payout",
        "bond" => "IOU cashed in",
        "stock-buy" => "bought stocks",
        "finance" => "Finance adjustment",
        _ => kind,
    };

    private static string Signed(long value) => value >= 0 ? $"+{value:N0}" : $"{value:N0}";
}
