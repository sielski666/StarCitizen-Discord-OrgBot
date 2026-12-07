using System.Security.Claims;

namespace OrgBot.Abstractions.Security;

/// <summary>Authorization policy names the core registers for web endpoints.</summary>
public static class OrgPolicies
{
    /// <summary>A Discord user who signed in through the core's login and is a member of the org's server.</summary>
    public const string Member = "OrgMember";
}

/// <summary>Claim types on a signed-in member.</summary>
public static class OrgClaims
{
    public const string DiscordUserId = ClaimTypes.NameIdentifier;
    public const string DisplayName = ClaimTypes.Name;
}

public static class ClaimsPrincipalExtensions
{
    /// <summary>The signed-in member's Discord user id.</summary>
    public static ulong GetDiscordUserId(this ClaimsPrincipal user)
    {
        var raw = user.FindFirstValue(OrgClaims.DiscordUserId);
        return ulong.TryParse(raw, out var id)
            ? id
            : throw new InvalidOperationException("The request has no signed-in Discord member.");
    }
}
