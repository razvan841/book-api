using System.Security.Claims;
using System.Text;
using BookApi.Data;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace BookApi.Auth;

public record TokenResponse(string AccessToken, DateTimeOffset ExpiresAt);

public class TokenService
{
    private const string Issuer = "book-api";
    private const int MinimumKeyBytes = 32;
    private static readonly TimeSpan Lifetime = TimeSpan.FromHours(1);

    private readonly SymmetricSecurityKey _key;

    public TokenService(string signingKey)
    {
        var bytes = Encoding.UTF8.GetBytes(signingKey);
        if (bytes.Length < MinimumKeyBytes)
        {
            throw new InvalidOperationException($"Setting 'Jwt:SigningKey' must be at least {MinimumKeyBytes} characters long.");
        }

        _key = new SymmetricSecurityKey(bytes);
    }

    public TokenResponse Create(User user)
    {
        var now = DateTimeOffset.UtcNow;
        var expiresAt = now + Lifetime;

        var handler = new JsonWebTokenHandler { SetDefaultTimesOnTokenCreation = false };
        var token = handler.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = Issuer,
            IssuedAt = now.UtcDateTime,
            Expires = expiresAt.UtcDateTime,
            Subject = new ClaimsIdentity([new Claim(JwtRegisteredClaimNames.Sub, user.Id.ToString())]),
            SigningCredentials = new SigningCredentials(_key, SecurityAlgorithms.HmacSha256)
        });

        return new TokenResponse(token, expiresAt);
    }

    public TokenValidationParameters ValidationParameters => new()
    {
        ValidIssuer = Issuer,
        ValidAudience = Issuer,
        IssuerSigningKey = _key,
        ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
        ClockSkew = TimeSpan.Zero
    };
}
