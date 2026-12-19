using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using QuotesApi.Data;
using QuotesApi.Extensions;
using QuotesApi.Models;

namespace QuotesApi.Services;

/// <summary>
/// Database operations for refresh tokens: issue, rotate (with reuse detection) and revoke.
/// Concurrency safety comes from conditional UPDATEs whose affected-row count decides the winner,
/// run inside a transaction whose first statement is a write (SQLite then takes the write lock up front).
/// </summary>
public sealed class RefreshTokenService
{
    private readonly QuotesDbContext _db;
    private readonly ITokenService _tokens;
    private readonly IClock _clock;
    private readonly JwtOptions _options;
    private readonly ILogger<RefreshTokenService> _logger;

    public RefreshTokenService(
        QuotesDbContext db,
        ITokenService tokens,
        IClock clock,
        IOptions<JwtOptions> options,
        ILogger<RefreshTokenService> logger)
    {
        _db = db;
        _tokens = tokens;
        _clock = clock;
        _options = options.Value;
        _logger = logger;
    }

    /// <summary>Starts a new token family (one per login) and returns the raw refresh token.</summary>
    public async Task<string> IssueAsync(User user, CancellationToken ct)
    {
        var raw = _tokens.CreateRefreshToken();

        _db.RefreshTokens.Add(NewRow(_tokens.HashRefreshToken(raw), user.Id, Guid.NewGuid(), _clock.UtcNow.UtcDateTime));
        await _db.SaveChangesAsync(ct);

        return raw;
    }

    /// <summary>
    /// Rotates a refresh token. Returns null for any invalid token (unknown, expired, revoked or reused);
    /// callers must not distinguish the reason to the client.
    /// </summary>
    public async Task<LoginResponse?> RotateAsync(string rawToken, CancellationToken ct)
    {
        // One span around the whole rotation (transaction, compare-and-swap, reads, insert, commit). It is a child of the
        // request span and the parent of the EF Core command spans. Tags: outcome and ids only, never tokens or hashes.
        using var activity = Telemetry.Source.StartActivity("RefreshToken.Rotate");
        try
        {
            return await RotateCoreAsync(rawToken, activity, ct);
        }
        catch
        {
            activity?.SetStatus(ActivityStatusCode.Error); // no exception message or stack: they could carry sensitive text
            throw;
        }
    }

    private async Task<LoginResponse?> RotateCoreAsync(string rawToken, Activity? activity, CancellationToken ct)
    {
        var oldHash = _tokens.HashRefreshToken(rawToken);
        var newRaw = _tokens.CreateRefreshToken();
        var newHash = _tokens.HashRefreshToken(newRaw);
        var now = _clock.UtcNow.UtcDateTime;

        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        // Compare-and-swap: only one caller can flip a live token to revoked.
        var claimed = await _db.RefreshTokens
            .Where(t => t.Token == oldHash)
            .Where(RefreshToken.IsLive(now))
            .ExecuteUpdateAsync(s => s
                .SetProperty(t => t.RevokedAt, now)
                .SetProperty(t => t.ReplacedByToken, newHash), ct);

        if (claimed == 1)
        {
            var old = await _db.RefreshTokens.AsNoTracking().SingleAsync(t => t.Token == oldHash, ct);
            var user = await _db.Users.AsNoTracking().SingleAsync(u => u.Id == old.UserId, ct);

            _db.RefreshTokens.Add(NewRow(newHash, old.UserId, old.FamilyId, now));
            await _db.SaveChangesAsync(ct);

            var (access, expiresIn) = _tokens.CreateAccessToken(user);
            await tx.CommitAsync(ct);

            activity?.SetTag("refresh.outcome", "rotated");
            activity?.SetTag("user.id", old.UserId);
            activity?.SetTag("refresh.family_id", old.FamilyId);

            _logger.LogInformation(
                "Refresh token rotated. FamilyId={FamilyId} UserId={UserId}", old.FamilyId, old.UserId);

            return new LoginResponse(access, newRaw, expiresIn);
        }

        var existing = await _db.RefreshTokens.AsNoTracking()
            .Where(t => t.Token == oldHash)
            .Select(t => new { t.FamilyId, t.UserId, t.ReplacedByToken })
            .SingleOrDefaultAsync(ct);

        // Unknown, expired, or revoked by logout: nothing to change.
        if (existing is null || !RefreshToken.IsReuse(existing.ReplacedByToken))
        {
            activity?.SetTag("refresh.outcome", "invalid");
            return null;
        }

        // A replaced token was presented again (even if it has since expired): treat as leaked.
        var revoked = await _db.RefreshTokens
            .Where(t => t.FamilyId == existing.FamilyId && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, now), ct);

        await tx.CommitAsync(ct);

        activity?.SetTag("refresh.outcome", "reuse_detected");
        activity?.SetTag("user.id", existing.UserId);
        activity?.SetTag("refresh.family_id", existing.FamilyId);
        activity?.SetTag("refresh.revoked_count", revoked);

        _logger.LogWarning(
            "Refresh token reuse detected; token family revoked. FamilyId={FamilyId} UserId={UserId} RevokedCount={RevokedCount}",
            existing.FamilyId, existing.UserId, revoked);

        return null;
    }

    /// <summary>Revokes the supplied token if it is still live. Always succeeds silently.</summary>
    public async Task RevokeAsync(string rawToken, CancellationToken ct)
    {
        var hash = _tokens.HashRefreshToken(rawToken);
        var now = _clock.UtcNow.UtcDateTime;

        await _db.RefreshTokens
            .Where(t => t.Token == hash && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, now), ct);
    }

    private RefreshToken NewRow(string hash, int userId, Guid familyId, DateTime now) => new()
    {
        Token = hash,
        UserId = userId,
        FamilyId = familyId,
        ExpiresAt = now.AddDays(_options.RefreshTokenDays),
    };
}
