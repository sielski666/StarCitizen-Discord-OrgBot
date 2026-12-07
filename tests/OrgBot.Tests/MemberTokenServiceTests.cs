using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;
using OrgBot.Core.Auth;
using OrgBot.Core.Configuration;

namespace OrgBot.Tests;

public class MemberTokenServiceTests
{
    private static MemberTokenService Create(IDataProtectionProvider? provider = null) =>
        new(provider ?? new EphemeralDataProtectionProvider(), Options.Create(new AuthOptions()), TimeProvider.System);

    [Fact]
    public void Issued_token_round_trips()
    {
        var tokens = Create();
        var token = tokens.Issue(123456789012345678UL, "Vex");

        Assert.True(tokens.TryValidate(token, out var member));
        Assert.Equal(123456789012345678UL, member!.UserId);
        Assert.Equal("Vex", member.DisplayName);
        Assert.True(member.ExpiresAt > DateTimeOffset.UtcNow.AddDays(6));
    }

    [Fact]
    public void Expired_token_is_rejected()
    {
        var tokens = Create();
        var token = tokens.Issue(1, "Vex", DateTimeOffset.UtcNow.AddMinutes(-1));
        Assert.False(tokens.TryValidate(token, out _));
    }

    [Fact]
    public void Tampered_or_foreign_token_is_rejected()
    {
        var tokens = Create();
        var token = tokens.Issue(1, "Vex");

        Assert.False(tokens.TryValidate(token[..^4] + "AAAA", out _));
        Assert.False(tokens.TryValidate("not-a-token", out _));
        Assert.False(Create().TryValidate(token, out _)); // different keys, e.g. another bot install
    }

    [Theory]
    [InlineData("http://127.0.0.1:47823/done", true)]
    [InlineData("http://localhost:1420/", true)]
    [InlineData("https://evil.example.com/steal", false)]
    [InlineData("http://127.0.0.1.evil.example.com/", false)]
    [InlineData("not a url", false)]
    public void Only_loopback_redirects_are_allowed_by_default(string redirect, bool allowed)
    {
        Assert.Equal(allowed, AuthEndpoints.IsAllowedRedirect(redirect, new AuthOptions()));
    }
}
