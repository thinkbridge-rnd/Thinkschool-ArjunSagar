using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using QuotesApi.Data;
using QuotesApi.Models;

namespace Quotes.Tests.Integration;

/// <summary>
/// Kept apart from <see cref="RefreshTokenTests"/> because it is the one test that needs a temporary SQLite
/// FILE: the parallel requests must each hold their own connection and transaction so SQLite's locking
/// decides the single winner. A single shared in-memory connection would serialise or corrupt them.
/// </summary>
[Collection(IntegrationCollection.Name)]
public class RefreshConcurrencyTests : IDisposable
{
    private readonly QuotesApiFactory _factory = new(useFileDatabase: true);

    public void Dispose() => _factory.Dispose();

    private static string Hash(string raw) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw)));

    private async Task<string> LoginAsync()
    {
        await TestAuth.SeedUserAsync(_factory.Services);
        var res = await _factory.CreateClient()
            .PostAsJsonAsync("/api/auth/login", new { email = TestAuth.Email, password = TestAuth.Password });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("refresh_token").GetString()!;
    }

    private Task<HttpResponseMessage> RefreshRawAsync(string token) =>
        _factory.CreateClient().PostAsJsonAsync("/api/auth/refresh", new { refresh_token = token });

    private async Task<List<RefreshToken>> FamilyAsync(string raw)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();
        var familyId = (await db.RefreshTokens.AsNoTracking().SingleAsync(t => t.Token == Hash(raw))).FamilyId;
        return await db.RefreshTokens.AsNoTracking().Where(t => t.FamilyId == familyId).ToListAsync();
    }

    [Fact]
    public async Task ConcurrentRefreshes_OfTheSameToken_RotateExactlyOnce()
    {
        const int attempts = 10;
        var r1 = await LoginAsync();

        using var gate = new ManualResetEventSlim(false);
        var tasks = Enumerable.Range(0, attempts).Select(_ => Task.Run(async () =>
        {
            gate.Wait();
            var res = await RefreshRawAsync(r1);
            return (res.StatusCode, Body: await res.Content.ReadAsStringAsync());
        })).ToArray();
        gate.Set();
        var results = await Task.WhenAll(tasks);

        Assert.DoesNotContain(results, r => (int)r.StatusCode >= 500);
        Assert.Single(results, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Equal(attempts - 1, results.Count(r => r.StatusCode == HttpStatusCode.Unauthorized));

        var winner = JsonDocument.Parse(results.Single(r => r.StatusCode == HttpStatusCode.OK).Body).RootElement;
        var r2 = winner.GetProperty("refresh_token").GetString()!;

        // Exactly one replacement row was created, linked from R1.
        var family = await FamilyAsync(r1);
        Assert.Equal(2, family.Count);
        var original = family.Single(t => t.Token == Hash(r1));
        var replacement = family.Single(t => t.Token != Hash(r1));
        Assert.Equal(replacement.Token, original.ReplacedByToken);
        Assert.Equal(Hash(r2), replacement.Token);
        Assert.NotNull(original.RevokedAt);

        // Losers looked like reuse, so strict detection revoked the winner's replacement too.
        Assert.NotNull(replacement.RevokedAt);
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshRawAsync(r2)).StatusCode);
    }
}
