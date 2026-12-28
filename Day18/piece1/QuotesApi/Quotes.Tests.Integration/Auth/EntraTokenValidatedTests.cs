using System.Security.Claims;
using System.Security.Principal;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using QuotesApi.Extensions;

namespace Quotes.Tests.Integration;

/// <summary>
/// The Entra handler's OnTokenValidated hook turns the trusted `scp` claim into the application's `scope` claim.
/// The end-to-end cases live in DualAuthTests; these pin how the hook behaves for principals it cannot normalise.
/// </summary>
[Collection(IntegrationCollection.Name)]
public class EntraTokenValidatedTests : IDisposable
{
    private readonly QuotesApiFactory _factory = new(entra: true);

    public void Dispose() => _factory.Dispose();

    private Task RunHookAsync(ClaimsPrincipal? principal)
    {
        _factory.CreateClient(); // start the host so the configured options exist
        var options = _factory.Services.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>().Get(AuthSchemes.Entra);
        var scheme = new AuthenticationScheme(AuthSchemes.Entra, null, typeof(JwtBearerHandler));
        var context = new TokenValidatedContext(new DefaultHttpContext(), scheme, options) { Principal = principal };
        return options.Events.TokenValidated(context);
    }

    [Fact]
    public async Task TokenValidated_ClaimsIdentity_GrantsOnlyAllowedScopesFromScp_AndDropsAForgedScopeClaim()
    {
        var identity = new ClaimsIdentity(new[]
        {
            new Claim("scope", "quotes.write"), // a `scope` already in the token must never be trusted
            new Claim("scp", "other.thing"),
        }, "test");

        await RunHookAsync(new ClaimsPrincipal(identity));

        Assert.DoesNotContain(identity.Claims, c => c.Type == "scope");
    }

    [Fact]
    public async Task TokenValidated_NoPrincipal_DoesNotThrow()
    {
        // A NullReferenceException here would turn a validated token into a 500 instead of a normal response.
        await RunHookAsync(principal: null);
    }

    [Fact]
    public async Task TokenValidated_IdentityThatIsNotAClaimsIdentity_IsLeftUntouched_AndDoesNotThrow()
    {
        // Guards the type test in the hook: an unconditional cast would throw InvalidCastException here.
        var principal = new PlainIdentityPrincipal();

        await RunHookAsync(principal);

        Assert.Empty(principal.Claims);
    }

    private sealed class PlainIdentityPrincipal : ClaimsPrincipal
    {
        public override IIdentity Identity { get; } = new PlainIdentity();
    }

    private sealed class PlainIdentity : IIdentity
    {
        public string AuthenticationType => "plain";
        public bool IsAuthenticated => true;
        public string Name => "plain";
    }
}
