using System.Diagnostics;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Trace;
using QuotesApi.Data;
using QuotesApi.Extensions;
using QuotesApi.Services;

namespace Quotes.Tests.Integration;

/// <summary>
/// Starts the real application in memory. Create one per test and dispose it with the test: every instance owns
/// its database, <see cref="FakeClock"/>, log capture and <see cref="HttpClient"/>s, so nothing is shared.
/// Only the database and the clock are replaced; migrations, authentication, authorization, repositories,
/// validation and ProblemDetails are the application's own.
/// </summary>
public sealed class QuotesApiFactory : WebApplicationFactory<Program>
{
    private readonly SqliteConnection? _memory;
    private readonly string? _filePath;
    private readonly string? _sqlServerConnectionString;
    private readonly string? _sqlServerDatabase;
    private readonly bool _entra;
    private readonly Action<IServiceCollection>? _configureServices;

    /// <param name="useFileDatabase">
    /// Use a private temporary SQLite file instead of the in-memory database. Only for tests that need several
    /// independent connections and transactions (concurrent refresh requests).
    /// </param>
    /// <param name="entra">Enable the simulated Entra scheme (static local RSA key, no network).</param>
    /// <param name="configureServices">Per-test service overrides, e.g. an EF interceptor or a failing repository.</param>
    public QuotesApiFactory(
        bool useFileDatabase = false, bool entra = false, Action<IServiceCollection>? configureServices = null)
    {
        _entra = entra;
        _configureServices = configureServices;
        if (DatabaseFixture.UsesSqlServer)
        {
            // A new, empty database on the shared SQL Server container. Every connection is independent,
            // so useFileDatabase (a SQLite concern) needs no special handling here.
            var fixture = DatabaseFixture.Current
                ?? throw new InvalidOperationException("The SQL Server fixture is not running; the test class must join the Integration collection.");
            _sqlServerConnectionString = fixture.CreateDatabase(out _sqlServerDatabase);
        }
        else if (useFileDatabase)
        {
            _filePath = Path.Combine(Path.GetTempPath(), $"quotes-it-{Guid.NewGuid():N}.db");
        }
        else
        {
            // An in-memory SQLite database lives exactly as long as its connection, so this one stays open
            // for the life of the factory and is disposed after the host.
            _memory = new SqliteConnection("DataSource=:memory:");
            _memory.Open();
        }
    }

    /// <summary>This factory's own clock. Tests advance it freely; no other factory sees the change.</summary>
    public FakeClock Clock { get; } = new(TestAuth.NowTruncatedToSecond());

    public CapturingLogSink Logs { get; } = new();

    /// <summary>Every finished span of this host, collected in memory (the process-wide ActivitySources feed every host's provider, so filter by trace id).</summary>
    public List<Activity> Spans { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // The application requires a connection string at startup. Point it at this factory's own database so
        // the development database named in appsettings can never be reached, even by accident.
        // Not "Development": that would load appsettings.Development.json and user secrets, and seed the dev user (a slow BCrypt hash).
        builder.UseEnvironment("Testing");
        // Test hosts never export telemetry: spans are collected in memory only. A setting from UseSetting takes
        // precedence over appsettings and environment variables, so OpenTelemetry__ExportEnabled=true cannot switch it back on.
        builder.UseSetting("OpenTelemetry:ExportEnabled", "false");
        // Same for Azure: test hosts never read Key Vault or send anything to Application Insights, whatever the environment says.
        builder.UseSetting("Azure:Enabled", "false");
        // And no test host runs the outbox relay: tests that need it create one with a fake sender.
        builder.UseSetting("Outbox:Enabled", "false");
        // Nor does one reach a Redis server: the cache tests turn the cache on themselves, with a fake second level.
        builder.UseSetting("Cache:Enabled", "false");
        TestAuth.Configure(builder, _sqlServerConnectionString
            ?? (_filePath is null ? "DataSource=:memory:" : $"Data Source={_filePath}"));
        if (_sqlServerConnectionString is not null)
            builder.UseSetting("Database:Provider", "SqlServer"); // the app's own registration is used as-is
        if (_entra)
        {
            builder.UseSetting("Entra:TenantId", EntraTestAuth.TenantId);
            builder.UseSetting("Entra:ClientId", EntraTestAuth.ClientId);
        }

        builder.ConfigureServices(services =>
        {
            // Serilog (ReadFrom.Services) discovers this sink; it replaces the former ILoggerProvider capture.
            services.AddSingleton<Serilog.Core.ILogEventSink>(Logs);
            services.AddOpenTelemetry().WithTracing(t => t.AddInMemoryExporter(Spans));

            // Remove every registration AddDbContext made (options, their configuration callbacks, the context)
            // and register the context again against this factory's database only.
            if (_sqlServerConnectionString is null)
            {
                services.RemoveAll<DbContextOptions<QuotesDbContext>>();
                services.RemoveAll<DbContextOptions>();
                services.RemoveAll(typeof(IDbContextOptionsConfiguration<QuotesDbContext>));
                services.RemoveAll<QuotesDbContext>();
                services.AddDbContext<QuotesDbContext>(o =>
                {
                    if (_memory is not null) o.UseSqlite(_memory);
                    else o.UseSqlite($"Data Source={_filePath}");
                });
            }

            services.RemoveAll<IClock>();
            services.AddSingleton<IClock>(Clock);

            if (_entra)
            {
                services.Configure<JwtBearerOptions>(AuthSchemes.Entra,
                    o => o.Configuration = EntraTestAuth.Configuration());
            }

            _configureServices?.Invoke(services);
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing); // disposes the HttpClients it handed out, then the host
        if (!disposing) return;

        _memory?.Dispose();
        if (_sqlServerDatabase is not null) DatabaseFixture.Current?.DropDatabase(_sqlServerDatabase); // idempotent
        if (_filePath is not null)
        {
            SqliteConnection.ClearAllPools();
            if (File.Exists(_filePath)) File.Delete(_filePath);
        }
    }
}
