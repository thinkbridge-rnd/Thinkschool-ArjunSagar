using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using QuotesApi.Data;
using QuotesApi.Extensions;

namespace Quotes.Tests.Integration;

/// <summary>
/// Tests of the QUERY, not of the application's profiling mode: a small purpose-built host maps the two perf endpoints
/// (MapPerfEndpoints) over a disposable Testcontainers SQL Server database that the application itself migrated and filled
/// through its API. It proves the Dapper SQL returns what the EF endpoint returns. It deliberately skips the profiling startup guards
/// (they require the local performance database), which PerfProfilingIsolationTests covers separately.
/// SQL Server only: T-SQL cannot run on SQLite, so these are reported as skipped in SQLite runs.
/// </summary>
[Collection(IntegrationCollection.Name)]
public class DapperQueryEquivalenceTests : IAsyncLifetime
{
    private const string EfUrl = "/api/perf/authors-with-quotes";
    private const string DapperUrl = "/api/perf/authors-with-quotes/dapper";

    private QuotesApiFactory? _factory;   // the real application: migrations, auth, validation; used only to build and fill the database
    private WebApplication? _host;
    private HttpClient _http = null!;
    private string _connectionString = null!;

    public async Task InitializeAsync()
    {
        _factory = new QuotesApiFactory();
        _connectionString = _factory.Services.GetRequiredService<IConfiguration>().GetConnectionString("DefaultConnection")!;

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
        builder.Logging.ClearProviders();
        builder.WebHost.UseTestServer();
        builder.Services.AddDbContext<SqlServerQuotesDbContext>(o => o.UseSqlServer(_connectionString));
        builder.Services.AddScoped<QuotesDbContext>(sp => sp.GetRequiredService<SqlServerQuotesDbContext>());
        _host = builder.Build();
        _host.MapPerfEndpoints();
        await _host.StartAsync();
        _http = _host.GetTestClient();
    }

    public async Task DisposeAsync()
    {
        _http?.Dispose();
        if (_host is not null) await _host.DisposeAsync();
        _factory?.Dispose();
    }

