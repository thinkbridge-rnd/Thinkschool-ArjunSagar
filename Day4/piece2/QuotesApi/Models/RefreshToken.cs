using System.Linq.Expressions;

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

    /// <summary>
    /// A token can be rotated only while it is neither revoked nor expired (expiry instant itself is expired).
    /// An expression, so the very same predicate is translated to SQL by the atomic compare-and-swap
    /// in <c>RefreshTokenService.RotateAsync</c> and can be unit tested without a database.
    /// </summary>
    public static Expression<Func<RefreshToken, bool>> IsLive(DateTime now) =>
        t => t.RevokedAt == null && t.ExpiresAt > now;

    /// <summary>
    /// A token that fails the live check but already has a replacement was rotated earlier and is being
    /// presented again: reuse. Any non-null value counts, even an empty one.
    /// </summary>
    public static bool IsReuse(string? replacedByToken) => replacedByToken is not null;
}
