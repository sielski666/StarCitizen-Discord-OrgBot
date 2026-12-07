namespace OrgBot.Modules.Bonds;

public enum BondStatus
{
    Pending,
    Redeeming,
    Redeemed,
}

/// <summary>An IOU: the org owes <see cref="UserId"/> this much from an earlier payout it couldn't cover.</summary>
public sealed record Bond(long Id, ulong UserId, long Amount, string Source, string Reference, string Description,
    BondStatus Status, DateTimeOffset CreatedAt, DateTimeOffset? RedeemedAt);

public sealed record BondTotals(int Count, long Amount);

public sealed record RedeemResult(bool Succeeded, int Count, long Paid, long StillOwed, string Message);

public sealed record BondDto(string Id, string UserId, long Amount, string Description, string Status, DateTimeOffset CreatedAt)
{
    public static BondDto From(Bond b) => new(b.Id.ToString(), b.UserId.ToString(), b.Amount, b.Description,
        b.Status.ToString().ToLowerInvariant(), b.CreatedAt);
}
