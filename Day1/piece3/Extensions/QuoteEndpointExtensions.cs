using QuotesApi.Models;
using QuotesApi.Repositories;

namespace QuotesApi.Extensions;

public static class QuoteEndpointExtensions
{
    public static WebApplication MapQuoteEndpoints(
        this WebApplication app)
    {
        var group = app.MapGroup("/api/quotes");

        group.MapGet("/", GetAllAsync);
        group.MapPost("/", CreateAsync);
        group.MapGet("/{id:int}", GetByIdAsync);
        group.MapDelete("/{id:int}", DeleteAsync);

        return app;
    }

    private static async Task<IResult> GetAllAsync(
        IQuoteRepository repository,
        CancellationToken ct,
        int page = 1,
        int size = 10)
    {
        var errors = new Dictionary<string, string[]>();

        if (page < 1)
            errors["page"] = new[] { "Page must be at least 1." };

        if (size < 1 || size > 100)
            errors["size"] = new[] { "Size must be between 1 and 100." };

        if (errors.Count == 0 &&
            (long)(page - 1) * size > int.MaxValue)
            errors["page"] = new[] { "Page offset is too large." };

        if (errors.Count > 0)
            return Results.ValidationProblem(errors);

        var quotes = await repository.GetAllAsync(page, size, ct);

        return Results.Ok(quotes);
    }

    private static async Task<IResult> GetByIdAsync(
        int id,
        IQuoteRepository repository,
        CancellationToken ct)
    {
        var quote = await repository.GetByIdAsync(id, ct);

        return quote is null
            ? Results.NotFound()
            : Results.Ok(quote);
    }

    private static async Task<IResult> CreateAsync(
        CreateQuoteRequest request,
        IQuoteRepository repository,
        ILogger<Quote> logger,
        CancellationToken ct)
    {
        var errors = new Dictionary<string, string[]>();

        if (string.IsNullOrWhiteSpace(request.Author))
            errors["author"] = new[] { "Author is required." };

        if (string.IsNullOrWhiteSpace(request.Text))
            errors["text"] = new[] { "Text is required." };

        if (errors.Count > 0)
            return Results.ValidationProblem(errors);

        var quote = new Quote
        {
            Author = request.Author!.Trim(),
            Text = request.Text!.Trim()
        };

        var created = await repository.CreateAsync(quote, ct);

        logger.LogInformation(
            "Created quote with ID {QuoteId}", created.Id);

        return Results.Created(
            $"/api/quotes/{created.Id}", created);
    }

    private static async Task<IResult> DeleteAsync(
        int id,
        IQuoteRepository repository,
        ILogger<Quote> logger,
        CancellationToken ct)
    {
        var deleted = await repository.DeleteAsync(id, ct);

        if (!deleted)
            return Results.NotFound();

        logger.LogInformation(
            "Deleted quote with ID {QuoteId}", id);

        return Results.NoContent();
    }
}

public record CreateQuoteRequest(string? Author, string? Text);