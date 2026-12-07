using OrgBot.Abstractions.Capabilities;

namespace OrgBot.Modules.Accounts;

/// <summary><c>Modules:Settings:accounts</c> in appsettings. Tier roles are picked by admins from the button menu.</summary>
public sealed class AccountsOptions
{
    /// <summary>Reputation each crew member gets when a job they worked is paid.</summary>
    public int ReputationPerJob { get; set; } = 10;

    /// <summary>Reputation needed per level (level = reputation ÷ this).</summary>
    public int ReputationPerLevel { get; set; } = 100;

    /// <summary>Send members a private message when they level up.</summary>
    public bool MessageOnLevelUp { get; set; } = true;

    /// <summary>Tiers by minimum level. A level 0 tier is added if missing.</summary>
    public List<TierOption> Tiers { get; set; } = [];

    public IReadOnlyList<AccountTier> ResolveTiers()
    {
        var tiers = (Tiers.Count == 0 ? DefaultTiers : Tiers)
            .Where(t => t.Level >= 0 && !string.IsNullOrWhiteSpace(t.Name))
            .GroupBy(t => t.Level).Select(g => g.First())
            .Select(t => new AccountTier(t.Level, string.IsNullOrWhiteSpace(t.Emoji) ? "⭐" : t.Emoji.Trim(), t.Name.Trim()))
            .OrderBy(t => t.Level)
            .ToList();
        if (tiers.Count == 0 || tiers[0].Level != 0)
        {
            tiers.Insert(0, new AccountTier(0, "🟩", "Open"));
        }

        return tiers;
    }

    public static readonly IReadOnlyList<TierOption> DefaultTiers =
    [
        new() { Level = 0, Emoji = "🟩", Name = "Open" },
        new() { Level = 5, Emoji = "🟦", Name = "Contractor" },
        new() { Level = 10, Emoji = "🟪", Name = "Specialist" },
        new() { Level = 20, Emoji = "🟥", Name = "Elite" },
    ];
}

public sealed class TierOption
{
    public int Level { get; set; }

    public string Emoji { get; set; } = "";

    public string Name { get; set; } = "";
}
