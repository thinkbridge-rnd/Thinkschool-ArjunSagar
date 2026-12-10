namespace QuotesApi.Models;

/// <summary>
/// A server-side refresh token record. Only the SHA-256 hash of the token is stored.
/// Rows are single-use: rotating a token revokes it and links it to its replacement.
/// All tokens issued from one login share a <see cref="FamilyId"/>.
/// </summary>
public class RefreshToken
{
    public int Id { get; set; }

    /// <summary>SHA-256 (hex) of the raw refresh token.</summary>
    public string Token { get; set; } = null!;

    public Guid FamilyId { get; set; }

    public int UserId { get; set; }

    public DateTime ExpiresAt { get; set; }

    public DateTime? RevokedAt { get; set; }

    /// <summary>Hash of the token that replaced this one; set only when rotated.</summary>
    public string? ReplacedByToken { get; set; }
}
