using Discord;
using OrgBot.Abstractions.Ui;

namespace OrgBot.Modules.Bonds;

/// <summary>IOU screens. Pure functions of their inputs, so they can be tested.</summary>
public static class BondsViews
{
    public const string AddonId = "bonds";

    public static readonly Color Gold = new(0xE8, 0xC5, 0x4F);

    public static string Id(string action, params object[] args) => CustomIds.For(AddonId, action, args);

    public static MenuPage Home(BondTotals mine, IReadOnlyList<Bond> myBonds, long? treasury, BondTotals? orgTotals, string? notice = null)
    {
        var embed = new EmbedBuilder()
            .WithTitle("IOUs")
            .WithColor(Gold)
            .WithDescription((notice is null ? "" : notice + "\n\n") +
                             (mine.Count == 0
                                 ? "The org doesn't owe you anything. 👍"
                                 : $"The org owes you **{mine.Amount:N0} aUEC** across **{mine.Count}** IOU(s).\n" +
                                   "Press **Cash in my IOUs** to get paid. Oldest IOUs are paid first, as far as the treasury allows."))
            .WithFooter("When a job pays out and the treasury is short, the rest is written down as an IOU.");
        if (myBonds.Count > 0)
        {
            embed.AddField("Your IOUs", string.Join('\n', myBonds.Take(10).Select(Line)));
        }

        if (treasury is { } balance)
        {
            embed.AddField("Treasury", $"{balance:N0} aUEC", inline: true);
        }

        if (orgTotals is { } org)
        {
            embed.AddField("Owed to all members", $"{org.Amount:N0} aUEC ({org.Count})", inline: true);
            if (treasury is { } t)
            {
                embed.AddField("Treasury after IOUs", $"{t - org.Amount:N0} aUEC", inline: true);
            }
        }

        var components = new ComponentBuilder()
            .WithButton("Cash in my IOUs", Id("redeem"), ButtonStyle.Success, disabled: mine.Count == 0);
        if (orgTotals is not null)
        {
            components
                .WithButton("Finance: pay oldest IOUs now", Id("redeem-all"), ButtonStyle.Primary, disabled: orgTotals.Count == 0)
                .WithButton("Finance: list everyone's IOUs", Id("list"), ButtonStyle.Secondary, disabled: orgTotals.Count == 0);
        }

        return new MenuPage(embed.Build(), components.Build());
    }

    public static string List(IReadOnlyList<Bond> bonds) =>
        bonds.Count == 0 ? "Nobody is owed anything." : "**Outstanding IOUs, oldest first**\n" + string.Join('\n', bonds.Select(b => $"<@{b.UserId}> · {Line(b)}"));

    public static string Line(Bond b) =>
        $"{TimestampTag.FromDateTimeOffset(b.CreatedAt, TimestampTagStyles.ShortDate)} · **{b.Amount:N0}** · {b.Description}";
}
