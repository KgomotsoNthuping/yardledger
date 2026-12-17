using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.IdentityModel.Tokens;
using YardLedger.Api.Authentication;

namespace YardLedger.IntegrationTests.Support;

internal static class TestTokens
{
    internal static string SigningKey { get; } = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));

    internal static string Create(Guid owner, string? key = null, bool expired = false, string? subject = null,
        string? additionalSubject = null, string? issuer = null, string? audience = null)
    {
        var now = TimeProvider.System.GetUtcNow().UtcDateTime;
        var claims = new List<Claim> { new("sub", subject ?? owner.ToString()) };
        if (additionalSubject is not null) claims.Add(new Claim("sub", additionalSubject));
        return new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
            issuer ?? AuthSettings.Issuer, audience ?? AuthSettings.Audience,
            claims, now.AddHours(-1),
            expired ? now.AddMinutes(-5) : now.AddHours(1),
            new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key ?? SigningKey)), SecurityAlgorithms.HmacSha256)));
    }
}
