using Discord;
using OrgBot.Abstractions.Ui;

namespace OrgBot.Modules.Bonds;

public sealed class BondsMenu(BondsService bonds) : IAddonMenu
{
    public string AddonId => BondsViews.AddonId;

    public string Label => "IOUs";

    public int Order => 25;

    public Task<MenuPage> BuildAsync(IGuildUser member, CancellationToken cancellationToken) => BuildHomeAsync(member, null, cancellationToken);

    public async Task<MenuPage> BuildHomeAsync(IGuildUser member, string? notice, CancellationToken ct)
    {
        var wallet = bonds.Wallet;
        var isFinance = wallet is not null && await wallet.IsFinanceAsync(member, ct);
        return BondsViews.Home(
            await bonds.TotalsAsync(member.Id, ct),
            await bonds.ListPendingAsync(member.Id, 10, ct),
            wallet is null ? null : await wallet.GetBalanceAsync(ct),
            isFinance ? await bonds.TotalsAsync(null, ct) : null,
            notice);
    }
}
