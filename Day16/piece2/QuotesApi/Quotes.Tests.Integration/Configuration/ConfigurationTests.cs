using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using QuotesApi.Extensions;
using QuotesApi.Services;

namespace Quotes.Tests.Integration;

/// <summary>
/// Configuration precedence and the "no secrets in Git" rule, using the application's real JwtOptions registration.
/// </summary>
[Collection(IntegrationCollection.Name)]
public class ConfigurationTests
{
    private const string EnvVariable = "Jwt__AccessTokenMinutes";

    /// <summary>
    /// A real host builder (Development) over a temporary content root. The key, issuer and audience come from an in-memory
    /// source that does not touch AccessTokenMinutes, so the random test key is the only "secret" and nothing is read from the machine's user secrets.
    /// </summary>
    private static async Task<int> AccessTokenMinutesAsync(string defaultJson, string? developmentJson)
    {
        var root = Directory.CreateTempSubdirectory("quotes-config-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(root, "appsettings.json"), defaultJson);
            if (developmentJson is not null)
                File.WriteAllText(Path.Combine(root, "appsettings.Development.json"), developmentJson);

            var builder = WebApplication.CreateBuilder(new WebApplicationOptions { ContentRootPath = root, EnvironmentName = "Development" });
            Assert.DoesNotContain(builder.Configuration.Sources.OfType<JsonConfigurationSource>(),
                s => s.Path!.Contains("secrets.json", StringComparison.OrdinalIgnoreCase)); // user secrets are not part of this test
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:Issuer"] = "i", ["Jwt:Audience"] = "a", ["Jwt:SigningKey"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
            });
            builder.Services.AddJwtAuth(builder.Configuration);

            // Only the options are resolved (a full Build() would also validate unrelated services such as the database).
            await using var services = builder.Services.BuildServiceProvider();
            return services.GetRequiredService<IOptions<JwtOptions>>().Value.AccessTokenMinutes;
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task Precedence_EnvironmentVariable_BeatsEnvironmentJson_BeatsDefaultJson()
    {
        const string defaultJson = """{ "Jwt": { "AccessTokenMinutes": 15 }, "Entra": { "TenantId": "x", "ClientId": "y" } }""";
        const string developmentJson = """{ "Jwt": { "AccessTokenMinutes": 30 } }""";
        var saved = Environment.GetEnvironmentVariable(EnvVariable);
        try
        {
            Environment.SetEnvironmentVariable(EnvVariable, null);
            Assert.Equal(15, await AccessTokenMinutesAsync(defaultJson, developmentJson: null));      // appsettings.json
            Assert.Equal(30, await AccessTokenMinutesAsync(defaultJson, developmentJson));            // appsettings.Development.json
            Environment.SetEnvironmentVariable(EnvVariable, "45");
            Assert.Equal(45, await AccessTokenMinutesAsync(defaultJson, developmentJson));            // environment variable
        }
        finally
        {
            Environment.SetEnvironmentVariable(EnvVariable, saved);
        }
    }

    [Fact]
    public void ShippedSettings_ContainNoSigningKey_AndBindToTheDocumentedJwtDefaults()
    {
        using var factory = new QuotesApiFactory();
        var contentRoot = factory.Services.GetRequiredService<IWebHostEnvironment>().ContentRootPath;
        var files = new[] { "appsettings.json", "appsettings.Development.json" }.Select(f => Path.Combine(contentRoot, f)).ToArray();

        foreach (var file in files)
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            if (doc.RootElement.TryGetProperty("Jwt", out var jwt))
                Assert.False(jwt.TryGetProperty("SigningKey", out _), $"{Path.GetFileName(file)} must not contain Jwt:SigningKey (use user secrets or an environment variable).");
        }

        var shipped = new ConfigurationBuilder().AddJsonFile(files[0]).Build().GetSection(JwtOptions.SectionName).Get<JwtOptions>()!;
        Assert.Equal("QuotesApi", shipped.Issuer);
        Assert.Equal("QuotesApi.Clients", shipped.Audience);
        Assert.Equal(15, shipped.AccessTokenMinutes);
        Assert.Equal(7, shipped.RefreshTokenDays);
        Assert.Null(shipped.SigningKey);
    }
}
