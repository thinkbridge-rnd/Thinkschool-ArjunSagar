using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using QuotesApi.Data;
using QuotesApi.Models;
using QuotesApi.Services;

namespace QuotesApi.Tests;

public sealed record CapturedLog(LogLevel Level, string Message, Dictionary<string, object?> State);

public sealed class CapturingLoggerProvider : ILoggerProvider
{
    public ConcurrentQueue<CapturedLog> Entries { get; } = new();

    public ILogger CreateLogger(string categoryName) => new CapturingLogger(Entries);

    public void Dispose() { }

    private sealed class CapturingLogger(ConcurrentQueue<CapturedLog> entries) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            var values = new Dictionary<string, object?>();
            if (state is IEnumerable<KeyValuePair<string, object?>> pairs)
                foreach (var p in pairs) values[p.Key] = p.Value;
            entries.Enqueue(new CapturedLog(logLevel, formatter(state, exception), values));
        }
    }
}

public sealed class RefreshApiFactory : WebApplicationFactory<Program>
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"quotes-refresh-{Guid.NewGuid():N}.db");

    public FakeClock Clock { get; } = new(TestAuth.NowTruncatedToSecond());

    public CapturingLoggerProvider Logs { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        TestAuth.Configure(builder, _dbPath);
        builder.ConfigureLogging(l => l.AddProvider(Logs));
        builder.ConfigureServices(s =>
        {
            s.RemoveAll<IClock>();
            s.AddSingleton<IClock>(Clock);
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (File.Exists(_dbPath)) File.Delete(_dbPath);
    }
}

public class RefreshTokenTests : IClassFixture<RefreshApiFactory>
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromDays(7);

    private readonly RefreshApiFactory _factory;
    private readonly DateTime _start;

    public RefreshTokenTests(RefreshApiFactory factory)
    {
        _factory = factory;
        // The fixture is shared, so every test starts from a fresh "now".
        factory.Clock.UtcNow = TestAuth.NowTruncatedToSecond();
        _start = factory.Clock.UtcNow.UtcDateTime;
    }

    // ---- helpers ----

    private static string Hash(string raw) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(raw)));

    private static async Task<(string Access, string Refresh)> ReadTokensAsync(HttpResponseMessage res)
    {
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var body = await res.Content.ReadFromJsonAsync<JsonElement>();
        return (body.GetProperty("access_token").GetString()!, body.GetProperty("refresh_token").GetString()!);
    }

    private async Task<(string Access, string Refresh)> LoginAsync()
    {
        await TestAuth.SeedUserAsync(_factory.Services);
        return await ReadTokensAsync(await _factory.CreateClient()
            .PostAsJsonAsync("/api/auth/login", new { email = TestAuth.Email, password = TestAuth.Password }));
    }

    private Task<HttpResponseMessage> RefreshRawAsync(string? token, HttpClient? http = null) =>
        (http ?? _factory.CreateClient()).PostAsJsonAsync("/api/auth/refresh", new { refresh_token = token });

    private async Task<(string Access, string Refresh)> RefreshAsync(string token) =>
        await ReadTokensAsync(await RefreshRawAsync(token));

    private Task<HttpResponseMessage> LogoutAsync(string? token) =>
        _factory.CreateClient().PostAsJsonAsync("/api/auth/logout", new { refresh_token = token });

    private async Task<T> WithDbAsync<T>(Func<QuotesDbContext, Task<T>> action)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<QuotesDbContext>());
    }

    private Task<RefreshToken> RowAsync(string raw) =>
        WithDbAsync(db => db.RefreshTokens.AsNoTracking().SingleAsync(t => t.Token == Hash(raw)));

    private Task<List<RefreshToken>> FamilyAsync(Guid familyId) =>
        WithDbAsync(db => db.RefreshTokens.AsNoTracking().Where(t => t.FamilyId == familyId).ToListAsync());

    // ---- login ----

    [Fact]
    public async Task Login_PersistsOnlyTheHashedToken()
    {
        var (_, refresh) = await LoginAsync();

        var row = await RowAsync(refresh);
        Assert.Equal(Hash(refresh), row.Token);
        Assert.NotEqual(refresh, row.Token);
        Assert.NotEqual(Guid.Empty, row.FamilyId);
        Assert.Equal(_start + Lifetime, row.ExpiresAt);
        Assert.Null(row.RevokedAt);
        Assert.Null(row.ReplacedByToken);

        var rawStored = await WithDbAsync(db => db.RefreshTokens.AnyAsync(t => t.Token == refresh || t.ReplacedByToken == refresh));
        Assert.False(rawStored);

        var userId = await WithDbAsync(db => db.Users.Where(u => u.Email == TestAuth.Email).Select(u => u.Id).SingleAsync());
        Assert.Equal(userId, row.UserId);
    }

    [Fact]
    public async Task EachLogin_StartsItsOwnFamily()
    {
        var (_, a) = await LoginAsync();
        var (_, b) = await LoginAsync();

        Assert.NotEqual((await RowAsync(a)).FamilyId, (await RowAsync(b)).FamilyId);
    }

    // ---- refresh ----

    [Fact]
    public async Task Refresh_RotatesToken_AndRecordsTheReplacement()
    {
        var (_, r1) = await LoginAsync();
        _factory.Clock.UtcNow = _factory.Clock.UtcNow.AddDays(1);
        var now = _factory.Clock.UtcNow.UtcDateTime;

        var res = await RefreshRawAsync(r1);
        var body = await res.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal(900, body.GetProperty("expires_in").GetInt32());
        var r2 = body.GetProperty("refresh_token").GetString()!;
        Assert.NotEqual(r1, r2);

        var old = await RowAsync(r1);
        var replacement = await RowAsync(r2);
        Assert.Equal(now, old.RevokedAt);
        Assert.Equal(Hash(r2), old.ReplacedByToken);
        Assert.Equal(old.FamilyId, replacement.FamilyId);
        Assert.Equal(old.UserId, replacement.UserId);
        Assert.Equal(now + Lifetime, replacement.ExpiresAt);
        Assert.Null(replacement.RevokedAt);
        Assert.Null(replacement.ReplacedByToken);
    }

    [Fact]
    public async Task Refresh_ReturnsAnAccessTokenThatPassesTheRealMiddleware()
    {
        var (_, r1) = await LoginAsync();
        var (access, _) = await RefreshAsync(r1);

        var http = _factory.CreateClient();
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", access);
        Assert.Equal(HttpStatusCode.Created,
            (await http.PostAsJsonAsync("/api/quotes", new { author = "A", text = "Refreshed" })).StatusCode);
    }

    [Fact]
    public async Task Refresh_WorksWithoutAValidAccessToken()
    {
        var (_, r1) = await LoginAsync();
        var (_, r2) = await LoginAsync();

        // No Authorization header.
        await RefreshAsync(r1);

        // An expired bearer token is ignored too.
        var http = _factory.CreateClient();
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", TestAuth.ExpiredToken());
        Assert.Equal(HttpStatusCode.OK, (await RefreshRawAsync(r2, http)).StatusCode);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Refresh_MissingToken_Returns400(string? token)
    {
        var res = await RefreshRawAsync(token);

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.True((await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("errors").TryGetProperty("refresh_token", out _));
    }

    [Theory]
    [InlineData("not-a-real-token")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    public async Task Refresh_UnknownToken_Returns401(string token)
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshRawAsync(token)).StatusCode);
    }

    [Fact]
    public async Task Refresh_StoredHashIsNotAcceptedAsAToken()
    {
        var (_, r1) = await LoginAsync();

        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshRawAsync(Hash(r1))).StatusCode);
    }

    [Fact]
    public async Task Refresh_ExpiresExactlyAfterSevenDays_WithoutDelays()
    {
        var (_, expiring) = await LoginAsync();
        var (_, justInTime) = await LoginAsync();

        // One second before expiry: still valid.
        _factory.Clock.UtcNow = new DateTimeOffset(_start + Lifetime - TimeSpan.FromSeconds(1), TimeSpan.Zero);
        await RefreshAsync(justInTime);

        // At the expiry instant: rejected.
        _factory.Clock.UtcNow = new DateTimeOffset(_start + Lifetime, TimeSpan.Zero);
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshRawAsync(expiring)).StatusCode);

        // Plain expiry is not a breach: nothing is revoked or replaced.
        var row = await RowAsync(expiring);
        Assert.Null(row.RevokedAt);
        Assert.Null(row.ReplacedByToken);
    }

    // ---- logout ----

    [Fact]
    public async Task Logout_RevokesToken_SoItCannotBeRefreshed()
    {
        var (_, mine) = await LoginAsync();
        var (_, other) = await LoginAsync();

        Assert.Equal(HttpStatusCode.NoContent, (await LogoutAsync(mine)).StatusCode);

        var row = await RowAsync(mine);
        Assert.Equal(_start, row.RevokedAt);
        Assert.Null(row.ReplacedByToken);
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshRawAsync(mine)).StatusCode);

        // Revoked by logout is not "reuse": the other session lives on, and so does the family state.
        Assert.Null((await RowAsync(other)).RevokedAt);
        await RefreshAsync(other);

        // Idempotent and non-revealing.
        Assert.Equal(HttpStatusCode.NoContent, (await LogoutAsync(mine)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await LogoutAsync("never-issued")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await LogoutAsync("")).StatusCode);
    }

    // ---- reuse detection ----

    [Fact]
    public async Task ReusingAReplacedToken_RevokesTheWholeFamily_ButNotOtherSessions()
    {
        var (_, r1) = await LoginAsync();
        var (_, otherSession) = await LoginAsync(); // same user, separate family

        var (_, r2) = await RefreshAsync(r1);
        var (_, r3) = await RefreshAsync(r2);

        // R1 was already replaced: reuse.
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshRawAsync(r1)).StatusCode);

        // The legitimate holder of R3 is cut off as well.
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshRawAsync(r3)).StatusCode);

        var familyId = (await RowAsync(r1)).FamilyId;
        var family = await FamilyAsync(familyId);
        Assert.Equal(3, family.Count);
        Assert.All(family, t => Assert.NotNull(t.RevokedAt));
        Assert.Equal(Hash(r2), (await RowAsync(r1)).ReplacedByToken);
        Assert.Equal(Hash(r3), (await RowAsync(r2)).ReplacedByToken);
        Assert.Null((await RowAsync(r3)).ReplacedByToken); // R3 was revoked by the breach, never rotated

        // The other login session of the same user is untouched and still works.
        var other = await RowAsync(otherSession);
        Assert.NotEqual(familyId, other.FamilyId);
        Assert.Null(other.RevokedAt);
        Assert.Null(other.ReplacedByToken);
        await RefreshAsync(otherSession);
    }

    [Fact]
    public async Task ReusingAnExpiredReplacedToken_StillRevokesTheStillValidReplacement()
    {
        var (_, r1) = await LoginAsync();                                     // t0: R1 expires t0+7d

        _factory.Clock.UtcNow = _factory.Clock.UtcNow.AddDays(5);
        var (_, r2) = await RefreshAsync(r1);                                 // t0+5d: R2 expires t0+12d

        _factory.Clock.UtcNow = new DateTimeOffset(_start.AddDays(8), TimeSpan.Zero); // R1 expired, R2 valid
        var now = _factory.Clock.UtcNow.UtcDateTime;

        var before = await RowAsync(r2);
        Assert.True((await RowAsync(r1)).ExpiresAt <= now);
        Assert.True(before.ExpiresAt > now);
        Assert.Null(before.RevokedAt);

        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshRawAsync(r1)).StatusCode);

        var after = await RowAsync(r2);
        Assert.Equal(now, after.RevokedAt);
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshRawAsync(r2)).StatusCode);
    }

    [Fact]
    public async Task Reuse_LogsStructuredWarning_WithoutSecrets()
    {
        var (_, r1) = await LoginAsync();
        var (_, r2) = await RefreshAsync(r1);
        var family = (await RowAsync(r1)).FamilyId;

        await RefreshRawAsync(r1);

        var warning = Assert.Single(_factory.Logs.Entries,
            e => e.Level == LogLevel.Warning && e.State.TryGetValue("FamilyId", out var f) && Equals(f, family));
        Assert.True(Convert.ToInt32(warning.State["UserId"]) > 0);
        Assert.Equal(1, Convert.ToInt32(warning.State["RevokedCount"]));          // only R2 was still live

        foreach (var secret in new[] { r1, r2, Hash(r1), Hash(r2), TestAuth.Password, Convert.ToBase64String(TestAuth.SigningKey) })
            Assert.DoesNotContain(_factory.Logs.Entries, e =>
                e.Message.Contains(secret) || e.State.Values.Any(v => v?.ToString()?.Contains(secret) == true));
    }

    // ---- concurrency ----

    [Fact]
    public async Task ConcurrentRefreshes_OfTheSameToken_RotateExactlyOnce()
    {
        const int attempts = 10;
        var (_, r1) = await LoginAsync();
        var familyId = (await RowAsync(r1)).FamilyId;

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
        var family = await FamilyAsync(familyId);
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
