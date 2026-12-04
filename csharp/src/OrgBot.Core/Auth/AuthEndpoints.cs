using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;
using OrgBot.Abstractions.Discord;
using OrgBot.Abstractions.Security;
using OrgBot.Core.Configuration;

namespace OrgBot.Core.Auth;

/// <summary>
/// "Log in with Discord" for web add-ons.
/// <list type="number">
/// <item>The app opens <c>/auth/login?redirect=http://127.0.0.1:PORT/done</c> in the browser.</item>
/// <item>Discord asks the member to approve (scope <c>identify</c> only: no access to their messages or servers).</item>
/// <item><c>/auth/callback</c> checks they are in the org's server and sends them to the redirect with <c>#token=...</c>.</item>
/// </list>
/// </summary>
public static class AuthEndpoints
{
    private const string NonceCookie = "orgbot_login";

    public static IEndpointRouteBuilder MapAuthEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/auth").WithTags("auth");

        group.MapGet("/login", (string? redirect, HttpContext http, IOptions<AuthOptions> options, IDataProtectionProvider dp) =>
        {
            var settings = options.Value;
            if (!settings.IsConfigured)
            {
                return Results.Problem("Login is not configured. Set Auth:ClientId, Auth:ClientSecret and Auth:RedirectUri.", statusCode: 503);
            }

            if (redirect is not null && !IsAllowedRedirect(redirect, settings))
            {
                return Results.BadRequest("That redirect address is not allowed.");
            }

            var nonce = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
            http.Response.Cookies.Append(NonceCookie, nonce, new CookieOptions
            {
                HttpOnly = true,
                Secure = http.Request.IsHttps,
                SameSite = SameSiteMode.Lax,
                MaxAge = TimeSpan.FromMinutes(10),
            });

            var state = StateProtector(dp).Protect(JsonSerializer.Serialize(new LoginState(nonce, redirect)), TimeSpan.FromMinutes(10));
            var url = $"{DiscordOAuthClient.AuthorizeUrl}?response_type=code&scope=identify&prompt=none" +
                      $"&client_id={Uri.EscapeDataString(settings.ClientId)}" +
                      $"&redirect_uri={Uri.EscapeDataString(settings.RedirectUri)}" +
                      $"&state={Uri.EscapeDataString(state)}";
            return Results.Redirect(url);
        });

        group.MapGet("/callback", async (
            string? code, string? state, string? error, HttpContext http,
            IDataProtectionProvider dp, DiscordOAuthClient discord, IOrgGuild orgGuild, MemberTokenService tokens,
            IOptions<AuthOptions> options, ILoggerFactory loggers, CancellationToken ct) =>
        {
            if (error is not null || code is null || state is null)
            {
                return Results.BadRequest("Discord login was cancelled or failed.");
            }

            LoginState? login;
            try
            {
                login = JsonSerializer.Deserialize<LoginState>(StateProtector(dp).Unprotect(state));
            }
            catch (CryptographicException)
            {
                return Results.BadRequest("Login link expired. Please try again.");
            }

            var cookie = http.Request.Cookies[NonceCookie];
            http.Response.Cookies.Delete(NonceCookie);
            if (login is null || cookie is null ||
                !CryptographicOperations.FixedTimeEquals(Convert.FromHexString(cookie), Convert.FromHexString(login.Nonce)))
            {
                return Results.BadRequest("Login session did not match. Please try again from the app.");
            }

            DiscordIdentity identity;
            try
            {
                identity = await discord.GetIdentityAsync(code, ct);
            }
            catch (HttpRequestException e)
            {
                loggers.CreateLogger("OrgBot.Auth").LogWarning(e, "Discord OAuth exchange failed");
                return Results.Problem("Discord did not accept the login. Please try again.", statusCode: 502);
            }

            var userId = ulong.Parse(identity.Id);
            var member = await orgGuild.GetMemberAsync(userId, ct);
            if (member is null)
            {
                return Results.Problem("You need to be a member of the org's Discord server to sign in.", statusCode: 403);
            }

            var displayName = member.DisplayName ?? identity.GlobalName ?? identity.Username;
            var token = tokens.Issue(userId, displayName);

            // Re-check: options may have changed since the login started.
            if (login.Redirect is not null && IsAllowedRedirect(login.Redirect, options.Value))
            {
                return Results.Redirect($"{login.Redirect}#token={Uri.EscapeDataString(token)}");
            }

            return Results.Ok(new { token, user = new { id = identity.Id, name = displayName } });
        });

        group.MapGet("/me", (HttpContext http) => Results.Ok(new
        {
            id = http.User.GetDiscordUserId().ToString(),
            name = http.User.FindFirst(OrgClaims.DisplayName)?.Value,
        })).RequireAuthorization(OrgPolicies.Member);

        return endpoints;
    }

    public static bool IsAllowedRedirect(string redirect, AuthOptions options) =>
        Uri.TryCreate(redirect, UriKind.Absolute, out _) &&
        options.AllowedAppRedirects.Any(prefix => redirect.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));

    private static ITimeLimitedDataProtector StateProtector(IDataProtectionProvider dp) =>
        dp.CreateProtector("OrgBot.LoginState.v1").ToTimeLimitedDataProtector();

    private sealed record LoginState(string Nonce, string? Redirect);
}
