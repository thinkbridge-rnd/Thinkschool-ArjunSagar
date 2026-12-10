using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using QuotesApi.Authorization;
using QuotesApi.Models;

namespace QuotesApi.Services;

public interface ITokenService
{
    (string Token, int ExpiresInSeconds) CreateAccessToken(User user);

    /// <summary>Cryptographically random opaque token. Only its hash is ever stored.</summary>
    string CreateRefreshToken();

    /// <summary>SHA-256 (hex) of a raw refresh token, as stored in the database.</summary>
    string HashRefreshToken(string rawToken);
}

public sealed class TokenService : ITokenService
{
    private readonly JwtOptions _options;
    private readonly IClock _clock;
    private readonly SigningCredentials _credentials;

    public TokenService(IOptions<JwtOptions> options, IClock clock)
    {
        _options = options.Value;
        _clock = clock;
        _credentials = new SigningCredentials(
            new SymmetricSecurityKey(_options.GetSigningKeyBytes()),
            SecurityAlgorithms.HmacSha256);
    }

    public (string Token, int ExpiresInSeconds) CreateAccessToken(User user)
    {
        var now = _clock.UtcNow.UtcDateTime;
        var lifetime = TimeSpan.FromMinutes(_options.AccessTokenMinutes);

        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new(JwtRegisteredClaimNames.Email, user.Email),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")),
        };

        // Permission is read from the user row on every issuance (login and refresh), so a
        // revoked permission disappears from the next access token. Only permitted users get it.
        if (user.CanEditQuotes)
            claims.Add(new Claim(Scopes.ClaimType, Scopes.QuotesWrite));

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = _options.Issuer,
            Audience = _options.Audience,
            IssuedAt = now,
            NotBefore = now,
            Expires = now.Add(lifetime),
            SigningCredentials = _credentials,
            Subject = new ClaimsIdentity(claims)
        };

        var token = new JsonWebTokenHandler().CreateToken(descriptor);
        return (token, (int)lifetime.TotalSeconds);
    }

    public string CreateRefreshToken() =>
        Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(32));

    public string HashRefreshToken(string rawToken) =>
        Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(rawToken)));
}
