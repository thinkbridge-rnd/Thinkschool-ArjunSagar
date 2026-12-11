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
        app.MapPost("/api/auth/refresh", RefreshAsync).AllowAnonymous();
        app.MapPost("/api/auth/logout", LogoutAsync).AllowAnonymous();
        return app;
    }

    private static async Task<IResult> LoginAsync(
        LoginRequest request,
        QuotesDbContext db,
        ITokenService tokens,
        RefreshTokenService refreshTokens,
        ILogger<LoginRequest> logger,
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
        {
            // Never the email or password: only the id of a known account (null when the email is unknown).
            logger.LogWarning("Login rejected: invalid credentials. UserId={UserId}", user?.Id);

            return Results.Problem(
                statusCode: StatusCodes.Status401Unauthorized,
                title: "Invalid email or password.");
        }

        var (accessToken, expiresIn) = tokens.CreateAccessToken(user);

        var refreshToken = await refreshTokens.IssueAsync(user, ct);

        logger.LogInformation("User {UserId} logged in; access token valid for {ExpiresIn} seconds", user.Id, expiresIn);

        return Results.Ok(new LoginResponse(accessToken, refreshToken, expiresIn));
    }

    private static async Task<IResult> RefreshAsync(
        RefreshRequest request,
        RefreshTokenService refreshTokens,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.RefreshToken))
            return RefreshTokenRequired();

        var response = await refreshTokens.RotateAsync(request.RefreshToken, ct);

        // Same generic answer for unknown, expired, revoked and reused tokens.
        return response is null
            ? Results.Problem(
                statusCode: StatusCodes.Status401Unauthorized,
                title: "Invalid refresh token.")
            : Results.Ok(response);
    }

    private static async Task<IResult> LogoutAsync(
        RefreshRequest request,
        RefreshTokenService refreshTokens,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.RefreshToken))
            return RefreshTokenRequired();

        await refreshTokens.RevokeAsync(request.RefreshToken, ct);

        return Results.NoContent();
    }

    private static IResult RefreshTokenRequired() =>
        Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["refresh_token"] = new[] { "Refresh token is required." }
        });
}

public record LoginRequest(string? Email, string? Password);

public record RefreshRequest(
    [property: JsonPropertyName("refresh_token")] string? RefreshToken);

public record LoginResponse(
    [property: JsonPropertyName("access_token")] string AccessToken,
    [property: JsonPropertyName("refresh_token")] string RefreshToken,
    [property: JsonPropertyName("expires_in")] int ExpiresIn);
