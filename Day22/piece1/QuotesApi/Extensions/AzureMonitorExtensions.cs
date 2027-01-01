using Azure;
using Azure.Core;
using Azure.Identity;
using Azure.Monitor.OpenTelemetry.AspNetCore;
using Azure.Security.KeyVault.Secrets;
using Microsoft.Extensions.Logging;
using OpenTelemetry;
using OpenTelemetry.Logs;
using Serilog;
using Serilog.Events;
using Serilog.Extensions.Logging;

namespace QuotesApi.Extensions;

/// <summary>Azure settings ("Azure" section). Disabled by default; nothing here is a secret.</summary>
internal sealed record AzureSettings(bool Enabled, string? KeyVaultUri, string SecretName, string Credential, string? TenantId, string? ManagedIdentityClientId)
{
    public const string AzureCli = "AzureCli";
    public const string ManagedIdentity = "ManagedIdentity";

    public static AzureSettings From(IConfiguration configuration)
    {
        var s = configuration.GetSection("Azure");
        return new AzureSettings(
            s.GetValue<bool>("Enabled"),
            s["KeyVaultUri"],
            s["ConnectionStringSecretName"] ?? "ApplicationInsights-ConnectionString",
            s["Credential"] ?? ManagedIdentity,
            s["TenantId"],
            s["ManagedIdentityClientId"]);
    }
}

public static class AzureMonitorExtensions
{
    /// <summary>
    /// Azure Monitor (Application Insights) export, off unless "Azure:Enabled" is true. The connection string is read once
    /// from Key Vault, kept only in memory, and passed to the Azure Monitor distro. It is never configured in a file, logged or
    /// put into an exception message. Call AFTER <see cref="TracingExtensions.AddQuotesTracing"/>: the SQL-stripping processor
    /// added there then runs before the Azure exporter, so SQL text is never exported. Traces, metrics and logs all go to Azure.
    /// </summary>
    public static IServiceCollection AddQuotesAzureMonitor(this IServiceCollection services, IConfiguration configuration)
        => services.AddQuotesAzureMonitor(configuration, ReadFromKeyVault);

    internal static IServiceCollection AddQuotesAzureMonitor(
        this IServiceCollection services, IConfiguration configuration, Func<AzureSettings, string> readSecret)
    {
        var connectionString = ResolveConnectionString(AzureSettings.From(configuration), readSecret);
        if (connectionString is null)
            return services;

        // Exception messages and stack traces can carry data, so logs are redacted before the Azure exporter sees them.
        // (Registered first: processors run in registration order.)
        services.AddOpenTelemetry().WithLogging(logging => logging.AddProcessor(new RedactExceptionProcessor()));
        services.AddOpenTelemetry().UseAzureMonitor(options =>
        {
            options.ConnectionString = connectionString;
            options.EnableLiveMetrics = false;      // no extra live-metrics connection
            // With the default (true) the distro's log filter dropped every log written inside a request when logs arrive through
            // Serilog (only startup logs reached Azure; verified against Application Insights). All logs are exported instead;
            // a log whose trace was sampled out still carries its operation_Id.
            options.EnableTraceBasedLogsSampler = false;
            options.DisableOfflineStorage = true;   // nothing is written to disk
        });
        return services;
    }

