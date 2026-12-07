using Discord;
using OrgBot.Abstractions.Ui;

namespace OrgBot.Modules.Stocks;

/// <summary>Stock screens. Pure functions of their inputs, so they can be tested.</summary>
public static class StocksViews
{
    public const string AddonId = StocksAccess.AddonId;

    public static readonly Color Teal = new(0x2D, 0xD4, 0xBF);

    public static string Id(string action, params object[] args) => CustomIds.For(AddonId, action, args);

    public static MenuPage Home(MarketView market, Holding holding, long? credits, int openCashouts, bool isFinance, int pendingForFinance,
        string? notice = null)
    {
        var s = market.State;
        var embed = new EmbedBuilder()
            .WithTitle("Org stocks")
            .WithColor(s.Price >= s.DayOpen ? Teal : new Color(0xF8, 0x71, 0x71))
            .WithDescription((notice is null ? "" : notice + "\n\n") +
                             $"Price: **{s.Price:N0} aUEC** per stock ({StockPricing.Percent(market.ChangeTodayBps)} today, " +
                             $"{StockPricing.Percent(market.ChangeWeekBps)} this week)")
            .AddField("You own", $"{holding.Shares:N0} stocks" + (holding.Locked > 0 ? $" ({holding.Locked:N0} waiting in a cash-out)" : ""), inline: true)
            .AddField("Worth", $"{holding.Shares * s.Price:N0} aUEC", inline: true)
            .AddField("Your Org Credits", credits is { } c ? $"{c:N0}" : "Accounts feature is off", inline: true)
            .WithFooter($"Buying pushes the price up, selling pushes it down (at most {market.Options.DailyMoveCapBps / 100.0:0.#}% a day). " +
                        "Cash-outs are paid in aUEC by Finance. In-game only: stocks and Org Credits have no real-world value " +
                        "and can't be bought or sold for real money.");

        var components = new ComponentBuilder()
            .WithButton("Buy stocks", Id("form", "buy"), ButtonStyle.Success, disabled: credits is null, row: 0)
            .WithButton("Cash out stocks", Id("form", "sell"), ButtonStyle.Primary, disabled: holding.Available <= 0, row: 0)
            .WithButton("My cash-outs", Id("mine"), ButtonStyle.Secondary, row: 0)
            .WithButton("Market details", Id("market"), ButtonStyle.Secondary, row: 0);
        if (openCashouts > 0)
        {
            embed.AddField("Your cash-outs", $"{openCashouts} waiting for Finance", inline: true);
        }

        if (isFinance)
        {
            components
                .WithButton($"Finance: cash-outs ({pendingForFinance})", Id("queue"), ButtonStyle.Primary, disabled: pendingForFinance == 0, row: 1)
                .WithButton("Finance: price controls", Id("controls"), ButtonStyle.Secondary, row: 1);
        }

        return new MenuPage(embed.Build(), components.Build());
    }

    public static Embed Market(MarketView market, IReadOnlyDictionary<CashoutStatus, int> counts, long? treasury, long? owedCredits)
    {
        var s = market.State;
        var o = market.Options;
        var embed = new EmbedBuilder()
            .WithTitle("Stock market")
            .WithColor(Teal)
            .AddField("Price", $"{s.Price:N0} aUEC", inline: true)
            .AddField("Today", $"{StockPricing.Percent(market.ChangeTodayBps)} (opened {s.DayOpen:N0})", inline: true)
            .AddField("This week", StockPricing.Percent(market.ChangeWeekBps), inline: true)
            .AddField("Today's high / low", $"{s.DayHigh:N0} / {s.DayLow:N0}", inline: true)
            .AddField("Net bought today", $"{s.NetUnits:N0} stocks", inline: true)
            .AddField("Floor / ceiling", $"{o.MinPrice:N0} / {o.MaxPrice:N0}", inline: true)
            .AddField("Stocks owned by members", $"{market.TotalShares:N0}", inline: true)
            .AddField("Worth at today's price", $"{market.TotalShares * s.Price:N0} aUEC", inline: true)
            .AddField("Cash-outs", $"{Count(counts, CashoutStatus.Pending)} waiting · {Count(counts, CashoutStatus.Approved)} approved · " +
                                   $"{Count(counts, CashoutStatus.Paid)} paid", inline: true);
        if (treasury is { } t)
        {
            embed.AddField("Treasury", $"{t:N0} aUEC", inline: true);
        }

        if (owedCredits is { } owed)
        {
            embed.AddField("Org Credits held for members", $"{owed:N0}", inline: true);
        }

        return embed.Build();
    }

