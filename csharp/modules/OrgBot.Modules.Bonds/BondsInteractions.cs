using Discord;
using Discord.Interactions;
using Discord.WebSocket;

namespace OrgBot.Modules.Bonds;

/// <summary>Every IOU button.</summary>
public sealed class BondsInteractions(BondsService bonds, BondsMenu menu) : InteractionModuleBase<SocketInteractionContext>
{
    [ComponentInteraction("bonds:redeem", ignoreGroupNames: true)]
    public async Task RedeemAsync()
    {
        await DeferAsync(ephemeral: true);
        var result = await bonds.RedeemForMemberAsync(Context.User.Id, Context.User.Id);
        await RedrawAsync(result.Message);
    }

    [ComponentInteraction("bonds:redeem-all", ignoreGroupNames: true)]
    public async Task RedeemAllAsync()
    {
        if (!await IsFinanceAsync())
        {
            return;
        }

        await DeferAsync(ephemeral: true);
        var result = await bonds.RedeemOldestAsync(Context.User.Id);
        await RedrawAsync(result.Message);
    }

    [ComponentInteraction("bonds:list", ignoreGroupNames: true)]
    public async Task ListAsync()
    {
        if (await IsFinanceAsync())
        {
            await RespondAsync(BondsViews.List(await bonds.ListPendingAsync(null, 25)), ephemeral: true, allowedMentions: AllowedMentions.None);
        }
    }

    private async Task RedrawAsync(string notice)
    {
        var page = await menu.BuildHomeAsync((IGuildUser)Context.User, notice, CancellationToken.None);
        await ((SocketMessageComponent)Context.Interaction).ModifyOriginalResponseAsync(m =>
        {
            m.Embed = page.Embed;
            m.Components = page.Components;
            m.AllowedMentions = AllowedMentions.None;
        });
    }

    private async Task<bool> IsFinanceAsync()
    {
        if (Context.User is IGuildUser member && bonds.Wallet is { } wallet && await wallet.IsFinanceAsync(member))
        {
            return true;
        }

        await RespondAsync("Only Finance or server admins can do that.", ephemeral: true);
        return false;
    }
}
