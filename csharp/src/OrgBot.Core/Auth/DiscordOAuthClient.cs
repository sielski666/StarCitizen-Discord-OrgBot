using System.Net.Http.Headers;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using OrgBot.Core.Configuration;

namespace OrgBot.Core.Auth;

public sealed record DiscordIdentity(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("username")] string Username,
    [property: JsonPropertyName("global_name")] string? GlobalName);

/// <summary>The two Discord OAuth2 calls the login needs: swap the code for a token, then ask who the user is.</summary>
public sealed class DiscordOAuthClient(HttpClient http, IOptions<AuthOptions> options)
{
    public const string AuthorizeUrl = "https://discord.com/oauth2/authorize";

    public async Task<DiscordIdentity> GetIdentityAsync(string code, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        using var tokenResponse = await http.PostAsync("oauth2/token", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["client_id"] = settings.ClientId,
            ["client_secret"] = settings.ClientSecret,
            ["grant_type"] = "authorization_code",
            ["code"] = code,
            ["redirect_uri"] = settings.RedirectUri,
        }), cancellationToken);
        tokenResponse.EnsureSuccessStatusCode();
        var token = await tokenResponse.Content.ReadFromJsonAsync<TokenResponse>(cancellationToken)
            ?? throw new InvalidOperationException("Empty token response from Discord");

        using var request = new HttpRequestMessage(HttpMethod.Get, "users/@me");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.AccessToken);
        using var userResponse = await http.SendAsync(request, cancellationToken);
        userResponse.EnsureSuccessStatusCode();
        return await userResponse.Content.ReadFromJsonAsync<DiscordIdentity>(cancellationToken)
            ?? throw new InvalidOperationException("Empty user response from Discord");
    }

    private sealed record TokenResponse([property: JsonPropertyName("access_token")] string AccessToken);
}
