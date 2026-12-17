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

    internal static string Create(Guid owner, string? key = null, bool expired = false, string? subject = null)
    {
        var now = TimeProvider.System.GetUtcNow().UtcDateTime;
        return new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
            AuthSettings.Issuer, AuthSettings.Audience,
            [new Claim("sub", subject ?? owner.ToString())], now.AddHours(-1),
            expired ? now.AddMinutes(-5) : now.AddHours(1),
            new SigningCredentials(new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key ?? SigningKey)), SecurityAlgorithms.HmacSha256)));
    }
}
