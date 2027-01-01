using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.Options;
using QuotesApi.Outbox;

namespace QuotesApi.Extensions;

public static class OutboxExtensions
{
    /// <summary>The relay and its Service Bus client exist only when Outbox:Enabled is true. Events are saved either way.</summary>
    public static IServiceCollection AddOutbox(this IServiceCollection services, IConfiguration configuration)
    {
        var section = configuration.GetSection(OutboxOptions.SectionName);

        services.AddOptions<OutboxOptions>()
            .Bind(section)
            .ValidateDataAnnotations()
            .Validate(o => !o.Enabled || (o.Namespace.Length > 0 && o.Topic.Length > 0),
                "Outbox:Namespace and Outbox:Topic are required when Outbox:Enabled is true.")
            .Validate<IHostEnvironment>((o, environment) => o.DemoPauseAt == OutboxPausePoint.None || environment.IsDevelopment(),
                "Outbox:DemoPauseAt is allowed only in the Development environment.")
            .ValidateOnStart();

        if (!section.GetValue<bool>(nameof(OutboxOptions.Enabled)))
            return services;

        services.AddSingleton(sp => new ServiceBusClient(
            sp.GetRequiredService<IOptions<OutboxOptions>>().Value.Namespace,
            AzureMonitorExtensions.CreateCredential(AzureSettings.From(configuration)),
            new ServiceBusClientOptions
            {
                // At most 3 tries of 10 s per event and pass. The next pass tries again.
                RetryOptions = new ServiceBusRetryOptions { MaxRetries = 2, TryTimeout = TimeSpan.FromSeconds(10) },
            }));
        services.AddSingleton(sp => sp.GetRequiredService<ServiceBusClient>()
            .CreateSender(sp.GetRequiredService<IOptions<OutboxOptions>>().Value.Topic));
        services.AddHostedService<OutboxRelay>();

        return services;
    }
}