    /// <summary>Returns null when Azure is disabled (the reader is never called). Otherwise the connection string, or a sanitized failure.</summary>
    internal static string? ResolveConnectionString(AzureSettings settings, Func<AzureSettings, string> readSecret)
    {
        if (!settings.Enabled)
            return null;

        string? secret;
        try
        {
            secret = readSecret(settings);
        }
        catch (Exception ex)
        {
            // Only the exception TYPE (and HTTP status) is reported; the message could contain anything.
            var status = ex is RequestFailedException rfe ? $", HTTP {rfe.Status}" : "";
            throw new InvalidOperationException(
                $"Azure Monitor is enabled but the Application Insights connection string could not be read from Key Vault ({ex.GetType().Name}{status}). " +
                $"Check Azure:KeyVaultUri, Azure:Credential ({settings.Credential}), the secret name, and that the identity has the 'Key Vault Secrets User' role.");
        }

        if (string.IsNullOrWhiteSpace(secret) || !secret.Contains("InstrumentationKey=", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(
                "Azure Monitor is enabled but the Key Vault secret is missing, empty or not an Application Insights connection string.");

        return secret;
    }

    /// <summary>AzureCliCredential for local development, ManagedIdentityCredential in Azure; chosen explicitly, never probed.</summary>
    internal static string ReadFromKeyVault(AzureSettings settings)
    {
        if (!Uri.TryCreate(settings.KeyVaultUri, UriKind.Absolute, out var vault) || vault.Scheme != Uri.UriSchemeHttps)
            throw new InvalidOperationException("Azure:KeyVaultUri must be an absolute https URL.");

        var options = new SecretClientOptions { Retry = { MaxRetries = 2, NetworkTimeout = TimeSpan.FromSeconds(15) } };
        return new SecretClient(vault, CreateCredential(settings), options).GetSecret(settings.SecretName).Value.Value;
    }

    /// <summary>Also used by the outbox relay for Service Bus.</summary>
    internal static TokenCredential CreateCredential(AzureSettings settings) =>
        settings.Credential switch
        {
            AzureSettings.AzureCli => new AzureCliCredential(new AzureCliCredentialOptions { TenantId = settings.TenantId }),
            AzureSettings.ManagedIdentity => new ManagedIdentityCredential(
                string.IsNullOrWhiteSpace(settings.ManagedIdentityClientId)
                    ? ManagedIdentityId.SystemAssigned
                    : ManagedIdentityId.FromUserAssignedClientId(settings.ManagedIdentityClientId)),
            _ => throw new InvalidOperationException("Azure:Credential must be 'AzureCli' or 'ManagedIdentity'."),
        };

    /// <summary>
    /// Serilog owns logging, so the OpenTelemetry logger provider is never called by Microsoft.Extensions.Logging. This forwards every
    /// Serilog event to it (only when one is registered, i.e. Azure is on), so Azure receives the application logs exactly once.
    /// The EF Core command category is left out because its messages contain SQL text. Console output is unaffected.
    /// </summary>
    internal static LoggerConfiguration ForwardToOpenTelemetry(this LoggerConfiguration logger, IServiceProvider services)
    {
        var providers = new LoggerProviderCollection();
        var any = false;
        foreach (var provider in services.GetServices<ILoggerProvider>().OfType<OpenTelemetryLoggerProvider>())
        {
            providers.AddProvider(provider);
            any = true;
        }

        return any
            ? logger.WriteTo.Logger(forward => forward
                .Filter.ByExcluding(IsEfCoreCommandLog)
                .WriteTo.Providers(providers))
            : logger;
    }

    private static bool IsEfCoreCommandLog(LogEvent e) =>
        e.Properties.TryGetValue("SourceContext", out var v) && v is ScalarValue { Value: string s }
        && s.StartsWith("Microsoft.EntityFrameworkCore.Database.Command", StringComparison.Ordinal);

    /// <summary>Keeps the exception type and stack trace but withholds the message (and inner exceptions) from exported logs.</summary>
    internal sealed class RedactExceptionProcessor : BaseProcessor<LogRecord>
    {
        public override void OnEnd(LogRecord data)
        {
            if (data.Exception is { } ex and not RedactedException)
                data.Exception = new RedactedException(ex);
        }
    }

    internal sealed class RedactedException(Exception original) : Exception("Exception message withheld.")
    {
        private readonly string _type = original.GetType().FullName ?? "Exception";
        private readonly string? _stack = original.StackTrace;

        public string OriginalType => _type;
        public override string? StackTrace => $"{_type}{Environment.NewLine}{_stack}";
    }
}
