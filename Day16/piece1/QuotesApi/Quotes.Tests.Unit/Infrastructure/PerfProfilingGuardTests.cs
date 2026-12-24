using Microsoft.Extensions.Configuration;
using QuotesApi.Extensions;

namespace Quotes.Tests.Unit.Infrastructure;

/// <summary>
/// The startup guards of profiling mode. Both perf endpoints (EF and Dapper) are mapped only after these have passed, and the
/// Dapper endpoint reuses the validated connection string, so these rules are what keeps it on the local performance copy.
/// </summary>
public class PerfProfilingGuardTests
{
    private static Dictionary<string, string?> Valid() => new()
    {
        ["Database:Provider"] = "SqlServer",
        ["Azure:Enabled"] = "false",
        ["OpenTelemetry:ExportEnabled"] = "false",
        ["ConnectionStrings:DefaultConnection"] = "Server=tcp:127.0.0.1,1434;Database=QuotesPerformanceTask2;User Id=sa;Password=not-a-real-password;TrustServerCertificate=True",
        ["urls"] = "http://127.0.0.1:5198",
    };

    private static InvalidOperationException Rejects(Action<Dictionary<string, string?>> change)
    {
        var settings = Valid();
        change(settings);
        var config = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        return Assert.Throws<InvalidOperationException>(() => PerfEndpointExtensions.RequireLocalProfilingSetup(config));
    }

    [Fact]
    public void LocalPerformanceCopy_IsAccepted()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(Valid()).Build();

        PerfEndpointExtensions.RequireLocalProfilingSetup(config); // does not throw
    }

    [Theory]
    [InlineData("QuotesPerformance")]   // the original Task 1 database
    [InlineData("QuotesN1")]
    [InlineData("quotesperformancetask2")] // exact, case-sensitive name
    public void OtherDatabases_AreRejected(string database) =>
        Rejects(s => s["ConnectionStrings:DefaultConnection"] =
            $"Server=tcp:127.0.0.1,1434;Database={database};User Id=sa;Password=not-a-real-password;TrustServerCertificate=True");

    [Theory]
    [InlineData("Server=tcp:example.database.windows.net,1434;Database=QuotesPerformanceTask2;User Id=sa;Password=not-a-real-password")]
    [InlineData("Server=tcp:127.0.0.1,1433;Database=QuotesPerformanceTask2;User Id=sa;Password=not-a-real-password")]
    [InlineData("Server=tcp:127.0.0.1;Database=QuotesPerformanceTask2;User Id=sa;Password=not-a-real-password")]
    public void NonLoopbackHostOrWrongPort_IsRejected_WithoutEchoingTheConnectionString(string connectionString)
    {
        var ex = Rejects(s => s["ConnectionStrings:DefaultConnection"] = connectionString);

        Assert.DoesNotContain("not-a-real-password", ex.Message);
    }

    [Fact]
    public void NonLoopbackListeningAddress_IsRejected() => Rejects(s => s["urls"] = "http://0.0.0.0:5198");

    [Fact]
    public void NonSqlServerProvider_IsRejected() => Rejects(s => s["Database:Provider"] = "Sqlite");
}
