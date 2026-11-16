using System.Security.Cryptography;
using System.Text;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Crm.Modules.Identity;

public sealed class TokenService(AuthOptions o)
{
    private readonly JsonWebTokenHandler _h = new();
    public SymmetricSecurityKey Key => new(Encoding.UTF8.GetBytes(o.SigningKey));

    /// <summary>Access token: sub, sid, org. Ruxsatlar tokenda YO'Q (3-bosqichda har so'rovda tekshiriladi).</summary>
    public string CreateAccessToken(Guid userId, Guid sessionId, Guid? orgId)
    {
        var claims = new Dictionary<string, object>
        {
            ["sub"] = userId.ToString(),
            ["sid"] = sessionId.ToString(),
            ["jti"] = Guid.NewGuid().ToString(),
        };
        if (orgId is { } org) claims["org"] = org.ToString();
        return _h.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = o.Issuer,
            Audience = o.Audience,
            Claims = claims,
            Expires = DateTime.UtcNow.AddMinutes(o.AccessMinutes),
            SigningCredentials = new SigningCredentials(Key, SecurityAlgorithms.HmacSha256),
        });
    }

    public static (string Token, byte[] Hash) NewRefreshToken()
    {
        var t = Base64Url(RandomNumberGenerator.GetBytes(32));
        return (t, Hash(t));
    }

    public static byte[] Hash(string token) => SHA256.HashData(Encoding.UTF8.GetBytes(token));
    public static string Base64Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
