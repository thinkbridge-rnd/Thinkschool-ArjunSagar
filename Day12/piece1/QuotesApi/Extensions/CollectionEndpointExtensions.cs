using System.Security.Claims;
using MediatR;
using Microsoft.Extensions.Options;
using QuotesApi.Authorization;
using QuotesApi.Collections;
using QuotesApi.Collections.Commands;
using QuotesApi.Collections.Queries;
using QuotesApi.Services;

namespace QuotesApi.Extensions;

/// <summary>Endpoints bind the request, dispatch one command or query, and map the outcome to HTTP.</summary>
public static class CollectionEndpointExtensions
{
    public static WebApplication MapCollectionEndpoints(
        this WebApplication app)
    {
        var group = app.MapGroup("/api/collections");

        group.MapPost("/", CreateAsync).RequireAuthorization(Policies.CanEditQuotes);
        group.MapGet("/{id:int}", GetByIdAsync);
        group.MapGet("/{id:int}/details", GetDetailsAsync);
        group.MapPost("/{id:int}/items", AddItemAsync).RequireAuthorization(Policies.CanEditQuotes);
        group.MapDelete("/{id:int}/items/{quoteId:int}", RemoveItemAsync).RequireAuthorization(Policies.CanEditQuotes);

        return app;
    }

    private static async Task<IResult> CreateAsync(
        CreateCollectionRequest request,
        ClaimsPrincipal user,
        ISender sender,
        IOptions<JwtOptions> jwt,
        IOptions<EntraOptions> entra,
        CancellationToken ct)
    {
        // The owner comes only from the validated token, never from the request body.
        var owner = QuoteOwners.FromPrincipal(user, jwt.Value, entra.Value);

        // Authenticated and permitted, but no stable identity to record (e.g. Entra token without oid).
        if (owner is null)
            return Results.Forbid();

        var result = await sender.Send(new CreateCollectionCommand(request.Name, owner), ct);

        return result.Status == CollectionCommandStatus.Success
            ? Results.Created($"/api/collections/{result.Collection!.Id}", result.Collection)
            : ToFailure(result);
    }

    private static async Task<IResult> GetByIdAsync(
        int id,
        ISender sender,
        CancellationToken ct)
    {
        var view = await sender.Send(new GetCollectionQuery(id), ct);

        return view is null ? Results.NotFound() : Results.Ok(view);
    }

    private static async Task<IResult> GetDetailsAsync(
        int id,
        ISender sender,
        CancellationToken ct)
    {
        var view = await sender.Send(new GetCollectionDetailsQuery(id), ct);

        return view is null ? Results.NotFound() : Results.Ok(view);
    }

    private static async Task<IResult> AddItemAsync(
        int id,
        AddCollectionItemRequest request,
        ClaimsPrincipal user,
        ISender sender,
        CancellationToken ct)
    {
        var result = await sender.Send(new AddCollectionItemCommand(id, request.QuoteId, user), ct);

        return result.Status == CollectionCommandStatus.Success
            ? Results.Ok(result.Collection)
            : ToFailure(result);
    }

    private static async Task<IResult> RemoveItemAsync(
        int id,
        int quoteId,
        ClaimsPrincipal user,
        ISender sender,
        CancellationToken ct)
    {
        var result = await sender.Send(new RemoveCollectionItemCommand(id, quoteId, user), ct);

        return result.Status == CollectionCommandStatus.Success
            ? Results.NoContent()
            : ToFailure(result);
    }

    private static IResult ToFailure(CollectionCommandResult result) => result.Status switch
    {
        CollectionCommandStatus.CollectionNotFound => Results.NotFound(),
        CollectionCommandStatus.Forbidden => Results.Forbid(),
        CollectionCommandStatus.QuoteNotFound => Results.Problem(detail: result.Detail, statusCode: 404),
        CollectionCommandStatus.Invalid => Results.Problem(detail: result.Detail, statusCode: 400),
        _ => throw new InvalidOperationException($"Unmapped collection command status {result.Status}.")
    };
}

public record CreateCollectionRequest(string? Name);

public record AddCollectionItemRequest(int QuoteId);