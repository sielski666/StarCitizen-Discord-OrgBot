namespace OrgBot.Abstractions.Capabilities;

/// <summary>
/// Adds lines to a member's "My account" page (for example their stocks or IOUs). Any add-on can provide one;
/// the accounts add-on shows the lines of every switched-on provider.
/// </summary>
public interface IAccountSummary : IAddonCapability
{
    /// <summary>Lower comes first.</summary>
    int Order => 100;

    Task<IReadOnlyList<SummaryLine>> GetLinesAsync(ulong userId, CancellationToken cancellationToken = default);
}

public sealed record SummaryLine(string Label, string Value);
