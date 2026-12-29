using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using NSubstitute;
using QuotesApi.Models;
using QuotesApi.Services;

namespace Quotes.Tests.Unit.Services;

public class TokenServiceTests
{
    // base64 of 32 bytes of 0x07; a throw-away test key, never used outside this project
    private const string SigningKey = "BwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwcHBwc=";

    [Fact]
    public void CreateAccessToken_FixedClock_SetsIssuedAtNotBeforeAndExpiryFromTheClock()
    {
        // Arrange
        var now = new DateTimeOffset(2026, 3, 4, 10, 20, 30, TimeSpan.Zero);
        var clock = Substitute.For<IClock>();
        clock.UtcNow.Returns(now);
        var options = Options.Create(new JwtOptions
        {
            Issuer = "QuotesApi", Audience = "QuotesApi.Clients", SigningKey = SigningKey, AccessTokenMinutes = 15,
        });
        var service = new TokenService(options, clock);
        var user = new User { Id = 1, Email = "a@b.test" };

        // Act
        var (token, expiresIn) = service.CreateAccessToken(user);

        // Assert
        var jwt = new JsonWebTokenHandler().ReadJsonWebToken(token);
        jwt.IssuedAt.Should().Be(now.UtcDateTime);
        jwt.ValidFrom.Should().Be(now.UtcDateTime);
        jwt.ValidTo.Should().Be(now.UtcDateTime.AddMinutes(15));
        expiresIn.Should().Be(900);
    }

    [Theory]
    [InlineData(1, 60)]
    [InlineData(15, 900)]
    [InlineData(1440, 86400)]
    public void CreateAccessToken_ConfiguredLifetime_ExpiryAndExpiresInFollowIt(int minutes, int expectedSeconds)
    {
        // Arrange
        var now = new DateTimeOffset(2026, 3, 4, 10, 0, 0, TimeSpan.Zero);
        var clock = Substitute.For<IClock>();
        clock.UtcNow.Returns(now);
        var options = Options.Create(new JwtOptions
        {
            Issuer = "i", Audience = "a", SigningKey = SigningKey, AccessTokenMinutes = minutes,
        });
        var service = new TokenService(options, clock);

        // Act
        var (token, expiresIn) = service.CreateAccessToken(new User { Id = 1, Email = "a@b.test" });

        // Assert
        expiresIn.Should().Be(expectedSeconds);
        new JsonWebTokenHandler().ReadJsonWebToken(token).ValidTo
            .Should().Be(now.UtcDateTime.AddSeconds(expectedSeconds));
    }

    [Fact]
    public void CreateAccessToken_ClockAdvancesBetweenCalls_EachTokenUsesTheClockAtIssuance()
    {
        // Arrange
        var first = new DateTimeOffset(2026, 3, 4, 10, 0, 0, TimeSpan.Zero);
        var second = first.AddHours(5);
        var clock = Substitute.For<IClock>();
        clock.UtcNow.Returns(first, second);
        var options = Options.Create(new JwtOptions
        {
            Issuer = "i", Audience = "a", SigningKey = SigningKey, AccessTokenMinutes = 10,
        });
        var service = new TokenService(options, clock);
        var user = new User { Id = 1, Email = "a@b.test" };

        // Act
        var (firstToken, _) = service.CreateAccessToken(user);
        var (secondToken, _) = service.CreateAccessToken(user);

        // Assert
        var handler = new JsonWebTokenHandler();
        handler.ReadJsonWebToken(firstToken).ValidTo.Should().Be(first.UtcDateTime.AddMinutes(10));
        handler.ReadJsonWebToken(secondToken).ValidTo.Should().Be(second.UtcDateTime.AddMinutes(10));
        _ = clock.Received(2).UtcNow;
    }

