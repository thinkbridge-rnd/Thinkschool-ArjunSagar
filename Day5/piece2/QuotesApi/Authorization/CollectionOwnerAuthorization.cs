using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using QuotesApi.Models;
using QuotesApi.Services;

namespace QuotesApi.Authorization;

public sealed class CollectionOwnerRequirement : IAuthorizationRequirement;

/// <summary>
/// Succeeds only when the caller's validated (issuer, subject) equals the collection's creator.
/// Same identity rules as <see cref="QuoteOwnerHandler"/> (see <see cref="QuoteOwners.FromPrincipal"/>).
/// </summary>
public sealed class CollectionOwnerHandler : AuthorizationHandler<CollectionOwnerRequirement, Collection>
{
    private readonly JwtOptions _jwt;
    private readonly EntraOptions _entra;

    public CollectionOwnerHandler(IOptions<JwtOptions> jwt, IOptions<EntraOptions> entra)
    {
        _jwt = jwt.Value;
        _entra = entra.Value;
    }

    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context, CollectionOwnerRequirement requirement, Collection collection)
    {
        if (collection.IsOwnedBy(QuoteOwners.FromPrincipal(context.User, _jwt, _entra)))
            context.Succeed(requirement);

        return Task.CompletedTask;
    }
}
