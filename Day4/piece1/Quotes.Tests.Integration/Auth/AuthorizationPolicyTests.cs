using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using QuotesApi.Authorization;
using QuotesApi.Data;
using QuotesApi.Models;
using QuotesApi.Services;

namespace Quotes.Tests.Integration;

/// <summary>
/// Day 3 Task 2. Policy 1 "can-edit-quotes" (claim-based) and policy 2 "can-delete-own-quote"
/// (resource-based custom requirement), exercised through the real dual-authentication middleware.
/// 401 = not authenticated, 403 = authenticated but a policy failed, 404 = no such quote.
/// </summary>
[Collection(IntegrationCollection.Name)]
public class AuthorizationPolicyTests : IDisposable
{
    // Every test gets its own host, database, clock and clients.
    private readonly QuotesApiFactory _factory = new(entra: true);

    public void Dispose() => _factory.Dispose();

    private static readonly object NewQuote = new { author = "A", text = "Hello" };

    private static string Internal(string sub, string? scope = TestAuth.QuotesWrite, IEnumerable<Claim>? extra = null) =>
        TestAuth.CreateToken(DateTime.UtcNow.AddMinutes(-1), DateTime.UtcNow.AddMinutes(10),
            subject: sub, scope: scope, extraClaims: extra);

    private static string Entra(string? oid, string? scp = EntraTestAuth.DefaultScp, IEnumerable<Claim>? extra = null) =>
        EntraTestAuth.EntraToken(oid: oid, scp: scp, extraClaims: extra);

