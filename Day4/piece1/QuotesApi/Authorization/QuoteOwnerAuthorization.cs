using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using QuotesApi.Models;
using QuotesApi.Services;

namespace QuotesApi.Authorization;

public sealed class QuoteOwnerRequirement : IAuthorizationRequirement;

/// <summary>
/// Succeeds only when the caller's validated (issuer, subject) equals the quote's creator.
/// Singleton: stateless, and the injected options are singletons. Resolved from DI as an
/// IAuthorizationHandler and invoked by IAuthorizationService.AuthorizeAsync(user, quote, policy).
/// </summary>
public sealed class QuoteOwnerHandler : AuthorizationHandler<QuoteOwnerRequirement, Quote>
{
    private readonly JwtOptions _jwt;
    private readonly EntraOptions _entra;

    public QuoteOwnerHandler(IOptions<JwtOptions> jwt, IOptions<EntraOptions> entra)
    {
        _jwt = jwt.Value;
        _entra = entra.Value;
    }

    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context, QuoteOwnerRequirement requirement, Quote quote)
    {
        if (quote.IsOwnedBy(QuoteOwners.FromPrincipal(context.User, _jwt, _entra)))
            context.Succeed(requirement);

        return Task.CompletedTask;
    }
}

public static class QuoteOwners
{
    /// <summary>
    /// Builds the caller's identity from validated token claims only: internal tokens use `sub`,
    /// Entra tokens use `oid`, selected by the already-validated `iss`. Returns null (deny) for an
    /// unknown issuer, or a missing, empty or duplicated identifier claim.
    /// </summary>
    public static QuoteOwner? FromPrincipal(ClaimsPrincipal user, JwtOptions jwt, EntraOptions entra)
    {
        var issuer = Single(user, "iss");
        if (issuer is null)
            return null;

        var subjectClaim =
            string.Equals(issuer, entra.Authority, StringComparison.Ordinal) ? "oid" :
            string.Equals(issuer, jwt.Issuer, StringComparison.Ordinal) ? "sub" :
            null;

        var subject = subjectClaim is null ? null : Single(user, subjectClaim);

        return subject is null ? null : new QuoteOwner(issuer, subject);
    }

    private static string? Single(ClaimsPrincipal user, string type)
    {
        var claims = user.FindAll(type).Take(2).ToList();
        return claims.Count == 1 && !string.IsNullOrWhiteSpace(claims[0].Value) ? claims[0].Value : null;
    }
}