    private async Task<int> AddQuoteAsync(HttpClient api, string author, string text)
    {
        var res = await api.PostAsJsonAsync("/api/quotes", new { author, text });
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        return (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
    }

    /// <summary>Ordinary data: several authors, several quotes each, added out of order, one deleted quote, one author whose only quote is deleted.</summary>
    private async Task<(int DeletedQuote, string DeletedOnlyAuthor)> SeedOrdinaryAsync()
    {
        var api = await _factory!.CreateClient().LoginAsync(_factory.Services);
        foreach (var author in new[] { "Zed", "Mia", "Ada", "Kai", "Bo" })
            for (var n = 1; n <= 3; n++)
                await AddQuoteAsync(api, author, $"{author} says {n}");
        var deletedQuote = await AddQuoteAsync(api, "Mia", "Mia deleted");
        var onlyDeleted = await AddQuoteAsync(api, "Ghost", "Ghost deleted");
        Assert.Equal(HttpStatusCode.NoContent, (await api.DeleteAsync($"/api/quotes/{deletedQuote}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await api.DeleteAsync($"/api/quotes/{onlyDeleted}")).StatusCode);
        return (deletedQuote, "Ghost");
    }

    private async Task<(string Ef, string Dapper)> BothAsync(string query)
    {
        var ef = await _http.GetAsync(EfUrl + query);
        var dapper = await _http.GetAsync(DapperUrl + query);
        Assert.Equal(HttpStatusCode.OK, ef.StatusCode);
        Assert.Equal(HttpStatusCode.OK, dapper.StatusCode);
        return (await ef.Content.ReadAsStringAsync(), await dapper.Content.ReadAsStringAsync());
    }

    [SqlServerFact]
    public async Task OrdinaryData_Dapper_ReturnsTheExactEfResponse_ForEveryTake()
    {
        await SeedOrdinaryAsync();

        foreach (var take in new[] { 1, 3, 5, 100 })
        {
            var (ef, dapper) = await BothAsync($"?take={take}");
            Assert.Equal(ef, dapper);
        }
    }

    [SqlServerFact]
    public async Task OrdinaryData_IsOrderedByAuthorThenId_AndOmitsSoftDeletedQuotes()
    {
        var (deletedQuote, deletedOnlyAuthor) = await SeedOrdinaryAsync();

        var (_, dapper) = await BothAsync("?take=100");

        var authors = JsonDocument.Parse(dapper).RootElement.EnumerateArray().ToArray();
        Assert.Equal(new[] { "Ada", "Bo", "Kai", "Mia", "Zed" }, authors.Select(a => a.GetProperty("author").GetString()).ToArray());
        Assert.DoesNotContain(authors, a => a.GetProperty("author").GetString() == deletedOnlyAuthor);
        var mia = authors.Single(a => a.GetProperty("author").GetString() == "Mia");
        Assert.Equal(3, mia.GetProperty("quoteCount").GetInt32());
        var ids = mia.GetProperty("quotes").EnumerateArray().Select(q => q.GetProperty("id").GetInt32()).ToArray();
        Assert.DoesNotContain(deletedQuote, ids);
        Assert.Equal(ids.OrderBy(i => i), ids);
    }

    [SqlServerFact]
    public async Task CaseVariantAuthors_AreOneGroup_WithSameMembership_InBothEndpoints()
    {
        var api = await _factory!.CreateClient().LoginAsync(_factory.Services);
        var ids = new[]
        {
            await AddQuoteAsync(api, "Ada", "one"), await AddQuoteAsync(api, "ada", "two"), await AddQuoteAsync(api, "ADA", "three"),
            await AddQuoteAsync(api, "José", "accent"), await AddQuoteAsync(api, "Jose", "plain"), await AddQuoteAsync(api, "Bea", "other"),
        };

        var (ef, dapper) = await BothAsync("?take=100");

        // Case variants are one group under the database's case-insensitive collation; which spelling represents the group (the
        // group's "author") is up to DISTINCT, so groups are compared by case-folded key, member ids and count, never by spelling.
        // Accent variants are different authors under this accent-sensitive collation; the assertion is only that both endpoints agree.
        static (string Key, int[] Ids, int Count)[] Shape(string json) => JsonDocument.Parse(json).RootElement.EnumerateArray()
            .Select(a => (a.GetProperty("author").GetString()!.ToUpperInvariant(),
                          a.GetProperty("quotes").EnumerateArray().Select(q => q.GetProperty("id").GetInt32()).ToArray(),
                          a.GetProperty("quoteCount").GetInt32())).ToArray();
        var efShape = Shape(ef);
        var dapperShape = Shape(dapper);
        Assert.Equal(efShape.Select(g => g.Key), dapperShape.Select(g => g.Key));
        Assert.Equal(efShape.Select(g => g.Ids), dapperShape.Select(g => g.Ids));
        Assert.Equal(efShape.Select(g => g.Count), dapperShape.Select(g => g.Count));
        var ada = dapperShape.Single(g => g.Key == "ADA");
        Assert.Equal(new[] { ids[0], ids[1], ids[2] }, ada.Ids);
        Assert.Equal(3, ada.Count);
    }

    [SqlServerTheory]
    [InlineData("0")]
    [InlineData("101")]
    [InlineData("-1")]
    [InlineData("abc")]
    public async Task InvalidTake_GivesTheSameBadRequest_AsTheEfEndpoint(string take)
    {
        var ef = await _http.GetAsync($"{EfUrl}?take={take}");
        var dapper = await _http.GetAsync($"{DapperUrl}?take={take}");

        Assert.Equal(HttpStatusCode.BadRequest, ef.StatusCode);
        Assert.Equal(ef.StatusCode, dapper.StatusCode);
        Assert.Equal(await ef.Content.ReadAsStringAsync(), await dapper.Content.ReadAsStringAsync());
    }

    [SqlServerFact]
    public async Task Take_IsSentAsATypedParameter_NotAsPartOfTheSqlText()
    {
        await SeedOrdinaryAsync();
        Assert.Contains("TOP(@take)", PerfEndpointExtensions.DapperSql);

        await _http.GetAsync($"{DapperUrl}?take=7");
        await _http.GetAsync($"{DapperUrl}?take=9");

        // What the server actually received: the cached batch text starts with the parameter declaration.
        var texts = new List<string>();
        await using (var connection = new SqlConnection(_connectionString))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = @"SELECT t.text FROM sys.dm_exec_query_stats qs CROSS APPLY sys.dm_exec_sql_text(qs.sql_handle) t
                                    WHERE t.text LIKE N'%TOP(@take)%' AND t.text NOT LIKE N'%dm_exec_query_stats%'";
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync()) texts.Add(reader.GetString(0));
        }
        Assert.NotEmpty(texts);
        Assert.All(texts, t =>
        {
            Assert.StartsWith("(@take int)", t);
            Assert.DoesNotContain("TOP(7)", t);
            Assert.DoesNotContain("TOP(9)", t);
        });
    }

    [SqlServerFact]
    public async Task AlreadyCancelledRequest_ThrowsOperationCanceled_InsteadOfQuerying()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => PerfEndpointExtensions.GetAuthorsWithQuotesDapperAsync(_connectionString, 50, cts.Token));
    }
}
