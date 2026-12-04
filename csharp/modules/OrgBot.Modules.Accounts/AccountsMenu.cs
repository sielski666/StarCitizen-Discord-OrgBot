using Discord;
using OrgBot.Abstractions.Capabilities;
using OrgBot.Abstractions.Ui;

namespace OrgBot.Modules.Accounts;

public sealed class AccountsMenu(AccountsService accounts, AccountsAccess access) : IAddonMenu
{
    public string AddonId => AccountsAccess.AddonId;

    public string Label => "My account";

    public int Order => 5;

    public async Task<MenuPage> BuildAsync(IGuildUser member, CancellationToken cancellationToken) =>
        AccountsViews.Mine(await accounts.GetAsync(member.Id, cancellationToken), await ExtraLinesAsync(member.Id, cancellationToken),
            await access.IsFinanceAsync(member, cancellationToken));

    public async Task<MenuPage> BuildMemberAsync(ulong userId, string? notice, CancellationToken ct) =>
        AccountsViews.Member(await accounts.GetAsync(userId, ct), await ExtraLinesAsync(userId, ct), notice);

    public async Task<MenuPage?> BuildSettingsAsync(IGuildUser admin, CancellationToken cancellationToken) => await BuildSettingsPageAsync(null, cancellationToken);

    public async Task<MenuPage> BuildSettingsPageAsync(string? notice, CancellationToken ct) =>
        AccountsViews.Settings(accounts.Tiers, await access.GetTierRolesAsync(accounts.Tiers, ct), accounts.ReputationPerJob, accounts.ReputationPerLevel, notice);

    /// <summary>Lines from other add-ons (stocks, IOUs...). One failing add-on doesn't break the page.</summary>
    public async Task<IReadOnlyList<SummaryLine>> ExtraLinesAsync(ulong userId, CancellationToken ct)
    {
        var lines = new List<SummaryLine>();
        foreach (var provider in access.SummaryProviders)
        {
            try
            {
                lines.AddRange(await provider.GetLinesAsync(userId, ct));
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                lines.Add(new SummaryLine(provider.ProvidedBy, "Couldn't load right now."));
            }
        }

        return lines;
    }
}
