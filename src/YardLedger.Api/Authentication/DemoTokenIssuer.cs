using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.Tokens;

namespace YardLedger.Api.Authentication;

public static class DemoTokenIssuer
{
    public static string Create(Guid landlordId, string signingKey, TimeProvider clock)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(landlordId, Guid.Empty);
        var now = clock.GetUtcNow().UtcDateTime;
        return new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
            AuthSettings.Issuer, AuthSettings.Audience, [new Claim("sub", landlordId.ToString())],
            now, now.AddHours(1), new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey)), SecurityAlgorithms.HmacSha256)));
    }
}
