using Discord;
using OrgBot.Abstractions.Ui;

namespace OrgBot.Modules.Treasury;

/// <summary>Treasury screens. Pure functions of their inputs, so they can be tested.</summary>
public static class TreasuryViews
{
    public const string AddonId = TreasuryAccess.AddonId;

    public static readonly Color Navy = new(0x20, 0x29, 0x4A);

    public static string Id(string action, params object[] args) => CustomIds.For(AddonId, action, args);

    public static MenuPage Home(TreasuryStatus status, bool isFinance, string? notice = null)
    {
        var embed = new EmbedBuilder()
            .WithTitle("Treasury")
            .WithDescription((notice is null ? "" : notice + "\n\n") + $"Balance: **{status.Balance:N0} aUEC**")
            .AddField("Last changed by", status.UpdatedBy is { } by ? $"<@{by}>" : "—", inline: true)
            .AddField("Last changed", status.UpdatedAt is { } at ? TimestampTag.FromDateTimeOffset(at).ToString() : "—", inline: true)
            .WithFooter("Kept by hand: Star Citizen has no API for org funds.")
            .WithColor(Navy)
            .Build();

        var components = new ComponentBuilder()
            .WithButton("My earnings", Id("earnings"), ButtonStyle.Primary, row: 0);
        if (isFinance)
        {
            components
                .WithButton("Add money", Id("form", "deposit"), ButtonStyle.Success, row: 1)
                .WithButton("Take money out", Id("form", "withdraw"), ButtonStyle.Danger, row: 1)
                .WithButton("Correct the balance", Id("form", "set"), ButtonStyle.Secondary, row: 1)
                .WithButton("History", Id("history"), ButtonStyle.Secondary, row: 2)
                .WithButton("Check the books", Id("reconcile"), ButtonStyle.Secondary, row: 2);
        }

        return new MenuPage(embed, components.Build());
    }

    public static MenuPage Settings(ulong financeRoleId, ulong announceChannelId, string? notice = null)
    {
        var embed = new EmbedBuilder()
            .WithTitle("Treasury settings")
            .WithDescription(notice ?? "Pick from the lists below. Changes save straight away.")
            .AddField("Finance role", financeRoleId == 0 ? "Not set: only server admins can change the treasury or approve payouts." : $"<@&{financeRoleId}>")
            .AddField("Announcement channel", announceChannelId == 0 ? "Not set: changes aren't announced." : $"<#{announceChannelId}>")
            .WithColor(Navy)
            .Build();

        var components = new ComponentBuilder()
            .WithSelectMenu(new SelectMenuBuilder()
                .WithCustomId(Id("set-finance-role"))
                .WithType(ComponentType.RoleSelect)
                .WithPlaceholder("Choose the Finance role")
                .WithMinValues(1).WithMaxValues(1), row: 0)
            .WithSelectMenu(new SelectMenuBuilder()
                .WithCustomId(Id("set-announce-channel"))
                .WithType(ComponentType.ChannelSelect)
                .WithChannelTypes(ChannelType.Text, ChannelType.News)
                .WithPlaceholder("Choose where treasury changes are posted")
                .WithMinValues(1).WithMaxValues(1), row: 1)
            .WithButton("Clear Finance role", Id("clear", "finance-role"), ButtonStyle.Secondary, disabled: financeRoleId == 0, row: 2)
            .WithButton("Stop announcing", Id("clear", "announce-channel"), ButtonStyle.Secondary, disabled: announceChannelId == 0, row: 2);
        return new MenuPage(embed, components.Build());
    }

    public static string Reconcile(TreasuryReconcile r) =>
        (r.Difference == 0
            ? $"✅ The books balance: the history adds up to **{r.FromHistory:N0} aUEC**, the same as the balance."
            : $"⚠️ The balance is **{r.Stored:N0} aUEC** but the history adds up to **{r.FromHistory:N0} aUEC** " +
              $"(off by {r.Difference:N0}). Someone may have edited the database. Count the org's money and use **Correct the balance**.") +
        (r.LastCorrected is { } at ? $"\nChecked from the last correction on {TimestampTag.FromDateTimeOffset(at, TimestampTagStyles.ShortDate)}." : "");

    public static string History(IReadOnlyList<TreasuryEntry> entries) =>
        entries.Count == 0 ? "No treasury changes yet." : string.Join('\n', entries.Select(Line));

    public static string Earnings(MemberEarnings earnings) =>
        earnings.Recent.Count == 0
            ? "You haven't been paid by the org yet. Join a job crew to earn."
            : $"You've been paid **{earnings.Total:N0} aUEC** in total.\n\n" +
              string.Join('\n', earnings.Recent.Select(p =>
                  $"{TimestampTag.FromDateTimeOffset(p.PaidAt, TimestampTagStyles.ShortDate)} · **{p.Amount:N0}** · {p.Description ?? p.Source}"));

    public static Embed Change(TreasuryEntryDto entry) => new EmbedBuilder()
        .WithTitle(entry.Kind switch
        {
            "deposit" => "Money added to the treasury",
            "withdraw" => "Money taken out of the treasury",
            "payout" => "Treasury payout",
            _ => "Treasury balance corrected",
        })
        .WithDescription($"Balance is now **{entry.BalanceAfter:N0} aUEC** ({Signed(entry.Delta)})")
        .AddField("By", $"<@{entry.Actor}>", inline: true)
        .AddField("Note", string.IsNullOrEmpty(entry.Note) ? "—" : entry.Note, inline: true)
        .WithColor(entry.Delta >= 0 ? new Color(0x4A, 0xDE, 0x80) : new Color(0xF2, 0xA9, 0x3B))
        .Build();

    public static string Line(TreasuryEntry e) =>
        $"{TimestampTag.FromDateTimeOffset(e.CreatedAt, TimestampTagStyles.ShortDate)} · {Describe(e.Kind)} " +
        $"{Signed(e.Delta)} → **{e.BalanceAfter:N0}** · <@{e.Actor}>{(e.Note is null ? "" : $" · {e.Note}")}";

    private static string Describe(TreasuryEntryKind kind) => kind switch
    {
        TreasuryEntryKind.Deposit => "added",
        TreasuryEntryKind.Withdraw => "taken out",
        TreasuryEntryKind.Payout => "payout",
        _ => "corrected",
    };

    private static string Signed(long delta) => delta >= 0 ? $"+{delta:N0}" : $"{delta:N0}";
}