    [Fact]
    public void CreateAccessToken_AnyUser_SetsIssuerAudienceSubjectAndEmail()
    {
        // Arrange
        var clock = Substitute.For<IClock>();
        clock.UtcNow.Returns(new DateTimeOffset(2026, 3, 4, 10, 0, 0, TimeSpan.Zero));
        var options = Options.Create(new JwtOptions
        {
            Issuer = "QuotesApi", Audience = "QuotesApi.Clients", SigningKey = SigningKey,
        });
        var service = new TokenService(options, clock);
        var user = new User { Id = 42, Email = "ada@example.test" };

        // Act
        var (token, _) = service.CreateAccessToken(user);

        // Assert
        var jwt = new JsonWebTokenHandler().ReadJsonWebToken(token);
        jwt.Issuer.Should().Be("QuotesApi");
        jwt.Audiences.Should().Equal("QuotesApi.Clients");
        jwt.GetClaim("sub").Value.Should().Be("42");
        jwt.GetClaim("email").Value.Should().Be("ada@example.test");
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void CreateAccessToken_UserPermission_DecidesWhetherWriteScopeIsIssued(bool canEditQuotes, int expectedScopeClaims)
    {
        // Arrange
        var clock = Substitute.For<IClock>();
        clock.UtcNow.Returns(new DateTimeOffset(2026, 3, 4, 10, 0, 0, TimeSpan.Zero));
        var options = Options.Create(new JwtOptions { Issuer = "i", Audience = "a", SigningKey = SigningKey });
        var service = new TokenService(options, clock);
        var user = new User { Id = 1, Email = "a@b.test", CanEditQuotes = canEditQuotes };

        // Act
        var (token, _) = service.CreateAccessToken(user);

        // Assert
        var scopes = new JsonWebTokenHandler().ReadJsonWebToken(token).Claims.Where(c => c.Type == "scope").ToList();
        scopes.Select(c => c.Value).Should().Equal(Enumerable.Repeat("quotes.write", expectedScopeClaims));
    }

    [Fact]
    public void CreateAccessToken_CalledTwiceForTheSameUser_ProducesDistinctTokenIds()
    {
        // Arrange
        var clock = Substitute.For<IClock>();
        clock.UtcNow.Returns(new DateTimeOffset(2026, 3, 4, 10, 0, 0, TimeSpan.Zero));
        var options = Options.Create(new JwtOptions { Issuer = "i", Audience = "a", SigningKey = SigningKey });
        var service = new TokenService(options, clock);
        var user = new User { Id = 1, Email = "a@b.test" };

        // Act
        var (first, _) = service.CreateAccessToken(user);
        var (second, _) = service.CreateAccessToken(user);

        // Assert
        var handler = new JsonWebTokenHandler();
        handler.ReadJsonWebToken(first).Id.Should().NotBe(handler.ReadJsonWebToken(second).Id);
    }

    [Fact]
    public async Task CreateAccessToken_ValidatedWithTheSameKey_IsValid()
    {
        // Arrange
        var clock = Substitute.For<IClock>();
        clock.UtcNow.Returns(DateTimeOffset.UtcNow);
        var options = Options.Create(new JwtOptions { Issuer = "iss", Audience = "aud", SigningKey = SigningKey });
        var service = new TokenService(options, clock);
        var (token, _) = service.CreateAccessToken(new User { Id = 1, Email = "a@b.test" });
        var parameters = new TokenValidationParameters
        {
            ValidIssuer = "iss",
            ValidAudience = "aud",
            IssuerSigningKey = new SymmetricSecurityKey(Convert.FromBase64String(SigningKey)),
            ClockSkew = TimeSpan.Zero,
        };

        // Act
        var result = await new JsonWebTokenHandler().ValidateTokenAsync(token, parameters);

        // Assert
        result.IsValid.Should().BeTrue();
    }

    [Fact]
    public async Task CreateAccessToken_ValidatedWithADifferentKey_IsRejected()
    {
        // Arrange
        var clock = Substitute.For<IClock>();
        clock.UtcNow.Returns(DateTimeOffset.UtcNow);
        var options = Options.Create(new JwtOptions { Issuer = "iss", Audience = "aud", SigningKey = SigningKey });
        var service = new TokenService(options, clock);
        var (token, _) = service.CreateAccessToken(new User { Id = 1, Email = "a@b.test" });
        var parameters = new TokenValidationParameters
        {
            ValidIssuer = "iss",
            ValidAudience = "aud",
            IssuerSigningKey = new SymmetricSecurityKey(new byte[32]),
        };

        // Act
        var result = await new JsonWebTokenHandler().ValidateTokenAsync(token, parameters);

        // Assert
        result.IsValid.Should().BeFalse();
    }

    [Fact]
    public void Ctor_SigningKeyTooShort_ThrowsInvalidOperationException()
    {
        // Arrange
        var clock = Substitute.For<IClock>();
        var options = Options.Create(new JwtOptions
        {
            Issuer = "i", Audience = "a", SigningKey = Convert.ToBase64String(new byte[16]),
        });

        // Act
        var act = () => new TokenService(options, clock);

        // Assert
        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void CreateRefreshToken_Always_ReturnsUrlSafeTokenOf32EncodedBytes()
    {
        // Arrange
        var service = new TokenService(
            Options.Create(new JwtOptions { Issuer = "i", Audience = "a", SigningKey = SigningKey }),
            Substitute.For<IClock>());

        // Act
        var token = service.CreateRefreshToken();

        // Assert
        token.Should().HaveLength(43);
        token.Should().MatchRegex("^[A-Za-z0-9_-]+$");
    }

    [Fact]
    public void CreateRefreshToken_CalledManyTimes_NeverRepeats()
    {
        // Arrange
        var service = new TokenService(
            Options.Create(new JwtOptions { Issuer = "i", Audience = "a", SigningKey = SigningKey }),
            Substitute.For<IClock>());

        // Act
        var tokens = Enumerable.Range(0, 200).Select(_ => service.CreateRefreshToken()).ToList();

        // Assert
        tokens.Should().OnlyHaveUniqueItems();
    }

    [Theory]
    [InlineData("abc", "BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD")]
    [InlineData("", "E3B0C44298FC1C149AFBF4C8996FB92427AE41E4649B934CA495991B7852B855")]
    public void HashRefreshToken_KnownInput_ReturnsUppercaseSha256Hex(string raw, string expectedHash)
    {
        // Arrange
        var service = new TokenService(
            Options.Create(new JwtOptions { Issuer = "i", Audience = "a", SigningKey = SigningKey }),
            Substitute.For<IClock>());

        // Act
        var hash = service.HashRefreshToken(raw);

        // Assert
        hash.Should().Be(expectedHash);
    }

    [Fact]
    public void HashRefreshToken_SameAndDifferentInputs_IsDeterministicAndInputSensitive()
    {
        // Arrange
        var service = new TokenService(
            Options.Create(new JwtOptions { Issuer = "i", Audience = "a", SigningKey = SigningKey }),
            Substitute.For<IClock>());

        // Act
        var first = service.HashRefreshToken("token-one");
        var again = service.HashRefreshToken("token-one");
        var other = service.HashRefreshToken("token-two");

        // Assert
        again.Should().Be(first);
        other.Should().NotBe(first);
        first.Should().NotBe("token-one");
    }
}
