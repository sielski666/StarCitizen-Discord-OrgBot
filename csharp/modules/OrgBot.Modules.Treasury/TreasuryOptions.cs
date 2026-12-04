namespace OrgBot.Modules.Treasury;

/// <summary><c>Modules:Settings:treasury</c></summary>
public sealed class TreasuryOptions
{
    /// <summary>Role allowed to change the treasury (as well as server administrators). 0 = administrators only.</summary>
    public ulong FinanceRoleId { get; set; }

    /// <summary>Channel where every treasury change is posted. 0 = don't post.</summary>
    public ulong AnnounceChannelId { get; set; }

    /// <summary>Allow withdrawals that take the balance below zero.</summary>
    public bool AllowNegative { get; set; }
}
