using Discord;
using Discord.Interactions;
using Discord.WebSocket;
using OrgBot.Abstractions.Ui;

namespace OrgBot.Modules.Stocks;

/// <summary>The one-box forms behind Buy, Cash out and Set price. They share the input id, so one handler reads them all.</summary>
public sealed class NumberForm : IModal
{
    public string Title => "Stocks";

    [InputLabel("How many?")]
    [ModalTextInput("number", TextInputStyle.Short, placeholder: "e.g. 10", maxLength: 20)]
    public string Number { get; set; } = "";
}

public sealed class BuyForm : IModal
{
    public string Title => "Buy stocks";

    [InputLabel("How many stocks to buy?")]
    [ModalTextInput("number", TextInputStyle.Short, placeholder: "e.g. 10. They're paid from your Org Credits", maxLength: 20)]
    public string Number { get; set; } = "";
}

public sealed class SellForm : IModal
{
    public string Title => "Cash out stocks";

    [InputLabel("How many stocks to sell back to the org?")]
    [ModalTextInput("number", TextInputStyle.Short, placeholder: "e.g. 10. Finance pays you in aUEC", maxLength: 20)]
    public string Number { get; set; } = "";
}

public sealed class PriceForm : IModal
{
    public string Title => "Set the stock price";

    [InputLabel("New price per stock (aUEC)")]
    [ModalTextInput("number", TextInputStyle.Short, placeholder: "e.g. 120000 or 120k", maxLength: 20)]
    public string Number { get; set; } = "";
}

public sealed class ReasonForm : IModal
{
    public string Title => "Turn down cash-out";

    [InputLabel("Why? (the member sees this)")]
    [RequiredInput(false)]
    [ModalTextInput("reason", TextInputStyle.Short, placeholder: "e.g. Treasury is low this week, ask again Friday", maxLength: 200)]
    public string? Reason { get; set; }
}

