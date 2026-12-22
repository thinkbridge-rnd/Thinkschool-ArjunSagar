using QuotesApi.Models;

namespace Quotes.Tests.Unit.Models;

/// <summary>
/// Pure decision logic behind refresh-token rotation. The atomic compare-and-swap, the transaction and the
/// family-wide revocation are database behaviour and stay covered by the API integration tests.
/// </summary>
public class RefreshTokenTests
{
    [Theory]
    [InlineData(3600, false, true)]
    [InlineData(1, false, true)]
    [InlineData(0, false, false)]   // the expiry instant itself is already expired
    [InlineData(-1, false, false)]
    [InlineData(3600, true, false)] // revoked beats not-yet-expired
    [InlineData(-3600, true, false)]
    public void IsLive_ExpiryAndRevocationCombinations_ReturnsExpected(int expiresInSeconds, bool revoked, bool expected)
    {
        // Arrange
        var now = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        var token = new RefreshToken
        {
            ExpiresAt = now.AddSeconds(expiresInSeconds),
            RevokedAt = revoked ? now.AddMinutes(-5) : null,
        };

        // Act
        var live = RefreshToken.IsLive(now).Compile()(token);

        // Assert
        live.Should().Be(expected);
    }

    [Fact]
    public void IsLive_ExpiresOneTickAfterNow_ReturnsTrue()
    {
        // Arrange
        var now = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        var token = new RefreshToken { ExpiresAt = now.AddTicks(1) };

        // Act
        var live = RefreshToken.IsLive(now).Compile()(token);

        // Assert
        live.Should().BeTrue();
    }

    [Fact]
    public void IsLive_SameTokenEvaluatedAtLaterInstant_BecomesExpired()
    {
        // Arrange
        var issuedAt = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
        var token = new RefreshToken { ExpiresAt = issuedAt.AddDays(7) };

        // Act
        var liveOnDaySix = RefreshToken.IsLive(issuedAt.AddDays(6)).Compile()(token);
        var liveOnDaySeven = RefreshToken.IsLive(issuedAt.AddDays(7)).Compile()(token);

        // Assert
        liveOnDaySix.Should().BeTrue();
        liveOnDaySeven.Should().BeFalse();
    }

    [Theory]
    [InlineData(null, false)]   // never rotated (unknown, expired or logged out): not a reuse
    [InlineData("", true)]      // original check was `ReplacedByToken is null`, so even "" counts as replaced
    [InlineData("ABCDEF0123", true)]
    public void IsReuse_ReplacementHash_ReturnsTrueOnlyWhenNotNull(string? replacedByToken, bool expected)
    {
        // Arrange
        // (replacement hash comes from InlineData)

        // Act
        var reuse = RefreshToken.IsReuse(replacedByToken);

        // Assert
        reuse.Should().Be(expected);
    }
}
