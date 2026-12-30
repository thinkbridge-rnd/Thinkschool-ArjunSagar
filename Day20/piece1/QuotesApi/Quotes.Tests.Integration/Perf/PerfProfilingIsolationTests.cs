using System.Net;

namespace Quotes.Tests.Integration;

/// <summary>
/// Tests of the ACTUAL application: profiling mode is off by default, so neither perf endpoint (EF or Dapper) exists in a normal host.
/// Runs on both providers. (The startup guards of profiling mode itself are covered by PerfProfilingGuardTests in the unit project.)
/// </summary>
[Collection(IntegrationCollection.Name)]
public class PerfProfilingIsolationTests : IDisposable
{
    private readonly QuotesApiFactory _factory = new();

    public void Dispose() => _factory.Dispose();

    [Theory]
    [InlineData("/api/perf/authors-with-quotes?take=5")]
    [InlineData("/api/perf/authors-with-quotes/dapper?take=5")]
    public async Task NormalMode_DoesNotExposeEitherPerfEndpoint(string url)
    {
        var res = await _factory.CreateClient().GetAsync(url);

        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
    }
}
