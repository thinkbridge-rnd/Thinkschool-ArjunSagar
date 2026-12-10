using QuotesApi.Services;

namespace Quotes.Tests.Unit.Services;

public class JwtOptionsTests
{
    [Theory]
    [InlineData(32)]
    [InlineData(64)]
    public void GetSigningKeyBytes_KeyOfAtLeast256Bits_ReturnsTheDecodedBytes(int byteCount)
    {
        // Arrange
        var key = Enumerable.Range(0, byteCount).Select(i => (byte)i).ToArray();
        var options = new JwtOptions { SigningKey = Convert.ToBase64String(key) };

        // Act
        var bytes = options.GetSigningKeyBytes();

        // Assert
        bytes.Should().Equal(key);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not base64 !!")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA==")] // decodes to 31 bytes
    public void GetSigningKeyBytes_MissingMalformedOrShortKey_ThrowsWithoutEchoingTheKey(string? signingKey)
    {
        // Arrange
        var options = new JwtOptions { SigningKey = signingKey! };

        // Act
        var act = () => options.GetSigningKeyBytes();

        // Assert
        var exception = act.Should().Throw<InvalidOperationException>().Which;
        if (!string.IsNullOrEmpty(signingKey))
            exception.Message.Should().NotContain(signingKey);
    }

    [Fact]
    public void Defaults_NewInstance_Use15MinuteAccessAnd7DayRefreshLifetimes()
    {
        // Arrange
        // (no configuration supplied)

        // Act
        var options = new JwtOptions();

        // Assert
        options.AccessTokenMinutes.Should().Be(15);
        options.RefreshTokenDays.Should().Be(7);
    }
}
