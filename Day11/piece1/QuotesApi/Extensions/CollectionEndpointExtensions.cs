using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using QuotesApi.Authorization;
using QuotesApi.Models;
using QuotesApi.Repositories;
using QuotesApi.Services;

namespace QuotesApi.Extensions;

public static class CollectionEndpointExtensions
{
    public static WebApplication MapCollectionEndpoints(
        this WebApplication app)
    {
        var group = app.MapGroup("/api/collections");

        group.MapPost("/", CreateAsync).RequireAuthorization(Policies.CanEditQuotes);
        group.MapGet("/{id:int}", GetByIdAsync);
        group.MapPost("/{id:int}/items", AddItemAsync).RequireAuthorization(Policies.CanEditQuotes);
        group.MapDelete("/{id:int}/items/{quoteId:int}", RemoveItemAsync).RequireAuthorization(Policies.CanEditQuotes);

        return app;
    }

    private static async Task<IResult> CreateAsync(
        CreateCollectionRequest request,
        ClaimsPrincipal user,
        ICollectionRepository repository,
        IOptions<JwtOptions> jwt,
        IOptions<EntraOptions> entra,
        CancellationToken ct)
    {
        // The owner comes only from the validated token, never from the request body.
        var owner = QuoteOwners.FromPrincipal(user, jwt.Value, entra.Value);

        // Authenticated and permitted, but no stable identity to record (e.g. Entra token without oid).
        if (owner is null)
            return Results.Forbid();

        try
        {
            var collection = new Collection(request.Name!, owner);

            await repository.AddAsync(collection, ct);

            return Results.Created(
                $"/api/collections/{collection.Id}",
                collection);
        }
        catch (ArgumentException ex)
        {
            return Results.Problem(
                detail: ex.Message,
                statusCode: 400);
        }
    }

    private static async Task<IResult> GetByIdAsync(
        int id,
        ICollectionRepository repository,
        IQuoteRepository quoteRepository,
        ILogger<Collection> logger,
        CancellationToken ct)
    {
        var collection = await repository.GetByIdAsync(id, ct);

        if (collection is null)
            return Results.NotFound();

        // Integrity check: report items whose quote no longer exists (missing or soft-deleted).
        // One batched query for all items (none for an empty collection). The response is unchanged; only a warning is logged.
        var quoteIds = collection.Items.Select(i => i.QuoteId).ToList();

        var missing = 0;
        if (quoteIds.Count > 0)
        {
            var existing = await quoteRepository.GetExistingIdsAsync(quoteIds, ct);
            missing = quoteIds.Count - existing.Count;
        }

        if (missing > 0)
            logger.LogWarning(
                "Collection {CollectionId} has {MissingCount} items whose quote no longer exists",
                id, missing);

        return Results.Ok(collection);
    }

    private static async Task<IResult> AddItemAsync(
        int id,
        AddCollectionItemRequest request,
        ClaimsPrincipal user,
        IAuthorizationService authorization,
        ICollectionRepository repository,
        IQuoteRepository quoteRepository,
        IClock clock,
        CancellationToken ct)
    {
        var collection = await repository.GetByIdAsync(id, ct);

        if (collection is null)
            return Results.NotFound();

        var ownership = await authorization.AuthorizeAsync(user, collection, Policies.CanModifyOwnCollection);

        if (!ownership.Succeeded)
            return Results.Forbid();

        var quote = await quoteRepository.GetByIdAsync(
            request.QuoteId, ct);

        if (quote is null)
            return Results.Problem(
                detail: "Quote does not exist.",
                statusCode: 404);

        try
        {
            collection.AddItem(request.QuoteId, clock.UtcNow.UtcDateTime);

            await repository.UpdateAsync(collection, ct);

            return Results.Ok(collection);
        }
        catch (InvalidOperationException ex)
        {
            return Results.Problem(
                detail: ex.Message,
                statusCode: 400);
        }
    }

    private static async Task<IResult> RemoveItemAsync(
        int id,
        int quoteId,
        ClaimsPrincipal user,
        IAuthorizationService authorization,
        ICollectionRepository repository,
        CancellationToken ct)
    {
        var collection = await repository.GetByIdAsync(id, ct);

        if (collection is null)
            return Results.NotFound();

        var ownership = await authorization.AuthorizeAsync(user, collection, Policies.CanModifyOwnCollection);

        if (!ownership.Succeeded)
            return Results.Forbid();

        try
        {
            collection.RemoveItem(quoteId);

            await repository.UpdateAsync(collection, ct);

            return Results.NoContent();
        }
        catch (InvalidOperationException ex)
        {
            return Results.Problem(
                detail: ex.Message,
                statusCode: 400);
        }
    }
}

public record CreateCollectionRequest(string? Name);

public record AddCollectionItemRequest(int QuoteId);