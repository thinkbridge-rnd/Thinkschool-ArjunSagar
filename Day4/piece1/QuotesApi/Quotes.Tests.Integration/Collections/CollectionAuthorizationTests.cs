using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using QuotesApi.Data;
using QuotesApi.Models;

namespace Quotes.Tests.Integration;

/// <summary>
/// Day 3 Task 3. Collection mutations: "can-edit-quotes" (claim) then "can-modify-own-collection"
/// (resource, issuer + subject), through the real dual-authentication middleware.
/// 401 = not authenticated, 403 = authenticated but a policy failed, 404 = no such collection.
/// Every denied request also asserts the database was not modified.
/// </summary>
[Collection(IntegrationCollection.Name)]
public class CollectionAuthorizationTests : IDisposable
{
    // Every test gets its own host, database, clock and clients.
    private readonly QuotesApiFactory _factory = new(entra: true);

    public void Dispose() => _factory.Dispose();

    public static TheoryData<string> Mutations => new() { "create", "add-item", "remove-item" };

    private static string Internal(string sub, string? scope = TestAuth.QuotesWrite, IEnumerable<Claim>? extra = null) =>
        TestAuth.CreateToken(DateTime.UtcNow.AddMinutes(-1), DateTime.UtcNow.AddMinutes(10),
            subject: sub, scope: scope, extraClaims: extra);

    private static string Entra(string? oid, string? scp = EntraTestAuth.DefaultScp) =>
        EntraTestAuth.EntraToken(oid: oid, scp: scp);

