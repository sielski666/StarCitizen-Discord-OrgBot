using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;
using OrgBot.Abstractions.Discord;
using OrgBot.Abstractions.Security;

namespace OrgBot.Core.Auth;

/// <summary>
/// Reads the member token from <c>Authorization: Bearer</c>, or from <c>?access_token=</c> on WebSocket
/// requests (browsers can't set headers on WebSockets).
/// </summary>
public sealed class MemberAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    MemberTokenService tokens,
    IOrgGuild orgGuild) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "OrgMember";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var token = ReadToken();
        if (token is null)
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        if (!tokens.TryValidate(token, out var member) || member is null)
        {
            return Task.FromResult(AuthenticateResult.Fail("Invalid or expired token"));
        }

        // Signed in through another server (the org has since moved): sign in again here.
        if (member.GuildId != 0 && orgGuild.GuildId is var current and not 0 && member.GuildId != current)
        {
            return Task.FromResult(AuthenticateResult.Fail("Signed in through a different server; sign in again"));
        }

        // If the full member list is cached, reject people who have since left the server.
        if (orgGuild.Guild is { HasAllMembers: true } guild && guild.GetUser(member.UserId) is null)
        {
            return Task.FromResult(AuthenticateResult.Fail("No longer a member of the org's server"));
        }

        var identity = new ClaimsIdentity(
            [
                new Claim(OrgClaims.DiscordUserId, member.UserId.ToString()),
                new Claim(OrgClaims.DisplayName, member.DisplayName),
            ],
            SchemeName);
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName)));
    }

    private string? ReadToken()
    {
        var header = Request.Headers.Authorization.ToString();
        if (header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            return header["Bearer ".Length..].Trim();
        }

        if (Context.WebSockets.IsWebSocketRequest && Request.Query.TryGetValue("access_token", out var fromQuery))
        {
            return fromQuery.ToString();
        }

        return null;
    }
}
