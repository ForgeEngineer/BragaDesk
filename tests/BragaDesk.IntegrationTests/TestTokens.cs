using System.Security.Claims;
using System.Text;
using BragaDesk.API.Security;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace BragaDesk.IntegrationTests;

/// <summary>Mints access tokens the way the API will in batch 3 (HS256, sub/email/accountId/role).</summary>
internal static class TestTokens
{
    public static string For(Guid? accountId, string signingKey = BragaDeskApiFactory.SigningKey)
    {
        var claims = new List<Claim>
        {
            new(AppClaimTypes.UserId, Guid.CreateVersion7().ToString()),
            new(AppClaimTypes.Email, "owner@example.test"),
            new(AppClaimTypes.Role, "Owner"),
        };
        if (accountId is { } id)
        {
            claims.Add(new Claim(AppClaimTypes.AccountId, id.ToString()));
        }

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = BragaDeskApiFactory.Issuer,
            Audience = BragaDeskApiFactory.Audience,
            Subject = new ClaimsIdentity(claims),
            Expires = DateTime.UtcNow.AddMinutes(15),
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(signingKey)),
                SecurityAlgorithms.HmacSha256),
        };

        return new JsonWebTokenHandler().CreateToken(descriptor);
    }
}