/// <summary>Every stocks button, dropdown and form.</summary>
public sealed class StocksInteractions(StocksService stocks, StocksAccess access, StocksMenu menu, CashoutCards cards)
    : InteractionModuleBase<SocketInteractionContext>
{
    [ComponentInteraction("stocks:form:*", ignoreGroupNames: true)]
    public async Task FormAsync(string kind)
    {
        if (kind == "price" && !await IsFinanceAsync())
        {
            return;
        }

        var id = StocksViews.Id("submit", kind);
        await (kind switch
        {
            "buy" => Context.Interaction.RespondWithModalAsync<BuyForm>(id),
            "sell" => Context.Interaction.RespondWithModalAsync<SellForm>(id),
            _ => Context.Interaction.RespondWithModalAsync<PriceForm>(id),
        });
    }

    [ModalInteraction("stocks:submit:*", ignoreGroupNames: true)]
    public async Task SubmitAsync(string kind, NumberForm form)
    {
        if (!AmountParser.TryParse(form.Number, out var number) || number <= 0)
        {
            await RespondAsync($"\"{form.Number}\" isn't a number I understand. Try something like `10`.", ephemeral: true);
            return;
        }

        if (kind == "price")
        {
            if (await IsFinanceAsync())
            {
                var market = await stocks.SetPriceAsync(number);
                var page = StocksViews.Controls(market, stocks.Options,
                    market.Price == number ? $"Price set to {market.Price:N0}." : $"Price set to {market.Price:N0} (kept between the floor and ceiling).");
                await RespondAsync(embed: page.Embed, components: page.Components, ephemeral: true);
            }

            return;
        }

        await DeferAsync(ephemeral: true);
        var result = kind == "buy" ? await stocks.BuyAsync(Context.User.Id, number) : await stocks.RequestCashoutAsync(Context.User.Id, number);
        if (result is { Succeeded: true, Cashout: { } cashout })
        {
            await cards.PostAsync(cashout, Context.Channel, (Context.User as IGuildUser)?.DisplayName ?? Context.User.Username);
        }

        var home = await menu.BuildHomeAsync((IGuildUser)Context.User, (result.Succeeded ? "" : "Not done: ") + result.Message, CancellationToken.None);
        await FollowupAsync(embed: home.Embed, components: home.Components, ephemeral: true);
    }

    [ComponentInteraction("stocks:mine", ignoreGroupNames: true)]
    public async Task MineAsync()
    {
        var page = StocksViews.MyCashoutsPage(await stocks.ListRecentCashoutsAsync(Context.User.Id));
        await RespondAsync(embed: page.Embed, components: page.Components, ephemeral: true);
    }

    [ComponentInteraction("stocks:withdraw", ignoreGroupNames: true)]
    public async Task WithdrawAsync(string[] selected)
    {
        if (!long.TryParse(selected.FirstOrDefault(), out var id))
        {
            return;
        }

        var result = await stocks.WithdrawAsync(id, Context.User.Id);
        var page = StocksViews.MyCashoutsPage(await stocks.ListRecentCashoutsAsync(Context.User.Id));
        await ((SocketMessageComponent)Context.Interaction).UpdateAsync(m =>
        {
            m.Content = (result.Succeeded ? "" : "Couldn't withdraw: ") + result.Message;
            m.Embed = page.Embed;
            m.Components = page.Components;
        });
    }

    [ComponentInteraction("stocks:market", ignoreGroupNames: true)]
    public async Task MarketAsync()
    {
        var wallet = stocks.Wallet;
        await RespondAsync(embed: StocksViews.Market(
            await stocks.GetMarketAsync(),
            await stocks.CountCashoutsAsync(),
            wallet is null ? null : await wallet.GetBalanceAsync(),
            null), ephemeral: true);
    }

    [ComponentInteraction("stocks:queue", ignoreGroupNames: true)]
    public async Task QueueAsync()
    {
        if (await IsFinanceAsync())
        {
            var page = StocksViews.Queue(await stocks.ListOpenCashoutsAsync());
            await RespondAsync(embed: page.Embed, components: page.Components, ephemeral: true, allowedMentions: AllowedMentions.None);
        }
    }

    [ComponentInteraction("stocks:open", ignoreGroupNames: true)]
    public async Task OpenAsync(string[] selected)
    {
        if (!await IsFinanceAsync() || !long.TryParse(selected.FirstOrDefault(), out var id) || await stocks.GetCashoutAsync(id) is not { } cashout)
        {
            return;
        }

        var card = StocksViews.Card(cashout);
        await RespondAsync(embed: card.Embed, components: card.Components, ephemeral: true, allowedMentions: AllowedMentions.None);
    }

    [ComponentInteraction("stocks:controls", ignoreGroupNames: true)]
    public async Task ControlsAsync()
    {
        if (await IsFinanceAsync())
        {
            var page = StocksViews.Controls((await stocks.GetMarketAsync()).State, stocks.Options);
            await RespondAsync(embed: page.Embed, components: page.Components, ephemeral: true);
        }
    }

    [ComponentInteraction("stocks:nudge:*", ignoreGroupNames: true)]
    public async Task NudgeAsync(int bps)
    {
        if (!await IsFinanceAsync())
        {
            return;
        }

        var before = (await stocks.GetMarketAsync()).State.Price;
        var market = await stocks.NudgeAsync(bps);
        var page = StocksViews.Controls(market, stocks.Options, market.Price == before
            ? "The price didn't move: it's at today's limit, the floor or the ceiling."
            : $"Price {before:N0} → {market.Price:N0}.");
        await ((SocketMessageComponent)Context.Interaction).UpdateAsync(m =>
        {
            m.Embed = page.Embed;
            m.Components = page.Components;
        });
    }

    [ComponentInteraction("stocks:approve:*", ignoreGroupNames: true)]
    public async Task ApproveAsync(long id)
    {
        if (await IsFinanceAsync())
        {
            await ReplyAsync(stocks.ApproveAsync(id, Context.User.Id));
        }
    }

    [ComponentInteraction("stocks:paid:*", ignoreGroupNames: true)]
    public async Task PaidAsync(long id)
    {
        if (await IsFinanceAsync())
        {
            await ReplyAsync(stocks.MarkPaidAsync(id, Context.User.Id));
        }
    }

    [ComponentInteraction("stocks:reject:*", ignoreGroupNames: true)]
    public async Task RejectFormAsync(long id)
    {
        if (await IsFinanceAsync())
        {
            await Context.Interaction.RespondWithModalAsync<ReasonForm>(StocksViews.Id("reject-why", id));
        }
    }

    [ModalInteraction("stocks:reject-why:*", ignoreGroupNames: true)]
    public async Task RejectAsync(long id, ReasonForm form)
    {
        if (await IsFinanceAsync())
        {
            await ReplyAsync(stocks.RejectAsync(id, Context.User.Id, form.Reason));
        }
    }

    [ComponentInteraction("stocks:set-cashout-channel", ignoreGroupNames: true)]
    public async Task SetChannelAsync(string[] selected)
    {
        if (await IsServerManagerAsync() && ulong.TryParse(selected.FirstOrDefault(), out var channelId))
        {
            await access.SetCashoutChannelAsync(channelId);
            await RedrawSettingsAsync("Saved. Make sure Finance and the bot can see that channel.");
        }
    }

    [ComponentInteraction("stocks:clear-cashout-channel", ignoreGroupNames: true)]
    public async Task ClearChannelAsync()
    {
        if (await IsServerManagerAsync())
        {
            await access.SetCashoutChannelAsync(0);
            await RedrawSettingsAsync("Cleared.");
        }
    }

    private async Task ReplyAsync(Task<StockResult> action)
    {
        await DeferAsync(ephemeral: true);
        var result = await action;
        await FollowupAsync((result.Succeeded ? "" : "Couldn't do that: ") + result.Message, ephemeral: true, allowedMentions: AllowedMentions.None);
    }

    private async Task RedrawSettingsAsync(string notice)
    {
        var page = StocksViews.Settings(await access.GetCashoutChannelAsync(), notice);
        await ((SocketMessageComponent)Context.Interaction).UpdateAsync(m =>
        {
            m.Embed = page.Embed;
            m.Components = page.Components;
        });
    }

    private async Task<bool> IsFinanceAsync()
    {
        if (Context.User is IGuildUser member && await access.IsFinanceAsync(member))
        {
            return true;
        }

        await RespondAsync("Only Finance or server admins can do that.", ephemeral: true);
        return false;
    }

    private async Task<bool> IsServerManagerAsync()
    {
        if (Context.User is IGuildUser { GuildPermissions.ManageGuild: true })
        {
            return true;
        }

        await RespondAsync("Only people with **Manage Server** can change settings.", ephemeral: true);
        return false;
    }
}
