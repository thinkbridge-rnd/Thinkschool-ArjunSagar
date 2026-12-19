using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using QuotesApi.Authorization;
using QuotesApi.Models;
using QuotesApi.Repositories;
using QuotesApi.Services;

namespace QuotesApi.Extensions;

public static class QuoteEndpointExtensions
{
    public static WebApplication MapQuoteEndpoints(
        this WebApplication app)
    {
        var group = app.MapGroup("/api/quotes");

        group.MapGet("/", GetAllAsync);
        group.MapPost("/", CreateAsync).RequireAuthorization(Policies.CanEditQuotes);
        group.MapGet("/{id:int}", GetByIdAsync);
        group.MapDelete("/{id:int}", DeleteAsync).RequireAuthorization(Policies.CanEditQuotes);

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
        ClaimsPrincipal user,
        IQuoteRepository repository,
        IQuoteValidator validator,
        IOptions<JwtOptions> jwt,
        IOptions<EntraOptions> entra,
        ILogger<Quote> logger,
        CancellationToken ct)
    {
        // The creator comes only from the validated token, never from the request body.
        var owner = QuoteOwners.FromPrincipal(user, jwt.Value, entra.Value);

        // Authenticated and permitted, but no stable identity to record (e.g. Entra token without oid).
        if (owner is null)
            return Results.Forbid();

        var (quote, errors) = validator.Validate(request, owner);

        if (quote is null)
            return Results.ValidationProblem(errors);

        var created = await repository.CreateAsync(quote, ct);

        logger.LogInformation(
            "Created quote with ID {QuoteId}", created.Id);

        return Results.Created(
            $"/api/quotes/{created.Id}", created);
    }

    private static async Task<IResult> DeleteAsync(
        int id,
        ClaimsPrincipal user,
        IQuoteRepository repository,
        IAuthorizationService authorization,
        ILogger<Quote> logger,
        CancellationToken ct)
    {
        // can-edit-quotes already ran (401/403). Soft-deleted quotes are hidden by the query filter.
        var quote = await repository.GetByIdAsync(id, ct);

        if (quote is null)
            return Results.NotFound();

        var ownership = await authorization.AuthorizeAsync(user, quote, Policies.CanDeleteOwnQuote);

        if (!ownership.Succeeded)
            return Results.Forbid();

        // Ownership is immutable, so nothing can change between the check and the delete;
        // a concurrent delete simply yields 404 here.
        var deleted = await repository.DeleteAsync(id, ct);

        if (!deleted)
            return Results.NotFound();

        logger.LogInformation(
            "Deleted quote with ID {QuoteId}", id);

        return Results.NoContent();
    }
}

public record CreateQuoteRequest(string? Author, string? Text);