using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using QuotesApi.Data;
using QuotesApi.Models;
using QuotesApi.Services;

namespace QuotesApi.Extensions;

/// <summary>
/// Optional demo account and quotes for a deployment whose database is temporary (SQLite on the container's own disk).
/// Off unless both Demo:Email and Demo:PasswordHash are set. Only a BCrypt hash is accepted, so the password itself is
/// never part of the configuration. Runs on every start and never changes existing rows.
/// </summary>
public static class DemoDataExtensions
{
    private const int MinimumWorkFactor = 11;

    // Public-domain quotations.
    private static readonly (string Author, string Text)[] Quotes =
    [
        ("Jane Austen", "It is a truth universally acknowledged, that a single man in possession of a good fortune, must be in want of a wife."),
        ("Charles Dickens", "It was the best of times, it was the worst of times."),
        ("Herman Melville", "Call me Ishmael."),
        ("William Shakespeare", "To be, or not to be, that is the question."),
        ("René Descartes", "I think, therefore I am."),
        ("Emily Dickinson", "Hope is the thing with feathers that perches in the soul."),
        ("Charlotte Brontë", "I am no bird; and no net ensnares me."),
        ("John Donne", "No man is an island, entire of itself."),
        ("Isaac Newton", "If I have seen further it is by standing on the shoulders of giants."),
        ("Mary Shelley", "Beware; for I am fearless, and therefore powerful."),
        ("Socrates", "The unexamined life is not worth living."),
        ("Abraham Lincoln", "Government of the people, by the people, for the people, shall not perish from the earth."),
    ];

    public static Task SeedDemoDataAsync(this WebApplication app) =>
        SeedDemoDataAsync(app.Services, app.Configuration, app.Logger);

    internal static async Task SeedDemoDataAsync(IServiceProvider services, IConfiguration configuration, ILogger logger)
    {
        var email = configuration["Demo:Email"]?.Trim().ToLowerInvariant();
        var passwordHash = configuration["Demo:PasswordHash"]?.Trim();

        if (string.IsNullOrEmpty(email) && string.IsNullOrEmpty(passwordHash))
            return;

        // Never echo the value: a plain password pasted here by mistake must not reach the logs.
        if (string.IsNullOrEmpty(email) || !IsStrongBCryptHash(passwordHash))
            throw new InvalidOperationException(
                $"Demo:Email and Demo:PasswordHash must be set together, and the hash must be BCrypt with a work factor of at least {MinimumWorkFactor}.");

        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();

        var user = await db.Users.SingleOrDefaultAsync(u => u.Email == email);
        if (user is null)
        {
            user = new User { Email = email, PasswordHash = passwordHash!, CanEditQuotes = true };
            db.Users.Add(user);
            await db.SaveChangesAsync();
            logger.LogInformation("Seeded demo user {UserId}", user.Id);
        }

        // IgnoreQueryFilters: quotes that were all soft-deleted are not brought back.
        if (await db.Quotes.IgnoreQueryFilters().AnyAsync())
            return;

        // Owned by the demo user, exactly as if they had created them through the API.
        var issuer = scope.ServiceProvider.GetRequiredService<IOptions<JwtOptions>>().Value.Issuer;
        var owner = new QuoteOwner(issuer, user.Id.ToString(CultureInfo.InvariantCulture));
        db.Quotes.AddRange(Quotes.Select(q => Quote.Create(q.Author, q.Text, owner).Quote!));
        await db.SaveChangesAsync();
        logger.LogInformation("Seeded {QuoteCount} demo quotes", Quotes.Length);
    }

    private static bool IsStrongBCryptHash(string? hash)
    {
        try
        {
            return hash is { Length: 60 } &&
                int.TryParse(BCrypt.Net.BCrypt.InterrogateHash(hash).WorkFactor, NumberStyles.None, CultureInfo.InvariantCulture, out var factor) &&
                factor >= MinimumWorkFactor;
        }
        catch (BCrypt.Net.HashInformationException)
        {
            return false;
        }
    }
}
