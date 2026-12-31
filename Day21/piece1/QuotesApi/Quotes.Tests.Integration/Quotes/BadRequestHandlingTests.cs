using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Quotes.Tests.Integration;

/// <summary>
/// In Development ASP.NET Core THROWS binding failures (RouteHandlerOptions.ThrowOnBadRequest) instead of answering 400
/// itself, so they reach the application's exception handler. The handler must keep the 4xx status and never expose the
/// framework's message. The Testing environment does not throw, so these tests switch the Development behaviour on.
/// </summary>
[Collection(IntegrationCollection.Name)]
public class BadRequestHandlingTests : IDisposable
{
    private readonly QuotesApiFactory _factory = new(configureServices: s =>
        s.Configure<RouteHandlerOptions>(o => o.ThrowOnBadRequest = true));

    public void Dispose() => _factory.Dispose();

    private static async Task AssertGeneric400Async(HttpResponseMessage res)
    {
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode); // not the exception handler's default 500
        Assert.Equal("application/problem+json", res.Content.Headers.ContentType?.MediaType);
        var body = await res.Content.ReadAsStringAsync();
        var problem = JsonSerializer.Deserialize<JsonElement>(body);
        Assert.Equal(400, problem.GetProperty("status").GetInt32());
        Assert.Equal("Bad Request", problem.GetProperty("title").GetString());
        Assert.False(problem.TryGetProperty("detail", out var detail) && detail.ValueKind != JsonValueKind.Null);
        foreach (var leaked in new[] { "BadHttpRequestException", "Failed to bind", "Failed to read parameter", "int page", "   at " })
            Assert.DoesNotContain(leaked, body);
    }

    [Theory]
    [InlineData("page=abc")]
    [InlineData("size=ten")]
    public async Task Get_UnbindableQueryValue_Returns400ProblemDetails_WhenTheFrameworkThrows(string query)
    {
        var res = await _factory.CreateClient().GetAsync($"/api/quotes?{query}");

        await AssertGeneric400Async(res);
    }

    [Fact]
    public async Task Post_MalformedJsonBody_Returns400ProblemDetails_WhenTheFrameworkThrows()
    {
        var http = await _factory.CreateClient().LoginAsync(_factory.Services);

        var res = await http.PostAsync("/api/quotes", new StringContent("{ not json", Encoding.UTF8, "application/json"));

        await AssertGeneric400Async(res);
    }
}
