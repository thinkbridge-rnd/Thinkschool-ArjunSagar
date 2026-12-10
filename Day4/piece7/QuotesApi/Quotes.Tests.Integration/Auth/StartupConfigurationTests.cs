using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Options;

namespace Quotes.Tests.Integration;

/// <summary>
/// Authentication settings are validated when the host starts (ValidateOnStart). A misconfigured key or tenant must stop
/// the application immediately, not surface later as a login that mysteriously fails or, worse, a weak key in use.
/// </summary>
[Collection(IntegrationCollection.Name)]
public class StartupConfigurationTests
{
    private const string ValidTenant = "6de636ec-6533-4da8-8c47-0a750a13d094";

    private static OptionsValidationException StartupFailure(Action<IWebHostBuilder> misconfigure)
    {
        using var factory = new QuotesApiFactory();
        var broken = factory.WithWebHostBuilder(misconfigure);

        var thrown = Assert.ThrowsAny<Exception>(() => broken.CreateClient());

        for (var e = thrown; e is not null; e = e.InnerException)
            if (e is OptionsValidationException validation) return validation;
        throw new Xunit.Sdk.XunitException($"Startup failed, but not with an options validation error: {thrown}");
    }

    [Theory]
    [InlineData("c2hvcnQ=")]                                   // valid base64, but only 5 bytes
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA==")] // 31 bytes: one short of 256 bits
    [InlineData("this is not base64 !!")]
    public void Startup_WeakOrMalformedJwtSigningKey_IsRejected_WithoutEchoingTheKey(string signingKey)
    {
        var failure = StartupFailure(b => b.UseSetting("Jwt:SigningKey", signingKey));

        Assert.Contains(failure.Failures, f => f.Contains("Jwt:SigningKey must be a base64-encoded value of at least 256 bits"));
        Assert.DoesNotContain(signingKey, failure.Message);
    }

    [Fact]
    public void Startup_ValidJwtSigningKey_Starts()
    {
        using var factory = new QuotesApiFactory();
        using var client = factory.WithWebHostBuilder(b => b.UseSetting("Jwt:SigningKey", Convert.ToBase64String(new byte[32]))).CreateClient();

        Assert.NotNull(client); // the control: the rejections above are caused by the key, not by the test setup
    }

    [Theory]
    [InlineData("common", ValidTenant)]               // multi-tenant aliases are deliberately not accepted
    [InlineData("organizations", ValidTenant)]
    [InlineData("{6de636ec-6533-4da8-8c47-0a750a13d094}", ValidTenant)] // braces form
    [InlineData("6de636ec65334da88c470a750a13d094", ValidTenant)]       // no-hyphen form
    [InlineData(ValidTenant, "not-a-guid")]            // tenant fine, client id wrong
    [InlineData(ValidTenant, "9b0f11e02c26427e90adae88461802e1")]
    public void Startup_EntraTenantOrClientIdNotAGuid_IsRejected(string tenantId, string clientId)
    {
        var failure = StartupFailure(b =>
        {
            b.UseSetting("Entra:TenantId", tenantId);
            b.UseSetting("Entra:ClientId", clientId);
        });

        Assert.Contains(failure.Failures, f => f.Contains("Entra:TenantId and Entra:ClientId must be GUIDs."));
    }

    [Fact]
    public void Startup_EntraTenantAndClientIdAreGuids_Starts()
    {
        using var factory = new QuotesApiFactory();
        using var client = factory.WithWebHostBuilder(b =>
        {
            b.UseSetting("Entra:TenantId", "11111111-2222-3333-4444-555555555555");
            b.UseSetting("Entra:ClientId", "66666666-7777-8888-9999-000000000000");
        }).CreateClient();

        Assert.NotNull(client);
    }
}
