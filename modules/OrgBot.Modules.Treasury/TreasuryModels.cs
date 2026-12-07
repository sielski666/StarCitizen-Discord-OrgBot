namespace OrgBot.Modules.Treasury;

public enum TreasuryEntryKind
{
    Set,
    Deposit,
    Withdraw,
    Payout,
}

public sealed record TreasuryStatus(long Balance, ulong? UpdatedBy, DateTimeOffset? UpdatedAt);

public sealed record TreasuryEntry(
    long Id, TreasuryEntryKind Kind, long Delta, long BalanceAfter, ulong Actor, string? Note, DateTimeOffset CreatedAt);

/// <summary>What a member has been paid by the org.</summary>
public sealed record MemberEarnings(long Total, IReadOnlyList<MemberPayout> Recent);

public sealed record MemberPayout(long Amount, string Source, string Reference, string? Description, DateTimeOffset PaidAt);

/// <summary>The stored balance against the one the history adds up to.</summary>
public sealed record TreasuryReconcile(long Stored, long FromHistory, DateTimeOffset? LastCorrected)
{
    public long Difference => Stored - FromHistory;
}

public enum TreasuryOutcome
{
    Ok,
    InvalidAmount,
    InsufficientFunds,
}

public sealed record TreasuryResult(TreasuryOutcome Outcome, TreasuryEntry? Entry, string Message)
{
    public bool Succeeded => Outcome == TreasuryOutcome.Ok;
}

// JSON shapes (ids as strings so JavaScript doesn't round them).

public sealed record TreasuryStatusDto(long Balance, string? UpdatedBy, DateTimeOffset? UpdatedAt)
{
    public static TreasuryStatusDto From(TreasuryStatus s) => new(s.Balance, s.UpdatedBy?.ToString(), s.UpdatedAt);
}

public sealed record TreasuryEntryDto(string Id, string Kind, long Delta, long BalanceAfter, string Actor, string? Note, DateTimeOffset CreatedAt)
{
    public static TreasuryEntryDto From(TreasuryEntry e) => new(
        e.Id.ToString(), e.Kind.ToString().ToLowerInvariant(), e.Delta, e.BalanceAfter, e.Actor.ToString(), e.Note, e.CreatedAt);
}
