using Discord;
using OrgBot.Abstractions.Capabilities;
using OrgBot.Abstractions.Settings;

namespace OrgBot.Modules.Stocks;

/// <summary>Who counts as Finance here, and where cash-out requests are posted.</summary>
public sealed class StocksAccess(IAddonSettings settings, IAddonServices addons)
{
    public const string AddonId = "stocks";
    public const string CashoutChannelKey = "cashout-channel";

    public Task<ulong> GetCashoutChannelAsync(CancellationToken ct = default) => settings.GetIdAsync(AddonId, CashoutChannelKey, ct);

    public Task SetCashoutChannelAsync(ulong channelId, CancellationToken ct = default) => settings.SetIdAsync(AddonId, CashoutChannelKey, channelId, ct);

    /// <summary>Finance (from the Treasury feature), or server admins.</summary>
    public async Task<bool> IsFinanceAsync(IGuildUser member, CancellationToken ct = default) =>
        member.GuildPermissions.Administrator || member.GuildPermissions.ManageGuild ||
        (addons.GetActive<IOrgWallet>() is { } wallet && await wallet.IsFinanceAsync(member, ct));
}
