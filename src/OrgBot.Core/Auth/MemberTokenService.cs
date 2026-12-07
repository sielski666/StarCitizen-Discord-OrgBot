using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;
using OrgBot.Core.Configuration;

namespace OrgBot.Core.Auth;

public sealed record MemberToken(ulong UserId, string DisplayName, DateTimeOffset ExpiresAt);

/// <summary>
/// Issues and checks the sign-in tokens that web add-ons (the overlay, a dashboard) send as
/// <c>Authorization: Bearer ...</c>. Tokens are encrypted and signed with ASP.NET Core Data Protection,
/// so they can't be read or forged, and they expire on their own.
/// </summary>
public sealed class MemberTokenService
{
    private readonly ITimeLimitedDataProtector _protector;
    private readonly AuthOptions _options;
    private readonly TimeProvider _time;

    public MemberTokenService(IDataProtectionProvider dataProtection, IOptions<AuthOptions> options, TimeProvider time)
    {
        _protector = dataProtection.CreateProtector("OrgBot.MemberToken.v1").ToTimeLimitedDataProtector();
        _options = options.Value;
        _time = time;
    }

    public string Issue(ulong userId, string displayName) =>
        Issue(userId, displayName, _time.GetUtcNow() + _options.TokenLifetime);

    public string Issue(ulong userId, string displayName, DateTimeOffset expiresAt)
    {
        var payload = JsonSerializer.Serialize(new Payload(userId.ToString(), displayName));
        return _protector.Protect(payload, expiresAt);
    }

    public bool TryValidate(string token, out MemberToken? member)
    {
        member = null;
        try
        {
            var json = _protector.Unprotect(token, out var expiresAt);
            var payload = JsonSerializer.Deserialize<Payload>(json);
            if (payload is null || !ulong.TryParse(payload.U, out var userId))
            {
                return false;
            }

            member = new MemberToken(userId, payload.N, expiresAt);
            return true;
        }
        catch (CryptographicException)
        {
            return false; // tampered, expired, or issued with keys we no longer have
        }
    }

    private sealed record Payload(string U, string N);
}