    private Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, string? token, object? body = null) =>
        _factory.CreateClient().SendAsync(TestAuth.Request(method, url, token, body));

    private async Task<int> CreateAsync(string token)
    {
        var res = await SendAsync(HttpMethod.Post, "/api/quotes", token, NewQuote);
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        return (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
    }

    private async Task<T> InDbAsync<T>(Func<QuotesDbContext, Task<T>> query)
    {
        using var scope = _factory.Services.CreateScope();
        return await query(scope.ServiceProvider.GetRequiredService<QuotesDbContext>());
    }

    private Task<Quote> RowAsync(int id) =>
        InDbAsync(db => db.Quotes.IgnoreQueryFilters().AsNoTracking().SingleAsync(q => q.Id == id));

    private Task<int> CountAsync() =>
        InDbAsync(db => db.Quotes.IgnoreQueryFilters().CountAsync());

    private async Task<int> InsertLegacyQuoteAsync()
    {
        // Simulates a row from before ownership existed: both owner columns NULL.
        await InDbAsync(async db =>
            await db.Database.ExecuteSqlRawAsync(
                "INSERT INTO Quotes (Author, Text, IsDeleted) VALUES ('Legacy', 'Old quote', 0)"));
        return await InDbAsync(db => db.Quotes.IgnoreQueryFilters().MaxAsync(q => q.Id));
    }

    // =====================================================================
    // Policy 1: can-edit-quotes (claim-based)  -> 403 when the scope is missing
    // =====================================================================

    [Fact]
    public async Task CanEditQuotes_InternalWithoutScope_Create_Returns403_AndWritesNothing()
    {
        var before = await CountAsync();

        var res = await SendAsync(HttpMethod.Post, "/api/quotes", Internal("u-noscope", scope: null), NewQuote);

        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
        Assert.Equal(before, await CountAsync());
    }

    [Fact]
    public async Task CanEditQuotes_InternalWithScope_Create_Returns201()
    {
        var id = await CreateAsync(Internal("u-writer"));
        Assert.True(id > 0);
    }

    [Fact]
    public async Task CanEditQuotes_InternalWithoutScope_Delete_Returns403_AndRowUntouched()
    {
        var id = await CreateAsync(Internal("u-del-noscope"));

        var res = await SendAsync(HttpMethod.Delete, $"/api/quotes/{id}", Internal("u-del-noscope", scope: null));

        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
        Assert.False((await RowAsync(id)).IsDeleted);
    }

    [Fact]
    public async Task CanEditQuotes_EntraWithOnlyQuotesAccess_Returns403()
    {
        var before = await CountAsync();

        var res = await SendAsync(HttpMethod.Post, "/api/quotes", Entra("o-access", scp: "quotes.access"), NewQuote);

        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
        Assert.Equal(before, await CountAsync());
    }

    [Fact]
    public async Task CanEditQuotes_EntraWithWriteScope_Returns201_AndSpaceSeparatedScpIsSplit()
    {
        // quotes.access comes first, so the write scope is only found if scp was split correctly.
        Assert.True(await CreateAsync(Entra("o-writer", scp: "quotes.access quotes.write")) > 0);
        Assert.True(await CreateAsync(Entra("o-writer", scp: "quotes.write")) > 0);
        Assert.True(await CreateAsync(Entra("o-writer", scp: "  quotes.access   quotes.write ")) > 0);
    }

    [Fact]
    public async Task CanEditQuotes_EntraWithoutScp_AppOnlyStyleToken_Returns403() =>
        Assert.Equal(HttpStatusCode.Forbidden,
            (await SendAsync(HttpMethod.Post, "/api/quotes", Entra("o-app", scp: null), NewQuote)).StatusCode);

    [Theory]
    [InlineData("quotes.writer")]
    [InlineData("xquotes.write")]
    [InlineData("quotes.write.all")]
    [InlineData("Quotes.Write")]
    [InlineData("QUOTES.WRITE")]
    [InlineData("quotes.writ")]
    public async Task CanEditQuotes_EntraScopeMustMatchExactly(string scp) =>
        Assert.Equal(HttpStatusCode.Forbidden,
            (await SendAsync(HttpMethod.Post, "/api/quotes", Entra("o-exact", scp: $"quotes.access {scp}"), NewQuote)).StatusCode);

    [Theory]
    [InlineData("quotes.writer")]
    [InlineData("Quotes.Write")]
    [InlineData("quotes.access quotes.write")] // one whole value: internal scopes are never split
    public async Task CanEditQuotes_InternalScopeMustMatchExactly(string scope) =>
        Assert.Equal(HttpStatusCode.Forbidden,
            (await SendAsync(HttpMethod.Post, "/api/quotes", Internal("u-exact", scope: scope), NewQuote)).StatusCode);

    [Fact]
    public async Task CanEditQuotes_EntraTokenCannotSmuggleScopeClaim()
    {
        // A raw `scope` claim in an Entra token is discarded; only `scp` can grant anything.
        var token = Entra("o-smuggle", scp: "quotes.access", extra: new[] { new Claim("scope", "quotes.write") });

        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(HttpMethod.Post, "/api/quotes", token, NewQuote)).StatusCode);
    }

    [Fact]
    public async Task CanEditQuotes_InternalTokenScpClaimIsIgnored()
    {
        // `scp` is an Entra convention; the internal scheme does not translate it into a permission.
        var token = Internal("u-scp", scope: null, extra: new[] { new Claim("scp", "quotes.write") });

        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(HttpMethod.Post, "/api/quotes", token, NewQuote)).StatusCode);
    }

    [Fact]
    public async Task CanEditQuotes_ForbiddenResponse_IsProblemDetails403()
    {
        var res = await SendAsync(HttpMethod.Post, "/api/quotes", Internal("u-pd", scope: null), NewQuote);

        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
        Assert.Equal(403, (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetInt32());
    }

    // =====================================================================
    // Login and refresh issue the CURRENT permission
    // =====================================================================

    private async Task<(string Access, string Refresh)> LoginAsync(string email)
    {
        var res = await _factory.CreateClient().PostAsJsonAsync("/api/auth/login", new { email, password = TestAuth.Password });
        res.EnsureSuccessStatusCode();
        var body = await res.Content.ReadFromJsonAsync<JsonElement>();
        return (body.GetProperty("access_token").GetString()!, body.GetProperty("refresh_token").GetString()!);
    }

    private async Task<string> RefreshAsync(string refresh)
    {
        var res = await _factory.CreateClient().PostAsJsonAsync("/api/auth/refresh", new { refresh_token = refresh });
        res.EnsureSuccessStatusCode();
        var body = await res.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("access_token").GetString()!;
    }

    private static string[] ScopesIn(string accessToken) =>
        new JsonWebTokenHandler().ReadJsonWebToken(accessToken).Claims
            .Where(c => c.Type == "scope").Select(c => c.Value).ToArray();

    private Task SetPermissionAsync(string email, bool allowed) =>
        InDbAsync(async db => await db.Users.Where(u => u.Email == email)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.CanEditQuotes, allowed)));

    [Fact]
    public async Task Login_UserWithoutPermission_GetsNoScope_AndIsForbidden()
    {
        const string email = "readonly@example.com";
        await TestAuth.SeedUserAsync(_factory.Services, email, canEditQuotes: false);

        var (access, _) = await LoginAsync(email);

        Assert.Empty(ScopesIn(access));
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(HttpMethod.Post, "/api/quotes", access, NewQuote)).StatusCode);
    }

    [Fact]
    public async Task Login_PermittedUser_GetsWriteScope_AndOwnsWhatTheyCreate()
    {
        const string email = "writer@example.com";
        await TestAuth.SeedUserAsync(_factory.Services, email, canEditQuotes: true);
        var userId = await InDbAsync(db => db.Users.Where(u => u.Email == email).Select(u => u.Id).SingleAsync());

        var (access, _) = await LoginAsync(email);
        var id = await CreateAsync(access);

        Assert.Equal(new[] { "quotes.write" }, ScopesIn(access));
        var row = await RowAsync(id);
        Assert.Equal(TestAuth.Issuer, row.CreatedByIssuer);
        Assert.Equal(userId.ToString(), row.CreatedBySubject);
    }

    [Fact]
    public async Task Refresh_ReflectsCurrentPermission_RevokeThenRegrant()
    {
        const string email = "rotating@example.com";
        await TestAuth.SeedUserAsync(_factory.Services, email, canEditQuotes: true);
        var (access, refresh) = await LoginAsync(email);
        Assert.Equal(new[] { "quotes.write" }, ScopesIn(access));

        await SetPermissionAsync(email, false);
        access = await RefreshAsync(refresh);
        // Next refresh token is needed for the next rotation.
        Assert.Empty(ScopesIn(access));
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(HttpMethod.Post, "/api/quotes", access, NewQuote)).StatusCode);
    }

    [Fact]
    public async Task Refresh_AfterRegrant_IssuesWriteScopeAgain()
    {
        const string email = "regrant@example.com";
        await TestAuth.SeedUserAsync(_factory.Services, email, canEditQuotes: false);
        var res = await _factory.CreateClient().PostAsJsonAsync("/api/auth/login", new { email, password = TestAuth.Password });
        var body = await res.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Empty(ScopesIn(body.GetProperty("access_token").GetString()!));

        await SetPermissionAsync(email, true);
        var access = await RefreshAsync(body.GetProperty("refresh_token").GetString()!);

        Assert.Equal(new[] { "quotes.write" }, ScopesIn(access));
        Assert.True(await CreateAsync(access) > 0);
    }

    // =====================================================================
    // Policy 2: can-delete-own-quote (resource-based)  -> 403 when not the creator
    // =====================================================================

    [Fact]
    public async Task CanDeleteOwnQuote_InternalOwner_Delete_Returns204_AndSoftDeletes()
    {
        var token = Internal("owner-1");
        var id = await CreateAsync(token);

        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(HttpMethod.Delete, $"/api/quotes/{id}", token)).StatusCode);

        Assert.True((await RowAsync(id)).IsDeleted);
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Get, $"/api/quotes/{id}", null)).StatusCode);
    }

    [Fact]
    public async Task CanDeleteOwnQuote_AnotherPermittedInternalUser_Returns403_AndRowUntouched()
    {
        var id = await CreateAsync(Internal("owner-2"));

        var res = await SendAsync(HttpMethod.Delete, $"/api/quotes/{id}", Internal("intruder-2"));

        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
        Assert.False((await RowAsync(id)).IsDeleted);
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(HttpMethod.Get, $"/api/quotes/{id}", null)).StatusCode);
    }

    [Fact]
    public async Task CanDeleteOwnQuote_EntraOwner_Returns204()
    {
        var token = Entra("entra-owner-3");
        var id = await CreateAsync(token);

        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(HttpMethod.Delete, $"/api/quotes/{id}", token)).StatusCode);
        Assert.True((await RowAsync(id)).IsDeleted);
    }

    [Fact]
    public async Task CanDeleteOwnQuote_AnotherPermittedEntraUser_Returns403_AndRowUntouched()
    {
        var id = await CreateAsync(Entra("entra-owner-4"));

        var res = await SendAsync(HttpMethod.Delete, $"/api/quotes/{id}", Entra("entra-intruder-4"));

        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
        Assert.False((await RowAsync(id)).IsDeleted);
    }

    [Fact]
    public async Task CanDeleteOwnQuote_OwnerWithoutWriteScope_Returns403_FromTheFirstPolicy()
    {
        var id = await CreateAsync(Internal("owner-5"));

        var res = await SendAsync(HttpMethod.Delete, $"/api/quotes/{id}", Internal("owner-5", scope: null));

        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
        Assert.False((await RowAsync(id)).IsDeleted);
    }

    [Fact]
    public async Task OwnerIsStoredAsIssuerAndSubject_ForBothProviders()
    {
        var internalRow = await RowAsync(await CreateAsync(Internal("sub-stored")));
        var entraRow = await RowAsync(await CreateAsync(Entra("oid-stored")));

        Assert.Equal((TestAuth.Issuer, "sub-stored"), (internalRow.CreatedByIssuer, internalRow.CreatedBySubject));
        Assert.Equal((EntraTestAuth.EntraIssuer, "oid-stored"), (entraRow.CreatedByIssuer, entraRow.CreatedBySubject));
    }

    [Fact]
    public async Task Owner_IsTakenFromTokenNeverFromRequestBody()
    {
        var token = Internal("real-creator");
        var res = await SendAsync(HttpMethod.Post, "/api/quotes", token, new
        {
            author = "A", text = "T",
            createdBySubject = "forged", createdByIssuer = "forged", ownerId = "forged", owner = "forged",
        });
        var id = (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();

        var row = await RowAsync(id);
        Assert.Equal("real-creator", row.CreatedBySubject);
        Assert.Equal(TestAuth.Issuer, row.CreatedByIssuer);
    }

    // ---- cross-issuer identity isolation ----

    [Fact]
    public async Task CrossIssuer_SameSubjectString_InternalCannotDeleteEntraQuote()
    {
        var id = await CreateAsync(Entra("shared-id-6"));

        var res = await SendAsync(HttpMethod.Delete, $"/api/quotes/{id}", Internal("shared-id-6"));

        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
        Assert.False((await RowAsync(id)).IsDeleted);
    }

    [Fact]
    public async Task CrossIssuer_SameSubjectString_EntraCannotDeleteInternalQuote()
    {
        var id = await CreateAsync(Internal("shared-id-7"));

        var res = await SendAsync(HttpMethod.Delete, $"/api/quotes/{id}", Entra("shared-id-7"));

        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
        Assert.False((await RowAsync(id)).IsDeleted);
    }

    [Fact]
    public async Task CrossIssuer_EntraIdentityIsOidNotSub()
    {
        // Entra user whose `sub` equals the internal owner's sub, but with a different oid.
        var id = await CreateAsync(Internal("owner-8"));
        var entra = EntraTestAuth.EntraToken(oid: "different-oid", sub: "owner-8");

        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(HttpMethod.Delete, $"/api/quotes/{id}", entra)).StatusCode);
        Assert.False((await RowAsync(id)).IsDeleted);
    }

    [Fact]
    public async Task CrossIssuer_InternalIdentityIsSubNotOid()
    {
        // Internal token that carries the Entra owner's oid as an extra claim must not match it.
        var id = await CreateAsync(Entra("entra-owner-9"));
        var internalToken = Internal("someone-else-9", extra: new[] { new Claim("oid", "entra-owner-9") });

        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(HttpMethod.Delete, $"/api/quotes/{id}", internalToken)).StatusCode);
        Assert.False((await RowAsync(id)).IsDeleted);
    }

    [Fact]
    public async Task CrossIssuer_ForgedIssuerWithWrongKey_Returns401_NotAnOwnerMatch()
    {
        var id = await CreateAsync(Entra("entra-owner-10"));
        var forged = EntraTestAuth.EntraToken(signWith: EntraTestAuth.OtherRsa, oid: "entra-owner-10");

        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync(HttpMethod.Delete, $"/api/quotes/{id}", forged)).StatusCode);
        Assert.False((await RowAsync(id)).IsDeleted);
    }

    [Fact]
    public async Task EntraTokenWithoutOid_CannotCreate_Returns403_AndWritesNothing()
    {
        var before = await CountAsync();

        var res = await SendAsync(HttpMethod.Post, "/api/quotes", Entra(oid: null), NewQuote);

        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
        Assert.Equal(before, await CountAsync());
    }

    [Fact]
    public async Task EntraTokenWithoutOid_CannotDeleteEvenIfSubMatches()
    {
        var id = await CreateAsync(Internal("owner-11"));
        var token = EntraTestAuth.EntraToken(oid: null, sub: "owner-11");

        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(HttpMethod.Delete, $"/api/quotes/{id}", token)).StatusCode);
        Assert.False((await RowAsync(id)).IsDeleted);
    }

    // ---- legacy quotes ----

    [Fact]
    public async Task LegacyQuote_HasNoOwner_DeleteIsDeniedForEveryone_ButStillReadable()
    {
        var id = await InsertLegacyQuoteAsync();

        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(HttpMethod.Delete, $"/api/quotes/{id}", Internal("anyone"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(HttpMethod.Delete, $"/api/quotes/{id}", Entra("anyone"))).StatusCode);

        var row = await RowAsync(id);
        Assert.False(row.IsDeleted);
        Assert.Null(row.CreatedByIssuer);
        Assert.Null(row.CreatedBySubject);
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(HttpMethod.Get, $"/api/quotes/{id}", null)).StatusCode);
    }

    // ---- 404 for missing / already deleted ----

    [Fact]
    public async Task Delete_MissingQuote_WithWritePermission_Returns404() =>
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Delete, "/api/quotes/987654", Internal("u-404"))).StatusCode);

    [Fact]
    public async Task Delete_AlreadyDeletedQuote_Returns404_EvenForTheOwner()
    {
        var token = Internal("owner-12");
        var id = await CreateAsync(token);
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(HttpMethod.Delete, $"/api/quotes/{id}", token)).StatusCode);

        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(HttpMethod.Delete, $"/api/quotes/{id}", token)).StatusCode);
    }

    [Fact]
    public async Task Delete_MissingQuote_WithoutWritePermission_Returns403_SoExistenceIsNotRevealed() =>
        Assert.Equal(HttpStatusCode.Forbidden,
            (await SendAsync(HttpMethod.Delete, "/api/quotes/987654", Internal("u-noscope-404", scope: null))).StatusCode);

    // ---- anonymous / invalid tokens: 401, and nothing changes ----

    [Fact]
    public async Task Anonymous_Create_Returns401_AndWritesNothing()
    {
        var before = await CountAsync();

        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync(HttpMethod.Post, "/api/quotes", null, NewQuote)).StatusCode);
        Assert.Equal(before, await CountAsync());
    }

    [Fact]
    public async Task Anonymous_Delete_Returns401_ForExistingAndMissingQuotes()
    {
        var id = await CreateAsync(Internal("owner-13"));

        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync(HttpMethod.Delete, $"/api/quotes/{id}", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync(HttpMethod.Delete, "/api/quotes/987654", null)).StatusCode);
        Assert.False((await RowAsync(id)).IsDeleted);
    }

    [Fact]
    public async Task InvalidOrExpiredTokens_Delete_Return401_AndRowUntouched()
    {
        var id = await CreateAsync(Internal("owner-14"));
        var tokens = new[]
        {
            TestAuth.ExpiredToken(),
            TestAuth.CreateToken(DateTime.UtcNow.AddMinutes(-1), DateTime.UtcNow.AddMinutes(10),
                key: RandomNumberGenerator.GetBytes(32), subject: "owner-14"),
            EntraTestAuth.EntraToken(expires: DateTime.UtcNow.AddSeconds(-5), notBefore: DateTime.UtcNow.AddHours(-1)),
            "not-a-jwt",
        };

        foreach (var token in tokens)
            Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync(HttpMethod.Delete, $"/api/quotes/{id}", token)).StatusCode);

        Assert.False((await RowAsync(id)).IsDeleted);
    }

    // ---- public GETs unchanged; ownership never leaks ----

    [Fact]
    public async Task PublicGets_StayAnonymous_AndNeverExposeOwnership()
    {
        var id = await CreateAsync(Internal("secret-subject-15"));
        var http = _factory.CreateClient();

        var createRes = await SendAsync(HttpMethod.Post, "/api/quotes", Entra("secret-oid-15"), NewQuote);
        var bodies = new[]
        {
            await createRes.Content.ReadAsStringAsync(),
            await http.GetStringAsync($"/api/quotes/{id}"),
            await http.GetStringAsync("/api/quotes?page=1&size=100"),
        };

        foreach (var body in bodies)
        {
            Assert.DoesNotContain("secret-subject-15", body);
            Assert.DoesNotContain("secret-oid-15", body);
            Assert.DoesNotContain(TestAuth.Issuer, body);
            Assert.DoesNotContain("login.microsoftonline.com", body);
            Assert.DoesNotContain("createdBy", body, StringComparison.OrdinalIgnoreCase);
        }
    }

    // ---- DI registration and identity resolution ----

    [Fact]
    public void Handler_IsRegisteredWithDI_AndBothPoliciesAreNamed()
    {
        var handlers = _factory.Services.GetServices<Microsoft.AspNetCore.Authorization.IAuthorizationHandler>();
        Assert.Contains(handlers, h => h is QuoteOwnerHandler);

        var options = _factory.Services.GetRequiredService<IOptions<Microsoft.AspNetCore.Authorization.AuthorizationOptions>>().Value;
        Assert.NotNull(options.GetPolicy(Policies.CanEditQuotes));
        Assert.NotNull(options.GetPolicy(Policies.CanDeleteOwnQuote));
    }

    [Fact]
    public void QuoteOwners_RejectsUnknownIssuer_MissingOrDuplicateSubject()
    {
        var jwt = _factory.Services.GetRequiredService<IOptions<JwtOptions>>().Value;
        var entra = _factory.Services.GetRequiredService<IOptions<EntraOptions>>().Value;

        static ClaimsPrincipal P(params (string, string)[] claims) =>
            new(new ClaimsIdentity(claims.Select(c => new Claim(c.Item1, c.Item2)), "test"));

        Assert.Equal(new QuoteOwner(jwt.Issuer, "1"), QuoteOwners.FromPrincipal(P(("iss", jwt.Issuer), ("sub", "1")), jwt, entra));
        Assert.Equal(new QuoteOwner(entra.Authority, "o"), QuoteOwners.FromPrincipal(P(("iss", entra.Authority), ("oid", "o")), jwt, entra));

        Assert.Null(QuoteOwners.FromPrincipal(P(("iss", "https://evil"), ("sub", "1"), ("oid", "1")), jwt, entra));
        Assert.Null(QuoteOwners.FromPrincipal(P(("sub", "1")), jwt, entra));
        Assert.Null(QuoteOwners.FromPrincipal(P(("iss", jwt.Issuer)), jwt, entra));
        Assert.Null(QuoteOwners.FromPrincipal(P(("iss", jwt.Issuer), ("sub", "1"), ("sub", "2")), jwt, entra));
        Assert.Null(QuoteOwners.FromPrincipal(P(("iss", entra.Authority), ("sub", "1")), jwt, entra));
    }
}
