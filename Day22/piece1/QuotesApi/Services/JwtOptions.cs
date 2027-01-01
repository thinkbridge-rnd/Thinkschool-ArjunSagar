using System.ComponentModel.DataAnnotations;

namespace QuotesApi.Services;

public sealed class JwtOptions
{
    public const string SectionName = "Jwt";

    [Required]
    public string Issuer { get; init; } = null!;

    [Required]
    public string Audience { get; init; } = null!;

    /// <summary>Base64-encoded HS256 key of at least 256 bits. Supplied via user secrets / environment.</summary>
    [Required]
    public string SigningKey { get; init; } = null!;

    [Range(1, 1440)]
    public int AccessTokenMinutes { get; init; } = 15;

    [Range(1, 90)]
    public int RefreshTokenDays { get; init; } = 7;

    public byte[] GetSigningKeyBytes()
    {
        var buffer = new byte[SigningKey?.Length ?? 0];

        if (SigningKey is not null &&
            Convert.TryFromBase64String(SigningKey, buffer, out var written) &&
            written >= 32)
            return buffer[..written];

        // Deliberately generic: never echo the key itself.
        throw new InvalidOperationException(
            "Jwt:SigningKey must be a base64-encoded value of at least 256 bits (32 bytes).");
    }
}
