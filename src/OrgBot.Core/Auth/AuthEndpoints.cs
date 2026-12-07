using System.Net;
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
/// When something goes wrong, the app's redirect gets <c>#error=...</c> instead (so the app can say what happened and
/// let the member try again), or, with no app waiting, the browser shows a short page saying what to do.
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
                return Fail(NotConfiguredMessage, StatusCodes.Status503ServiceUnavailable, redirect, settings);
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
                return Fail("Discord sign-in was cancelled or didn't work. Try again.", StatusCodes.Status400BadRequest, RedirectIn(state, dp), options.Value);
            }

            LoginState? login;
            try
            {
                login = JsonSerializer.Deserialize<LoginState>(StateProtector(dp).Unprotect(state));
            }
            catch (CryptographicException)
            {
                return Fail("The sign-in link expired. Try again.", StatusCodes.Status400BadRequest, null, options.Value);
            }

            var cookie = http.Request.Cookies[NonceCookie];
            http.Response.Cookies.Delete(NonceCookie);
            if (login is null || cookie is null ||
                !CryptographicOperations.FixedTimeEquals(Convert.FromHexString(cookie), Convert.FromHexString(login.Nonce)))
            {
                return Fail("This sign-in didn't start here. Try again from the overlay.", StatusCodes.Status400BadRequest, login?.Redirect, options.Value);
            }

            DiscordIdentity identity;
            try
            {
                identity = await discord.GetIdentityAsync(code, ct);
            }
            catch (HttpRequestException e)
            {
                loggers.CreateLogger("OrgBot.Auth").LogWarning(e, "Discord OAuth exchange failed");
                return Fail(
                    "Discord didn't accept the sign-in. Try again. If it keeps happening, the bot's Client Secret or Redirect address is wrong.",
                    StatusCodes.Status502BadGateway, login.Redirect, options.Value);
            }

            var userId = ulong.Parse(identity.Id);
            var guildId = orgGuild.GuildId;
            if (guildId == 0)
            {
                return Fail("The bot isn't in a Discord server yet, or is still connecting. Invite it to the org's server, then try again.",
                    StatusCodes.Status503ServiceUnavailable, login.Redirect, options.Value);
            }

            var member = await orgGuild.GetMemberAsync(userId, ct);
            if (member is null)
            {
                return Fail("You need to be a member of the org's Discord server to sign in.", StatusCodes.Status403Forbidden, login.Redirect, options.Value);
            }

            var displayName = member.DisplayName ?? identity.GlobalName ?? identity.Username;
            var token = tokens.Issue(userId, displayName, guildId);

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

    public const string NotConfiguredMessage =
        "Sign-in isn't set up on this bot yet. The bot's admin needs to set the Discord app's Client ID, Client Secret " +
        "and Redirect address (Auth:ClientId, Auth:ClientSecret, Auth:RedirectUri).";

    /// <summary>
    /// A sign-in that went wrong: back to the app that's waiting (<c>#error=...</c>), or a short page in the browser.
    /// </summary>
    private static IResult Fail(string message, int status, string? redirect, AuthOptions options)
    {
        if (redirect is not null && IsAllowedRedirect(redirect, options))
        {
            return Results.Redirect($"{redirect}#error={Uri.EscapeDataString(message)}");
        }

        var html = $$"""
            <!doctype html><html><head><meta charset="utf-8"><title>Sign-in</title>
            <style>body{background:#0b1118;color:#cfe8f5;font:16px system-ui;display:grid;place-items:center;min-height:100vh;margin:0}
            div{border:1px solid #2bd4ff55;padding:28px 36px;background:#101a24;max-width:560px;line-height:1.5}
            b{display:block;margin-bottom:8px;color:#5ccad6;letter-spacing:.08em;font-size:13px}</style></head>
            <body><div><b>SIGN-IN DIDN'T WORK</b>{{WebUtility.HtmlEncode(message)}}</div></body></html>
            """;
        return Results.Content(html, "text/html; charset=utf-8", statusCode: status);
    }

    /// <summary>The app's redirect inside a login state, if the state is genuine and still valid.</summary>
    private static string? RedirectIn(string? state, IDataProtectionProvider dp)
    {
        if (state is null)
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<LoginState>(StateProtector(dp).Unprotect(state))?.Redirect;
        }
        catch (Exception e) when (e is CryptographicException or JsonException)
        {
            return null;
        }
    }

    public static bool IsAllowedRedirect(string redirect, AuthOptions options) =>
        Uri.TryCreate(redirect, UriKind.Absolute, out _) &&
        options.AllowedAppRedirects.Any(prefix => redirect.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));

    private static ITimeLimitedDataProtector StateProtector(IDataProtectionProvider dp) =>
        dp.CreateProtector("OrgBot.LoginState.v1").ToTimeLimitedDataProtector();

    private sealed record LoginState(string Nonce, string? Redirect);
}
