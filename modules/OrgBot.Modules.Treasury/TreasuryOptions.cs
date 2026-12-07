namespace OrgBot.Modules.Treasury;

/// <summary>
/// <c>Modules:Settings:treasury</c> in appsettings. Day-to-day settings (Finance role, announcement channel)
/// are chosen by admins from the button menu instead.
/// </summary>
public sealed class TreasuryOptions
{
    /// <summary>Allow withdrawals and payouts that take the balance below zero.</summary>
    public bool AllowNegative { get; set; }
}