    private static int Count(IReadOnlyDictionary<CashoutStatus, int> counts, CashoutStatus status) => counts.TryGetValue(status, out var n) ? n : 0;

    public static string MyCashouts(IReadOnlyList<Cashout> cashouts) =>
        cashouts.Count == 0 ? "You haven't cashed out any stocks." : string.Join('\n', cashouts.Select(c =>
            $"#{c.Id} · {TimestampTag.FromDateTimeOffset(c.CreatedAt, TimestampTagStyles.ShortDate)} · {c.Shares:N0} stocks · {c.Payout:N0} aUEC · **{Describe(c.Status)}**" +
            (c.Note is null ? "" : $" · {c.Note}")));

    public static MenuPage MyCashoutsPage(IReadOnlyList<Cashout> cashouts)
    {
        var components = new ComponentBuilder();
        var withdrawable = cashouts.Where(c => c.Status == CashoutStatus.Pending).Take(25).ToList();
        if (withdrawable.Count > 0)
        {
            components.WithSelectMenu(new SelectMenuBuilder()
                .WithCustomId(Id("withdraw"))
                .WithPlaceholder("Changed your mind? Withdraw a cash-out")
                .WithOptions(withdrawable.Select(c => new SelectMenuOptionBuilder($"#{c.Id}: {c.Shares:N0} stocks", c.Id.ToString(), $"{c.Payout:N0} aUEC")).ToList()));
        }

        return new MenuPage(new EmbedBuilder().WithTitle("My cash-outs").WithDescription(MyCashouts(cashouts)).WithColor(Teal).Build(), components.Build());
    }

    /// <summary>The cash-out card Finance works from.</summary>
    public static MenuPage Card(Cashout c)
    {
        var color = c.Status switch
        {
            CashoutStatus.Paid => new Color(0x4A, 0xDE, 0x80),
            CashoutStatus.Rejected or CashoutStatus.Withdrawn => Color.DarkGrey,
            CashoutStatus.Approved or CashoutStatus.Paying => new Color(0x4F, 0xD1, 0xE8),
            _ => new Color(0xF2, 0xA9, 0x3B),
        };
        var embed = new EmbedBuilder()
            .WithTitle($"Cash-out #{c.Id}")
            .WithColor(color)
            .AddField("Member", $"<@{c.UserId}>", inline: true)
            .AddField("Stocks", $"{c.Shares:N0} at {c.Price:N0}", inline: true)
            .AddField("Pay them", $"**{c.Payout:N0} aUEC**", inline: true)
            .AddField("Status", Describe(c.Status), inline: true)
            .AddField("Asked", TimestampTag.FromDateTimeOffset(c.CreatedAt, TimestampTagStyles.Relative).ToString(), inline: true)
            .WithFooter(c.Status switch
            {
                CashoutStatus.Pending => "Finance: Approve, then send the aUEC in-game, then Mark paid. Stocks stay locked until then.",
                CashoutStatus.Approved => "Send the aUEC to the member in-game, then press Mark paid.",
                _ => $"Cash-out #{c.Id}",
            });
        if (c.HandledBy is { } by)
        {
            embed.AddField("Handled by", $"<@{by}>", inline: true);
        }

        if (c.Note is not null)
        {
            embed.AddField("Note", c.Note);
        }

        var components = new ComponentBuilder();
        switch (c.Status)
        {
            case CashoutStatus.Pending:
                components.WithButton("Approve", Id("approve", c.Id), ButtonStyle.Success)
                    .WithButton("Turn down", Id("reject", c.Id), ButtonStyle.Danger);
                break;
            case CashoutStatus.Approved:
                components.WithButton("Mark paid", Id("paid", c.Id), ButtonStyle.Success)
                    .WithButton("Turn down", Id("reject", c.Id), ButtonStyle.Danger);
                break;
        }

        return new MenuPage(embed.Build(), components.Build());
    }

