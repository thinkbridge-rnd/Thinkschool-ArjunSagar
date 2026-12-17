using Microsoft.Data.SqlClient;

namespace QuotesPerf;

/// <summary>
/// The only way to obtain a database target. The private constructor means no database code can run without passing the
/// checks in <see cref="FromEnvironment"/>, which execute before any connection is opened. Only the password comes from the
/// environment as a secret; host, port and database default to the local container and are validated, never trusted.
/// Messages name the rule that failed and never contain the password or the connection string.
/// </summary>
public sealed class LocalTarget
{
    public const string RequiredDatabase = "QuotesPerformance";
    public const int RequiredPort = 1434;
    private static readonly string[] AllowedHosts = ["localhost", "127.0.0.1"];

    private readonly SqlConnectionStringBuilder _builder;

    private LocalTarget(SqlConnectionStringBuilder builder) => _builder = builder;

    public string Database => _builder.InitialCatalog;

    /// <summary>Safe to print: host, port and database only.</summary>
    public string Display => _builder.DataSource.Replace("tcp:", "", StringComparison.Ordinal) + "/" + _builder.InitialCatalog;

    // Contain the password: never print or persist these.
    internal string ConnectionString => _builder.ConnectionString;

    internal string MasterConnectionString => new SqlConnectionStringBuilder(_builder.ConnectionString) { InitialCatalog = "master" }.ConnectionString;

    public static LocalTarget FromEnvironment()
    {
        var host = Environment.GetEnvironmentVariable("QUOTES_PERF_HOST") ?? "127.0.0.1";
        var portText = Environment.GetEnvironmentVariable("QUOTES_PERF_PORT") ?? RequiredPort.ToString();
        var database = Environment.GetEnvironmentVariable("QUOTES_PERF_DATABASE") ?? RequiredDatabase;
        var password = Environment.GetEnvironmentVariable("QUOTES_PERF_SA_PASSWORD");

        if (string.IsNullOrEmpty(password))
            throw new GuardException("QUOTES_PERF_SA_PASSWORD is not set.");
        if (!AllowedHosts.Contains(host, StringComparer.OrdinalIgnoreCase))
            throw new GuardException("The host must be localhost or 127.0.0.1.");
        if (!int.TryParse(portText, out var port) || port != RequiredPort)
            throw new GuardException($"The port must be exactly {RequiredPort}.");
        if (!string.Equals(database, RequiredDatabase, StringComparison.Ordinal))
            throw new GuardException($"The database must be exactly '{RequiredDatabase}'.");

        // SqlConnectionStringBuilder quotes the password, so special characters such as ; = ' or " are handled correctly.
        var builder = new SqlConnectionStringBuilder
        {
            DataSource = $"tcp:{host},{port}",
            InitialCatalog = database,
            UserID = "sa",
            Password = password,
            TrustServerCertificate = true,   // the local container uses a self-signed certificate
            ConnectTimeout = 15,
            ApplicationName = "QuotesPerf",
        };

        return new LocalTarget(builder);
    }
}

public sealed class GuardException(string message) : Exception(message);
