using System.Security.Claims;
using QuotesApi.Authorization;
using QuotesApi.Models;
using QuotesApi.Services;

namespace Quotes.Tests.Unit.Authorization;

public class QuoteOwnersTests
{
    private const string TenantId = "11111111-2222-3333-4444-555555555555";
    private const string EntraIssuer = $"https://login.microsoftonline.com/{TenantId}/v2.0";

    [Fact]
    public void FromPrincipal_InternalIssuer_UsesTheSubClaim()
    {
        // Arrange
        var jwt = new JwtOptions { Issuer = "QuotesApi" };
        var entra = new EntraOptions { TenantId = TenantId, ClientId = "client" };
        var user = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim("iss", "QuotesApi"), new Claim("sub", "42"), new Claim("oid", "ignored"),
        }));

        // Act
        var owner = QuoteOwners.FromPrincipal(user, jwt, entra);

        // Assert
        owner.Should().Be(new QuoteOwner("QuotesApi", "42"));
    }

    [Fact]
    public void FromPrincipal_EntraIssuer_UsesTheOidClaimNotSub()
    {
        // Arrange
        var jwt = new JwtOptions { Issuer = "QuotesApi" };
        var entra = new EntraOptions { TenantId = TenantId, ClientId = "client" };
        var user = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim("iss", EntraIssuer), new Claim("sub", "pairwise-sub"), new Claim("oid", "object-id"),
        }));

        // Act
        var owner = QuoteOwners.FromPrincipal(user, jwt, entra);

        // Assert
        owner.Should().Be(new QuoteOwner(EntraIssuer, "object-id"));
    }

    [Fact]
    public void FromPrincipal_EntraIssuerWithoutOid_ReturnsNullEvenWhenSubIsPresent()
    {
        // Arrange
        var jwt = new JwtOptions { Issuer = "QuotesApi" };
        var entra = new EntraOptions { TenantId = TenantId, ClientId = "client" };
        var user = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim("iss", EntraIssuer), new Claim("sub", "pairwise-sub"),
        }));

        // Act
        var owner = QuoteOwners.FromPrincipal(user, jwt, entra);

        // Assert
        owner.Should().BeNull();
    }

    [Fact]
    public void FromPrincipal_InternalIssuerWithoutSub_ReturnsNullEvenWhenOidIsPresent()
    {
        // Arrange
        var jwt = new JwtOptions { Issuer = "QuotesApi" };
        var entra = new EntraOptions { TenantId = TenantId, ClientId = "client" };
        var user = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim("iss", "QuotesApi"), new Claim("oid", "object-id"),
        }));

        // Act
        var owner = QuoteOwners.FromPrincipal(user, jwt, entra);

        // Assert
        owner.Should().BeNull();
    }

    [Theory]
    [InlineData("https://evil.test")]
    [InlineData("quotesapi")]   // issuer comparison is ordinal, case-sensitive
    [InlineData("")]
    public void FromPrincipal_UnknownIssuer_ReturnsNull(string issuer)
    {
        // Arrange
        var jwt = new JwtOptions { Issuer = "QuotesApi" };
        var entra = new EntraOptions { TenantId = TenantId, ClientId = "client" };
        var user = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim("iss", issuer), new Claim("sub", "42"), new Claim("oid", "object-id"),
        }));

        // Act
        var owner = QuoteOwners.FromPrincipal(user, jwt, entra);

        // Assert
        owner.Should().BeNull();
    }

    [Fact]
    public void FromPrincipal_MissingIssuer_ReturnsNull()
    {
        // Arrange
        var jwt = new JwtOptions { Issuer = "QuotesApi" };
        var entra = new EntraOptions { TenantId = TenantId, ClientId = "client" };
        var user = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim("sub", "42") }));

        // Act
        var owner = QuoteOwners.FromPrincipal(user, jwt, entra);

        // Assert
        owner.Should().BeNull();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void FromPrincipal_BlankSubject_ReturnsNull(string subject)
    {
        // Arrange
        var jwt = new JwtOptions { Issuer = "QuotesApi" };
        var entra = new EntraOptions { TenantId = TenantId, ClientId = "client" };
        var user = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim("iss", "QuotesApi"), new Claim("sub", subject),
        }));

        // Act
        var owner = QuoteOwners.FromPrincipal(user, jwt, entra);

        // Assert
        owner.Should().BeNull();
    }

    [Fact]
    public void FromPrincipal_DuplicateSubjectClaims_ReturnsNull()
    {
        // Arrange
        var jwt = new JwtOptions { Issuer = "QuotesApi" };
        var entra = new EntraOptions { TenantId = TenantId, ClientId = "client" };
        var user = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim("iss", "QuotesApi"), new Claim("sub", "1"), new Claim("sub", "2"),
        }));

        // Act
        var owner = QuoteOwners.FromPrincipal(user, jwt, entra);

        // Assert
        owner.Should().BeNull();
    }

    [Fact]
    public void FromPrincipal_DuplicateIssuerClaims_ReturnsNull()
    {
        // Arrange
        var jwt = new JwtOptions { Issuer = "QuotesApi" };
        var entra = new EntraOptions { TenantId = TenantId, ClientId = "client" };
        var user = new ClaimsPrincipal(new ClaimsIdentity(new[]
        {
            new Claim("iss", "QuotesApi"), new Claim("iss", EntraIssuer), new Claim("sub", "1"), new Claim("oid", "2"),
        }));

        // Act
        var owner = QuoteOwners.FromPrincipal(user, jwt, entra);

        // Assert
        owner.Should().BeNull();
    }
}