    public static MenuPage Queue(IReadOnlyList<Cashout> cashouts)
    {
        var embed = new EmbedBuilder().WithTitle("Cash-outs waiting for Finance").WithColor(Teal)
            .WithDescription(cashouts.Count == 0 ? "Nothing waiting." : string.Join('\n', cashouts.Select(c =>
                $"**#{c.Id}** <@{c.UserId}> · {c.Shares:N0} stocks · **{c.Payout:N0} aUEC** · {Describe(c.Status)}")) + "\n\nPick one to open it.");
        var components = new ComponentBuilder();
        if (cashouts.Count > 0)
        {
            components.WithSelectMenu(new SelectMenuBuilder().WithCustomId(Id("open")).WithPlaceholder("Open a cash-out")
                .WithOptions(cashouts.Take(25).Select(c => new SelectMenuOptionBuilder($"#{c.Id}: {c.Payout:N0} aUEC", c.Id.ToString(),
                    $"{c.Shares:N0} stocks · {Describe(c.Status)}")).ToList()));
        }

        return new MenuPage(embed.Build(), components.Build());
    }

    public static MenuPage Controls(MarketState state, StocksOptions options, string? notice = null) => new(
        new EmbedBuilder()
            .WithTitle("Price controls")
            .WithColor(Teal)
            .WithDescription((notice is null ? "" : notice + "\n\n") +
                             $"Price now: **{state.Price:N0} aUEC** (opened today at {state.DayOpen:N0}).\n" +
                             $"Nudges stay within today's {options.DailyMoveCapBps / 100.0:0.#}% limit. **Set price** starts the day again from the new price.")
            .Build(),
        new ComponentBuilder()
            .WithButton("−5%", Id("nudge", -500), ButtonStyle.Danger)
            .WithButton("−1%", Id("nudge", -100), ButtonStyle.Danger)
            .WithButton("+1%", Id("nudge", 100), ButtonStyle.Success)
            .WithButton("+5%", Id("nudge", 500), ButtonStyle.Success)
            .WithButton("Set price", Id("form", "price"), ButtonStyle.Secondary)
            .Build());

    public static MenuPage Settings(ulong cashoutChannelId, string? notice = null) => new(
        new EmbedBuilder()
            .WithTitle("Stocks settings")
            .WithDescription(notice ?? "Pick from the list below. Changes save straight away.")
            .AddField("Cash-out channel", cashoutChannelId == 0
                ? "Not set: cash-out requests are posted where the member pressed the button. Pick a Finance-only channel."
                : $"<#{cashoutChannelId}>")
            .AddField("Prices", "Starting price, floor, ceiling and daily limit are in appsettings: `Modules:Settings:stocks`.")
            .WithColor(Teal)
            .Build(),
        new ComponentBuilder()
            .WithSelectMenu(new SelectMenuBuilder()
                .WithCustomId(Id("set-cashout-channel"))
                .WithType(ComponentType.ChannelSelect)
                .WithChannelTypes(ChannelType.Text)
                .WithPlaceholder("Choose where cash-out requests go")
                .WithMinValues(1).WithMaxValues(1), row: 0)
            .WithButton("Clear", Id("clear-cashout-channel"), ButtonStyle.Secondary, disabled: cashoutChannelId == 0, row: 1)
            .Build());

    public static string Describe(CashoutStatus status) => status switch
    {
        CashoutStatus.Pending => "Waiting for Finance",
        CashoutStatus.Approved => "Approved, waiting for payment",
        CashoutStatus.Paying => "Being paid",
        CashoutStatus.Paid => "Paid",
        CashoutStatus.Rejected => "Turned down",
        _ => "Withdrawn",
    };
}
