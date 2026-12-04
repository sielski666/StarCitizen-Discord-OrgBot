using Discord;
using Discord.WebSocket;
using Microsoft.Extensions.Logging;
using OrgBot.Abstractions.Events;

namespace OrgBot.Modules.Stocks;

/// <summary>Posts cash-out cards (with a thread for the member and Finance to talk) and keeps them current.</summary>
public sealed class CashoutCards(DiscordSocketClient client, StocksService stocks, StocksAccess access, IOrgEventBus events, ILogger<CashoutCards> logger)
{
    public IDisposable Start() => events.Subscribe((orgEvent, ct) =>
    {
        if (orgEvent.Data is CashoutDto dto && long.TryParse(dto.Id, out var id))
        {
            _ = Task.Run(() => RefreshAsync(id));
        }

        return Task.CompletedTask;
    }, "stocks.cashout");

    public async Task PostAsync(Cashout cashout, IMessageChannel fallback, string memberName)
    {
        var channelId = await access.GetCashoutChannelAsync();
        var channel = channelId != 0 && client.GetChannel(channelId) is IMessageChannel configured ? configured : fallback;
        var card = StocksViews.Card(cashout);
        var message = await channel.SendMessageAsync(embed: card.Embed, components: card.Components, allowedMentions: AllowedMentions.None);
        await stocks.SetCashoutCardAsync(cashout.Id, channel.Id, message.Id);
        if (channel is ITextChannel text)
        {
            try
            {
                var thread = await text.CreateThreadAsync($"Cash-out #{cashout.Id} · {memberName}", ThreadType.PublicThread,
                    ThreadArchiveDuration.OneDay, message);
                await thread.SendMessageAsync($"<@{cashout.UserId}>, Finance will arrange your **{cashout.Payout:N0} aUEC** here.",
                    allowedMentions: new AllowedMentions { UserIds = [cashout.UserId] });
            }
            catch (Exception e)
            {
                logger.LogInformation(e, "No thread for cash-out {Id} (the bot may lack Create Public Threads)", cashout.Id);
            }
        }
    }

    public async Task RefreshAsync(long id)
    {
        try
        {
            if (await stocks.GetCashoutAsync(id) is not { CardMessageId: > 0 } cashout ||
                client.GetChannel(cashout.CardChannelId) is not IMessageChannel channel ||
                await channel.GetMessageAsync(cashout.CardMessageId) is not IUserMessage message)
            {
                return;
            }

            var card = StocksViews.Card(cashout);
            await message.ModifyAsync(m =>
            {
                m.Embed = card.Embed;
                m.Components = card.Components;
                m.AllowedMentions = AllowedMentions.None;
            });
        }
        catch (Exception e)
        {
            logger.LogWarning(e, "Could not update cash-out card {Id}", id);
        }
    }
}
