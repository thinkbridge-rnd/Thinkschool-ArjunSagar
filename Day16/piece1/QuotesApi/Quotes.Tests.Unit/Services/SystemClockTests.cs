using QuotesApi.Services;

namespace Quotes.Tests.Unit.Services;

public class SystemClockTests
{
    [Fact]
    public void UtcNow_WhenRead_ReturnsAnInstantBetweenTwoRealUtcReadings()
    {
        // Arrange
        var clock = new SystemClock();
        var before = DateTimeOffset.UtcNow;

        // Act
        var now = clock.UtcNow;

        // Assert
        var after = DateTimeOffset.UtcNow;
        now.Should().BeOnOrAfter(before).And.BeOnOrBefore(after);
    }

    [Fact]
    public void UtcNow_WhenRead_HasZeroOffset()
    {
        // Arrange
        var clock = new SystemClock();

        // Act
        var now = clock.UtcNow;

        // Assert
        now.Offset.Should().Be(TimeSpan.Zero);
    }
}
