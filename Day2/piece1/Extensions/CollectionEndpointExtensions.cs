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

        group.MapPost("/", CreateAsync);
        group.MapGet("/{id:int}", GetByIdAsync);
        group.MapPost("/{id:int}/items", AddItemAsync);
        group.MapDelete("/{id:int}/items/{quoteId:int}", RemoveItemAsync);

        return app;
    }

    private static async Task<IResult> CreateAsync(
        CreateCollectionRequest request,
        ICollectionRepository repository)
    {
        try
        {
            var collection = new Collection(
                request.Name!, request.OwnerId);

            await repository.Add(collection);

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
        ICollectionRepository repository)
    {
        var collection = await repository.GetById(id);

        return collection is null
            ? Results.NotFound()
            : Results.Ok(collection);
    }

    private static async Task<IResult> AddItemAsync(
        int id,
        AddCollectionItemRequest request,
        ICollectionRepository repository,
        IQuoteRepository quoteRepository,
        IClock clock,
        CancellationToken ct)
    {
        var collection = await repository.GetById(id);

        if (collection is null)
            return Results.NotFound();

        var quote = await quoteRepository.GetByIdAsync(
            request.QuoteId, ct);

        if (quote is null)
            return Results.Problem(
                detail: "Quote does not exist.",
                statusCode: 404);

        try
        {
            collection.AddItem(request.QuoteId, clock.UtcNow.UtcDateTime);

            await repository.Update(collection);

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
        ICollectionRepository repository)
    {
        var collection = await repository.GetById(id);

        if (collection is null)
            return Results.NotFound();

        try
        {
            collection.RemoveItem(quoteId);

            await repository.Update(collection);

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

public record CreateCollectionRequest(string? Name, int OwnerId);

public record AddCollectionItemRequest(int QuoteId);