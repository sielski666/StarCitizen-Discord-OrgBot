namespace OrgBot.Modules.Accounts;

public sealed record AccountEntry(long Id, ulong UserId, string Kind, long CreditsDelta, long ReputationDelta,
    long CreditsAfter, string? Reference, DateTimeOffset CreatedAt);

/// <summary>JSON shape for the overlay. Ids as strings so JavaScript doesn't round them.</summary>
public sealed record AccountDto(string UserId, long Credits, long Reputation, int Level, string Tier, long ReputationToNextLevel);
