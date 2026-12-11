using System.Security.Claims;
using QuotesApi.Authorization;

namespace Quotes.Tests.Unit.Authorization;

public class ScopesTests
{
    [Fact]
    public void NormalizeEntraScopes_ScpContainsWriteScope_AddsOneScopeClaim()
    {
        // Arrange
        var identity = new ClaimsIdentity(new[] { new Claim("scp", "quotes.write") });

        // Act
        Scopes.NormalizeEntraScopes(identity);

        // Assert
        identity.FindAll("scope").Select(c => c.Value).Should().Equal("quotes.write");
    }

    [Theory]
    [InlineData("quotes.access quotes.write")]
    [InlineData("quotes.write quotes.access")]
    [InlineData("  quotes.access   quotes.write  ")]
    public void NormalizeEntraScopes_SpaceSeparatedScp_SplitsAndKeepsOnlyAllowedScopes(string scp)
    {
        // Arrange
        var identity = new ClaimsIdentity(new[] { new Claim("scp", scp) });

        // Act
        Scopes.NormalizeEntraScopes(identity);

        // Assert
        identity.FindAll("scope").Select(c => c.Value).Should().Equal("quotes.write");
    }

    [Theory]
    [InlineData("quotes.writer")]
    [InlineData("xquotes.write")]
    [InlineData("quotes.write.all")]
    [InlineData("QUOTES.WRITE")]
    [InlineData("quotes.access")]
    public void NormalizeEntraScopes_ScopeNotExactlyAllowed_AddsNoScopeClaim(string scp)
    {
        // Arrange
        var identity = new ClaimsIdentity(new[] { new Claim("scp", scp) });

        // Act
        Scopes.NormalizeEntraScopes(identity);

        // Assert
        identity.FindAll("scope").Should().BeEmpty();
    }

    [Fact]
    public void NormalizeEntraScopes_TokenAlreadyCarriesScopeClaim_DiscardsIt()
    {
        // Arrange
        var identity = new ClaimsIdentity(new[] { new Claim("scope", "quotes.write") });

        // Act
        Scopes.NormalizeEntraScopes(identity);

        // Assert
        identity.FindAll("scope").Should().BeEmpty();
    }

    [Fact]
    public void NormalizeEntraScopes_ForgedScopeAlongsideRealScp_KeepsOnlyTheScpDerivedClaim()
    {
        // Arrange
        var identity = new ClaimsIdentity(new[]
        {
            new Claim("scope", "forged"), new Claim("scp", "quotes.write"),
        });

        // Act
        Scopes.NormalizeEntraScopes(identity);

        // Assert
        identity.FindAll("scope").Select(c => c.Value).Should().Equal("quotes.write");
    }

    [Fact]
    public void NormalizeEntraScopes_NoScpClaim_AddsNothing()
    {
        // Arrange
        var identity = new ClaimsIdentity(new[] { new Claim("oid", "object-id") });

        // Act
        Scopes.NormalizeEntraScopes(identity);

        // Assert
        identity.FindAll("scope").Should().BeEmpty();
    }

    [Fact]
    public void NormalizeEntraScopes_DuplicateWriteScopes_AreCollapsedToOne()
    {
        // Arrange
        var identity = new ClaimsIdentity(new[]
        {
            new Claim("scp", "quotes.write quotes.write"), new Claim("scp", "quotes.write"),
        });

        // Act
        Scopes.NormalizeEntraScopes(identity);

        // Assert
        identity.FindAll("scope").Should().ContainSingle();
    }
}
