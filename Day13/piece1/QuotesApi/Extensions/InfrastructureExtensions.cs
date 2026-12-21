using Microsoft.EntityFrameworkCore;
using QuotesApi.Data;
using QuotesApi.Repositories;
using QuotesApi.Services;

namespace QuotesApi.Extensions;

public static class InfrastructureExtensions
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var connectionString = configuration
            .GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException(
                "Database connection string is missing.");

        // Sqlite (default) is for local development; SqlServer has its own context and migration set
        // because EF migrations are provider-specific.
        var provider = configuration["Database:Provider"] ?? "Sqlite";
        switch (provider)
        {
            case "Sqlite":
                services.AddDbContext<QuotesDbContext>(options =>
                    options.UseSqlite(connectionString));
                break;
            case "SqlServer":
                services.AddDbContext<SqlServerQuotesDbContext>(options =>
                    options.UseSqlServer(connectionString));
                services.AddScoped<QuotesDbContext>(sp =>
                    sp.GetRequiredService<SqlServerQuotesDbContext>());
                break;
            default:
                throw new InvalidOperationException(
                    $"Unsupported Database:Provider '{provider}'. Use 'Sqlite' or 'SqlServer'.");
        }

        services.AddScoped<IQuoteRepository, QuoteRepository>();
        services.AddScoped<ICollectionRepository, CollectionRepository>();

        // CQRS-lite: collection commands and queries are MediatR handlers (no pipeline behaviors).
        services.AddMediatR(cfg => cfg.RegisterServicesFromAssemblyContaining<Program>());

        services.AddTransient<IQuoteValidator, QuoteValidator>();
        services.AddSingleton<IClock, SystemClock>();

        services.AddJwtAuth(configuration);

        return services;
    }

    public static async Task ApplyMigrationsAsync(
        this WebApplication app)
    {
        await using var scope =
            app.Services.CreateAsyncScope();

        var db = scope.ServiceProvider
            .GetRequiredService<QuotesDbContext>();

        await db.Database.MigrateAsync();
    }
}