    private Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, string? token, object? body = null) =>
        _factory.CreateClient().SendAsync(TestAuth.Request(method, url, token, body));

    private async Task<int> CreateIdAsync(string url, string token, object body)
    {
        var res = await SendAsync(HttpMethod.Post, url, token, body);
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        return (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
    }

    private Task<int> NewQuoteAsync(string token) =>
        CreateIdAsync("/api/quotes", token, new { author = "A", text = "Hello" });

    private Task<int> NewCollectionAsync(string token, string name = "Favourites") =>
        CreateIdAsync("/api/collections", token, new { name });

    private async Task<T> InDbAsync<T>(Func<QuotesDbContext, Task<T>> query)
    {
        using var scope = _factory.Services.CreateScope();
        return await query(scope.ServiceProvider.GetRequiredService<QuotesDbContext>());
    }

    private Task<Collection> RowAsync(int id) =>
        InDbAsync(db => db.Collections.AsNoTracking().SingleAsync(c => c.Id == id));

    private Task<int> CollectionCountAsync() => InDbAsync(db => db.Collections.CountAsync());

    private async Task<int> ItemCountAsync(int id) => (await RowAsync(id)).Items.Count;

    private async Task<int> InsertLegacyCollectionAsync()
    {
        // A row from before ownership existed: only the old int OwnerId, both identity columns NULL.
        await InDbAsync(async db =>
            await db.Database.ExecuteSqlRawAsync("INSERT INTO Collections (Name, OwnerId) VALUES ('Legacy', 42)"));
        return await InDbAsync(db => db.Collections.MaxAsync(c => c.Id));
    }

    /// <summary>Sends the named mutation. For add/remove the collection is expected to already hold the quote when removing.</summary>
    private Task<HttpResponseMessage> MutateAsync(string kind, int collectionId, int quoteId, string? token) => kind switch
    {
        "create" => SendAsync(HttpMethod.Post, "/api/collections", token, new { name = "Brand New" }),
        "add-item" => SendAsync(HttpMethod.Post, $"/api/collections/{collectionId}/items", token, new { quoteId }),
        _ => SendAsync(HttpMethod.Delete, $"/api/collections/{collectionId}/items/{quoteId}", token),
    };

    /// <summary>A collection owned by <paramref name="ownerToken"/> holding one quote (so remove-item has something to remove).</summary>
    private async Task<(int collection, int quote)> OwnedCollectionWithItemAsync(string ownerToken)
    {
        var quote = await NewQuoteAsync(ownerToken);
        var collection = await NewCollectionAsync(ownerToken);
        Assert.Equal(HttpStatusCode.OK,
            (await SendAsync(HttpMethod.Post, $"/api/collections/{collection}/items", ownerToken, new { quoteId = quote })).StatusCode);
        return (collection, quote);
    }

    // =====================================================================
    // Anonymous -> 401, nothing written
    // =====================================================================

    [Theory]
    [MemberData(nameof(Mutations))]
    public async Task Anonymous_Mutation_Returns401_AndWritesNothing(string kind)
    {
        var (collection, quote) = await OwnedCollectionWithItemAsync(Internal("anon-owner"));
        var collections = await CollectionCountAsync();

        var res = await MutateAsync(kind, collection, quote, token: null);

        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
        Assert.Equal(collections, await CollectionCountAsync());
        Assert.Equal(1, await ItemCountAsync(collection));
    }

    // =====================================================================
    // Authenticated but no write permission -> 403 (first policy), nothing written
    // =====================================================================

    [Theory]
    [MemberData(nameof(Mutations))]
    public async Task InternalWithoutWriteScope_Mutation_Returns403_AndWritesNothing(string kind)
    {
        var (collection, quote) = await OwnedCollectionWithItemAsync(Internal("ns-owner"));
        var collections = await CollectionCountAsync();

        // Even the owner's own identity is refused without the scope.
        var res = await MutateAsync(kind, collection, quote, Internal("ns-owner", scope: null));

        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
        Assert.Equal(collections, await CollectionCountAsync());
        Assert.Equal(1, await ItemCountAsync(collection));
    }

    [Theory]
    [MemberData(nameof(Mutations))]
    public async Task EntraWithOnlyQuotesAccess_Mutation_Returns403_AndWritesNothing(string kind)
    {
        var (collection, quote) = await OwnedCollectionWithItemAsync(Entra("o-ns-owner"));
        var collections = await CollectionCountAsync();

        var res = await MutateAsync(kind, collection, quote, Entra("o-ns-owner", scp: "quotes.access"));

        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
        Assert.Equal(collections, await CollectionCountAsync());
        Assert.Equal(1, await ItemCountAsync(collection));
    }

    // =====================================================================
    // Permitted but not the owner -> 403 (second policy), nothing written
    // =====================================================================

    [Theory]
    [InlineData("add-item")]
    [InlineData("remove-item")]
    public async Task AnotherPermittedInternalUser_Returns403_AndItemsUntouched(string kind)
    {
        var (collection, quote) = await OwnedCollectionWithItemAsync(Internal("owner-a"));

        var res = await MutateAsync(kind, collection, quote, Internal("intruder-b"));

        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
        Assert.Equal(1, await ItemCountAsync(collection));
    }

    [Theory]
    [InlineData("add-item")]
    [InlineData("remove-item")]
    public async Task AnotherPermittedEntraUser_Returns403_AndItemsUntouched(string kind)
    {
        var (collection, quote) = await OwnedCollectionWithItemAsync(Entra("o-owner-a"));

        var res = await MutateAsync(kind, collection, quote, Entra("o-intruder-b"));

        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
        Assert.Equal(1, await ItemCountAsync(collection));
    }

    [Theory]
    [InlineData("add-item")]
    [InlineData("remove-item")]
    public async Task CrossIssuer_SameSubjectString_CannotTouchTheOtherIssuersCollection(string kind)
    {
        // Same identifier string "shared-id" under two different issuers is two different people.
        var (internalOwned, internalQuote) = await OwnedCollectionWithItemAsync(Internal("shared-id"));
        var (entraOwned, entraQuote) = await OwnedCollectionWithItemAsync(Entra("shared-id"));

        Assert.Equal(HttpStatusCode.Forbidden,
            (await MutateAsync(kind, internalOwned, internalQuote, Entra("shared-id"))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await MutateAsync(kind, entraOwned, entraQuote, Internal("shared-id"))).StatusCode);

        Assert.Equal(1, await ItemCountAsync(internalOwned));
        Assert.Equal(1, await ItemCountAsync(entraOwned));
    }

    // =====================================================================
    // Authorized owner -> success with the preserved status codes
    // =====================================================================

    [Fact]
    public async Task InternalOwner_CanCreate201_Add200_Remove204()
    {
        var token = Internal("int-owner");
        var quote = await NewQuoteAsync(token);

        var collection = await NewCollectionAsync(token);

        var row = await RowAsync(collection);
        Assert.Equal(TestAuth.Issuer, row.CreatedByIssuer);
        Assert.Equal("int-owner", row.CreatedBySubject);

        Assert.Equal(HttpStatusCode.OK, (await MutateAsync("add-item", collection, quote, token)).StatusCode);
        Assert.Equal(1, await ItemCountAsync(collection));

        Assert.Equal(HttpStatusCode.NoContent, (await MutateAsync("remove-item", collection, quote, token)).StatusCode);
        Assert.Equal(0, await ItemCountAsync(collection));
    }

    [Fact]
    public async Task EntraOwner_CanCreate201_Add200_Remove204_AndOwnerIsIssuerPlusOid()
    {
        var token = Entra("o-owner");
        var quote = await NewQuoteAsync(token);

        var collection = await NewCollectionAsync(token);

        var row = await RowAsync(collection);
        Assert.Equal(EntraTestAuth.EntraIssuer, row.CreatedByIssuer);
        Assert.Equal("o-owner", row.CreatedBySubject); // oid, not the token's sub ("entra-subject")

        Assert.Equal(HttpStatusCode.OK, (await MutateAsync("add-item", collection, quote, token)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await MutateAsync("remove-item", collection, quote, token)).StatusCode);
        Assert.Equal(0, await ItemCountAsync(collection));
    }

    [Fact]
    public async Task Create_OwnerIsTakenFromTokenNeverFromRequestBody()
    {
        var token = Internal("real-owner");

        var id = await CreateIdAsync("/api/collections", token, new
        {
            name = "Spoof Attempt",
            ownerId = 999,
            owner = "forged",
            createdByIssuer = "forged-issuer",
            createdBySubject = "forged-subject",
        });

        var row = await RowAsync(id);
        Assert.Equal(TestAuth.Issuer, row.CreatedByIssuer);
        Assert.Equal("real-owner", row.CreatedBySubject);
        Assert.Equal(0, row.OwnerId); // legacy column is never client-controlled
    }

    [Fact]
    public async Task Create_InvalidName_StillReturns400_ForAuthorizedCaller()
    {
        var before = await CollectionCountAsync();

        var res = await SendAsync(HttpMethod.Post, "/api/collections", Internal("v-owner"), new { name = "ab" });

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Equal("application/problem+json", res.Content.Headers.ContentType?.MediaType);
        Assert.Equal(before, await CollectionCountAsync());
    }

    [Fact]
    public async Task EntraTokenWithoutOid_CannotCreate_Returns403_AndWritesNothing()
    {
        var before = await CollectionCountAsync();

        var res = await MutateAsync("create", 0, 0, Entra(oid: null));

        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
        Assert.Equal(before, await CollectionCountAsync());
    }

    // =====================================================================
    // Legacy (ownerless) collections: readable, never modifiable
    // =====================================================================

    [Theory]
    [InlineData("add-item")]
    [InlineData("remove-item")]
    public async Task LegacyCollection_IsDeniedForEveryone_ButStillReadableAndPreserved(string kind)
    {
        var token = Internal("legacy-caller");
        var quote = await NewQuoteAsync(token);
        var id = await InsertLegacyCollectionAsync();

        Assert.Equal(HttpStatusCode.Forbidden, (await MutateAsync(kind, id, quote, token)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await MutateAsync(kind, id, quote, Entra("legacy-caller"))).StatusCode);

        var row = await RowAsync(id);
        Assert.Null(row.CreatedByIssuer);
        Assert.Null(row.CreatedBySubject);
        Assert.Equal(42, row.OwnerId); // legacy value preserved, not reassigned
        Assert.Empty(row.Items);
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(HttpMethod.Get, $"/api/collections/{id}", null)).StatusCode);
    }

    // =====================================================================
    // Invalid / expired tokens -> 401, nothing written
    // =====================================================================

    [Theory]
    [MemberData(nameof(Mutations))]
    public async Task ExpiredInternalToken_Mutation_Returns401_AndWritesNothing(string kind)
    {
        var (collection, quote) = await OwnedCollectionWithItemAsync(Internal("exp-owner"));
        var collections = await CollectionCountAsync();

        var res = await MutateAsync(kind, collection, quote, TestAuth.ExpiredToken());

        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
        Assert.Equal(collections, await CollectionCountAsync());
        Assert.Equal(1, await ItemCountAsync(collection));
    }

    [Theory]
    [MemberData(nameof(Mutations))]
    public async Task ExpiredEntraToken_Mutation_Returns401_AndWritesNothing(string kind)
    {
        var (collection, quote) = await OwnedCollectionWithItemAsync(Entra("o-exp-owner"));
        var collections = await CollectionCountAsync();

        var expired = EntraTestAuth.EntraToken(
            oid: "o-exp-owner", notBefore: DateTime.UtcNow.AddHours(-1), expires: DateTime.UtcNow.AddMinutes(-1));

        var res = await MutateAsync(kind, collection, quote, expired);

        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
        Assert.Equal(collections, await CollectionCountAsync());
        Assert.Equal(1, await ItemCountAsync(collection));
    }

    [Fact]
    public async Task ForgedIssuerSignedWithWrongKey_Returns401_NotAnOwnerMatch()
    {
        var (collection, quote) = await OwnedCollectionWithItemAsync(Internal("forge-victim"));

        var forged = TestAuth.CreateToken(
            DateTime.UtcNow.AddMinutes(-1), DateTime.UtcNow.AddMinutes(10),
            key: System.Security.Cryptography.RandomNumberGenerator.GetBytes(32), subject: "forge-victim");

        Assert.Equal(HttpStatusCode.Unauthorized, (await MutateAsync("remove-item", collection, quote, forged)).StatusCode);
        Assert.Equal(1, await ItemCountAsync(collection));
    }

    // =====================================================================
    // Existence and public reads
    // =====================================================================

    [Theory]
    [InlineData("add-item")]
    [InlineData("remove-item")]
    public async Task MissingCollection_WithWritePermission_Returns404(string kind) =>
        Assert.Equal(HttpStatusCode.NotFound, (await MutateAsync(kind, 987654, 1, Internal("u-404"))).StatusCode);

    [Theory]
    [InlineData("add-item")]
    [InlineData("remove-item")]
    public async Task MissingCollection_WithoutWritePermission_Returns403_SoExistenceIsNotRevealed(string kind) =>
        Assert.Equal(HttpStatusCode.Forbidden, (await MutateAsync(kind, 987654, 1, Internal("u-404", scope: null))).StatusCode);

    [Fact]
    public async Task GetCollection_StaysPublic_AndNeverExposesOwnership()
    {
        var token = Internal("pub-owner");
        var id = await NewCollectionAsync(token);

        var res = await SendAsync(HttpMethod.Get, $"/api/collections/{id}", token: null);

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var body = await res.Content.ReadAsStringAsync();
        foreach (var leaked in new[] { "ownerId", "createdBy", "CreatedBy", "pub-owner", TestAuth.Issuer })
            Assert.DoesNotContain(leaked, body);
    }

    [Fact]
    public async Task CreateResponse_DoesNotExposeOwnership()
    {
        var res = await SendAsync(HttpMethod.Post, "/api/collections", Internal("resp-owner"), new { name = "No Leaks" });

        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        var body = await res.Content.ReadAsStringAsync();
        foreach (var leaked in new[] { "ownerId", "createdBy", "CreatedBy", "resp-owner", TestAuth.Issuer })
            Assert.DoesNotContain(leaked, body);
    }
}
