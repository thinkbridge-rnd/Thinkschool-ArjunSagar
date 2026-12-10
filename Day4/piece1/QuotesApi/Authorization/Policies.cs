using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;

namespace QuotesApi.Authorization;

public static class Policies
{
    /// <summary>Claim-based: caller must hold the quotes.write scope. Also the write gate for collection mutations.</summary>
    public const string CanEditQuotes = "can-edit-quotes";

    /// <summary>Resource-based: caller must be the creator of the quote being acted on.</summary>
    public const string CanDeleteOwnQuote = "can-delete-own-quote";

    /// <summary>Resource-based: caller must be the creator of the collection being modified.</summary>
    public const string CanModifyOwnCollection = "can-modify-own-collection";

    public static AuthorizationOptions AddQuotePolicies(this AuthorizationOptions options)
    {
        options.AddPolicy(CanEditQuotes, p => p
            .RequireAuthenticatedUser()
            .RequireClaim(Scopes.ClaimType, Scopes.QuotesWrite));

        options.AddPolicy(CanDeleteOwnQuote, p => p
            .RequireAuthenticatedUser()
            .AddRequirements(new QuoteOwnerRequirement()));

        options.AddPolicy(CanModifyOwnCollection, p => p
            .RequireAuthenticatedUser()
            .AddRequirements(new CollectionOwnerRequirement()));

        return options;
    }
}

public static class Scopes
{
    public const string ClaimType = "scope";

    /// <summary>Write permission. Distinct from quotes.access, which only means "may call the API".</summary>
    public const string QuotesWrite = "quotes.write";

    private static readonly string[] Allowed = { QuotesWrite };

    /// <summary>
    /// Entra puts delegated scopes in one space-separated `scp` claim, but RequireClaim matches whole
    /// values. This rebuilds individual `scope` claims from a VALIDATED Entra token using exact,
    /// case-sensitive matching against an allowlist. Any `scope` claim already in the token is discarded
    /// first, so only `scp` (which Entra controls) can ever produce a permission.
    /// </summary>
    public static void NormalizeEntraScopes(ClaimsIdentity identity)
    {
        foreach (var existing in identity.FindAll(ClaimType).ToList())
            identity.RemoveClaim(existing);

        var granted = identity.FindAll("scp")
            .SelectMany(c => c.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            .Where(scope => Array.Exists(Allowed, a => string.Equals(a, scope, StringComparison.Ordinal)))
            .Distinct(StringComparer.Ordinal)
            .ToList(); // materialize: the identity is modified below

        foreach (var scope in granted)
            identity.AddClaim(new Claim(ClaimType, scope));
    }
}
