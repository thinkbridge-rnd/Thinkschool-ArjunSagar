using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace QuotesApi.Tests;

/// <summary>
/// Input validation of the public GET /api/quotes paging parameters, through the real pipeline.
/// Invalid input must give a 400 validation problem keyed by parameter name, never a 200 or a 500.
/// </summary>
public class QuotePaginationApiTests : IClassFixture<QuoteApiFactory>
{
    private readonly QuoteApiFactory _factory;

    public QuotePaginationApiTests(QuoteApiFactory factory) => _factory = factory;

    private static string[] ErrorKeys(JsonElement problem) =>
        problem.GetProperty("errors").EnumerateObject().Select(p => p.Name).Order().ToArray();

    [Theory]
    [InlineData("page=0", "Page must be at least 1.")]
    [InlineData("page=-1", "Page must be at least 1.")]
    [InlineData("page=-2147483648", "Page must be at least 1.")]
    public async Task Get_PageBelowOne_Returns400WithPageError(string query, string message)
    {
        var res = await _factory.CreateClient().GetAsync($"/api/quotes?{query}");

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        var problem = await res.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(new[] { "page" }, ErrorKeys(problem));
        Assert.Equal(message, problem.GetProperty("errors").GetProperty("page")[0].GetString());
    }

    [Theory]
    [InlineData("size=0")]
    [InlineData("size=-5")]
    [InlineData("size=101")]
    [InlineData("size=2147483647")]
    public async Task Get_SizeOutsideOneToHundred_Returns400WithSizeError(string query)
    {
        var res = await _factory.CreateClient().GetAsync($"/api/quotes?{query}");

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        var problem = await res.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(new[] { "size" }, ErrorKeys(problem));
        Assert.Equal("Size must be between 1 and 100.", problem.GetProperty("errors").GetProperty("size")[0].GetString());
    }

    [Fact]
    public async Task Get_PageAndSizeBothInvalid_ReportsBothParameters()
    {
        var res = await _factory.CreateClient().GetAsync("/api/quotes?page=0&size=500");

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Equal(new[] { "page", "size" }, ErrorKeys(await res.Content.ReadFromJsonAsync<JsonElement>()));
    }

    [Fact]
    public async Task Get_OffsetBeyondIntRange_Returns400WithOffsetError()
    {
        // (page - 1) * size = 2147483646 * 2 overflows an int offset.
        var res = await _factory.CreateClient().GetAsync("/api/quotes?page=2147483647&size=2");

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        var problem = await res.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(new[] { "page" }, ErrorKeys(problem));
        Assert.Equal("Page offset is too large.", problem.GetProperty("errors").GetProperty("page")[0].GetString());
    }

    [Theory]
    [InlineData("page=abc")]
    [InlineData("size=ten")]
    [InlineData("page=1.5")]
    public async Task Get_NonNumericPagingValue_Returns400ProblemDetails_WithoutExceptionDetails(string query)
    {
        var res = await _factory.CreateClient().GetAsync($"/api/quotes?{query}");

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Equal("application/problem+json", res.Content.Headers.ContentType?.MediaType);
        var body = await res.Content.ReadAsStringAsync();
        var problem = JsonSerializer.Deserialize<JsonElement>(body);
        Assert.Equal(400, problem.GetProperty("status").GetInt32());
        Assert.Equal("Bad Request", problem.GetProperty("title").GetString());
        foreach (var leaked in new[] { "BadHttpRequestException", "Failed to bind", "int page", "int size", "   at " })
            Assert.DoesNotContain(leaked, body);
    }

    [Fact]
    public async Task Get_UnexpectedServerException_StillReturns500ProblemDetails_WithoutExceptionDetails()
    {
        using var factory = new ThrowingRepositoryFactory();

        var res = await factory.CreateClient().GetAsync("/api/quotes?page=1&size=10");

        Assert.Equal(HttpStatusCode.InternalServerError, res.StatusCode);
        Assert.Equal("application/problem+json", res.Content.Headers.ContentType?.MediaType);
        var body = await res.Content.ReadAsStringAsync();
        Assert.Equal(500, JsonSerializer.Deserialize<JsonElement>(body).GetProperty("status").GetInt32());
        Assert.DoesNotContain("database exploded", body);
        Assert.DoesNotContain("InvalidOperationException", body);
    }

    [Theory]
    [InlineData("")]
    [InlineData("?page=1&size=1")]
    [InlineData("?page=1&size=100")]
    [InlineData("?page=999&size=100")]
    public async Task Get_ValidOrDefaultPaging_Returns200_WithoutAuthentication(string query)
    {
        var res = await _factory.CreateClient().GetAsync($"/api/quotes{query}");

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
    }

    [Fact]
    public async Task Get_ValidPaging_ReturnsTheRequestedSliceOrderedById()
    {
        // Own factory => own empty database, so the slice is exactly what this test creates.
        using var factory = new QuoteApiFactory();
        var http = await factory.CreateClient().LoginAsync(factory.Services);
        var ids = new List<int>();
        foreach (var text in new[] { "One", "Two", "Three" })
        {
            var created = await http.PostAsJsonAsync("/api/quotes", new { author = "A", text });
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            ids.Add((await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32());
        }

        var firstPage = await http.GetFromJsonAsync<JsonElement>("/api/quotes?page=1&size=2");
        var secondPage = await http.GetFromJsonAsync<JsonElement>("/api/quotes?page=2&size=2");
        var beyond = await http.GetFromJsonAsync<JsonElement>("/api/quotes?page=3&size=2");

        Assert.Equal(ids.Take(2), firstPage.EnumerateArray().Select(q => q.GetProperty("id").GetInt32()));
        Assert.Equal(ids.Skip(2), secondPage.EnumerateArray().Select(q => q.GetProperty("id").GetInt32()));
        Assert.Empty(beyond.EnumerateArray());
    }
}

/// <summary>Test-only host whose quote repository fails with a genuine, unexpected exception.</summary>
public sealed class ThrowingRepositoryFactory : QuoteApiFactory
{
    protected override void ConfigureWebHost(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureServices(s =>
        {
            s.RemoveAll<QuotesApi.Repositories.IQuoteRepository>();
            s.AddScoped<QuotesApi.Repositories.IQuoteRepository, ThrowingQuoteRepository>();
        });
    }

    private sealed class ThrowingQuoteRepository : QuotesApi.Repositories.IQuoteRepository
    {
        private static InvalidOperationException Boom() => new("database exploded");
        public Task<List<QuotesApi.Models.Quote>> GetAllAsync(int page, int size, CancellationToken ct) => throw Boom();
        public Task<QuotesApi.Models.Quote?> GetByIdAsync(int id, CancellationToken ct) => throw Boom();
        public Task<QuotesApi.Models.Quote> CreateAsync(QuotesApi.Models.Quote quote, CancellationToken ct) => throw Boom();
        public Task<bool> DeleteAsync(int id, CancellationToken ct) => throw Boom();
    }
}
