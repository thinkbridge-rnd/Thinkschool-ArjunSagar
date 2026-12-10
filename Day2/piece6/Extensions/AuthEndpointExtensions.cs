using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using QuotesApi.Data;
using QuotesApi.Services;

namespace QuotesApi.Extensions;

public static class AuthEndpointExtensions
{
    // Verified when the email is unknown so response time doesn't reveal which emails exist.
    private static readonly string DummyHash = BCrypt.Net.BCrypt.HashPassword("not-a-real-password");

    public static WebApplication MapAuthEndpoints(this WebApplication app)
    {
        app.MapPost("/api/auth/login", LoginAsync).AllowAnonymous();
        return app;
    }

    private static async Task<IResult> LoginAsync(
        LoginRequest request,
        QuotesDbContext db,
        ITokenService tokens,
        CancellationToken ct)
    {
        var errors = new Dictionary<string, string[]>();

        if (string.IsNullOrWhiteSpace(request.Email))
            errors["email"] = new[] { "Email is required." };

        if (string.IsNullOrEmpty(request.Password))
            errors["password"] = new[] { "Password is required." };

        if (errors.Count > 0)
            return Results.ValidationProblem(errors);

        var email = request.Email!.Trim().ToLowerInvariant();
        var user = await db.Users.SingleOrDefaultAsync(u => u.Email == email, ct);

        var valid = BCrypt.Net.BCrypt.Verify(request.Password, user?.PasswordHash ?? DummyHash);

        if (user is null || !valid)
            return Results.Problem(
                statusCode: StatusCodes.Status401Unauthorized,
                title: "Invalid email or password.");

        var (accessToken, expiresIn) = tokens.CreateAccessToken(user);

        return Results.Ok(new LoginResponse(accessToken, tokens.CreateRefreshToken(), expiresIn));
    }
}

public record LoginRequest(string? Email, string? Password);

public record LoginResponse(
    [property: JsonPropertyName("access_token")] string AccessToken,
    [property: JsonPropertyName("refresh_token")] string RefreshToken,
    [property: JsonPropertyName("expires_in")] int ExpiresIn);
