using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using QuotesApi.Data;
using QuotesApi.Extensions;
using QuotesApi.Models;

namespace Quotes.Tests.Integration;

/// <summary>
/// Development-only user seeding (Seed:Email / Seed:Password). It creates a login, so a mistake either opens a
/// credential in the wrong environment or silently changes who may write. Each test supplies its own configuration
/// and environment, so the machine's user secrets can never leak into the result.
/// </summary>
[Collection(IntegrationCollection.Name)]
public class DevUserSeedTests : IDisposable
{
    private const string Email = "dev@example.com";
    private const string Password = "Seed-Password-123!";

    private readonly QuotesApiFactory _factory = new();

    public DevUserSeedTests() => _factory.CreateClient(); // starts the host: schema migrated

    public void Dispose() => _factory.Dispose();

    private static IConfiguration Config(string? email, string? password, string? canEdit = null) =>
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Seed:Email"] = email,
            ["Seed:Password"] = password,
            ["Seed:CanEditQuotes"] = canEdit,
        }).Build();

    private static IHostEnvironment Env(string name) => new FakeEnvironment(name);

    private Task SeedAsync(IConfiguration config, string environment = "Development") =>
        AuthExtensions.SeedDevUserAsync(_factory.Services, config, Env(environment),
            _factory.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Seed"));

    private async Task<List<User>> UsersAsync()
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<QuotesDbContext>().Users.AsNoTracking().ToListAsync();
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    [InlineData("Testing")]
    public async Task Seed_OutsideDevelopment_CreatesNothing(string environment)
    {
        // Bug protected: a guard removed or inverted would plant a known login in a deployed environment.
        await SeedAsync(Config(Email, Password), environment);

        Assert.Empty(await UsersAsync());
    }

    [Theory]
    [InlineData(null, Password)]
    [InlineData("", Password)]
    [InlineData("   ", Password)]  // trims to empty
    [InlineData(Email, null)]
    [InlineData(Email, "")]
    public async Task Seed_MissingEmailOrPassword_CreatesNothing(string? email, string? password)
    {
        // Bug protected: seeding with an empty password would create an account with a guessable/empty credential.
        await SeedAsync(Config(email, password));

        Assert.Empty(await UsersAsync());
    }

    [Fact]
    public async Task Seed_InDevelopment_CreatesANormalisedUser_WithAHashedPassword_AndNoWritePermissionByDefault()
    {
        await SeedAsync(Config("  Dev@Example.COM ", Password));

        var user = Assert.Single(await UsersAsync());
        Assert.Equal(Email, user.Email);                                  // trimmed and lower-cased, as login looks it up
        Assert.NotEqual(Password, user.PasswordHash);                     // never stored in plain text
        Assert.True(BCrypt.Net.BCrypt.Verify(Password, user.PasswordHash));
        Assert.False(user.CanEditQuotes);                                 // least privilege unless explicitly granted
    }

    [Theory]
    [InlineData("true", true)]
    [InlineData("false", false)]
    [InlineData(null, false)]
    public async Task Seed_WritePermission_IsGrantedOnlyWhenExplicitlyTrue(string? setting, bool expected)
    {
        await SeedAsync(Config(Email, Password, setting));

        Assert.Equal(expected, Assert.Single(await UsersAsync()).CanEditQuotes);
    }

    [Fact]
    public async Task Seed_UserAlreadyExists_IsNeverModified_SoARevokedPermissionIsNotRestored()
    {
        // The documented guarantee: restarting the app with Seed:CanEditQuotes=true must not re-grant write access
        // that was revoked, nor overwrite a changed password, nor create a duplicate.
        await TestAuth.SeedUserAsync(_factory.Services, Email, "Original-Password-1!", canEditQuotes: false);
        var before = Assert.Single(await UsersAsync());

        await SeedAsync(Config(" DEV@example.com", Password, "true")); // different case/whitespace: still the same user

        var after = Assert.Single(await UsersAsync());
        Assert.Equal(before.Id, after.Id);
        Assert.Equal(before.PasswordHash, after.PasswordHash);
        Assert.False(after.CanEditQuotes);
    }

    [Fact]
    public async Task Seed_RunTwice_IsIdempotent()
    {
        // Bug protected: a second start would hit the unique email index and crash the application at startup.
        await SeedAsync(Config(Email, Password, "true"));
        await SeedAsync(Config(Email, Password, "true"));

        Assert.Single(await UsersAsync());
    }

    private sealed class FakeEnvironment(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "QuotesApi";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = null!;
    }
}
