using Azure.Identity;
using Azure.Messaging.ServiceBus;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using QuotesMessaging;

const string Usage = """
    Set ServiceBus__Namespace to <name>.servicebus.windows.net and sign in with 'az login'.
      worker --subscription author-stats|quote-audit --name <worker> [--work-ms 300]
      publish           [--start 1] [--count 20]   distinct events
      publish-duplicate [--start 1] [--count 1]    every event twice, with the same MessageId
      publish-poison    [--start 1]                an event without an author
      dlq                                          peek both dead-letter queues
      counts                                       show the consumers' database
    Add --db <file> to choose the database (default quotes-messaging.db).
    """;

var command = args.FirstOrDefault();
var builder = Host.CreateApplicationBuilder(args);
var config = builder.Configuration;

builder.Logging.ClearProviders().AddSimpleConsole(o =>
{
    o.SingleLine = true;
    o.UseUtcTimestamp = true;
    o.TimestampFormat = "HH:mm:ss.fff ";
});
builder.Logging.AddFilter("Azure", LogLevel.Warning);
builder.Services.Configure<HostOptions>(o => o.ShutdownTimeout = TimeSpan.FromSeconds(15)); // above the 5 s settlement limit

builder.Services.AddSingleton(new QuoteEventStore(config["db"] ?? "quotes-messaging.db"));
builder.Services.AddSingleton(_ => new ServiceBusClient(
    config["ServiceBus:Namespace"] ?? throw new InvalidOperationException("ServiceBus__Namespace is not set."),
    new AzureCliCredential())); // the signed-in az user; there is no connection string or secret
builder.Services.AddSingleton<QuotePublisher>();
builder.Services.AddSingleton<DeadLetterReader>();

if (command == "worker")
{
    var subscription = config["subscription"];
    if (!Topology.Subscriptions.Contains(subscription) || string.IsNullOrWhiteSpace(config["name"]))
    {
        Console.Error.WriteLine(Usage);
        return 1;
    }

    builder.Services.AddSingleton(new WorkerOptions(config["name"]!, subscription!, config.GetValue("work-ms", 300)));
    builder.Services.AddSingleton<QuoteEventHandler>();
    builder.Services.AddHostedService<QuoteEventWorker>();
}

using var host = builder.Build();
var start = config.GetValue("start", 1);

switch (command)
{
    case "worker":
        await host.RunAsync();
        return 0;
    case "publish":
        await PublishAsync(Quotes(config.GetValue("count", 20)));
        return 0;
    case "publish-duplicate":
        await PublishAsync(Quotes(config.GetValue("count", 1)).SelectMany(q => new[] { q, q }));
        return 0;
    case "publish-poison":
        await PublishAsync([new QuotePublished(start, Author: "", Text: "This event has no author.")]);
        return 0;
    case "dlq":
        foreach (var subscription in Topology.Subscriptions)
            await host.Services.GetRequiredService<DeadLetterReader>().PrintAsync(subscription, Console.Out, CancellationToken.None);
        return 0;
    case "counts":
        await PrintCountsAsync(host.Services.GetRequiredService<QuoteEventStore>());
        return 0;
    default:
        Console.Error.WriteLine(Usage);
        return 1;
}

Task PublishAsync(IEnumerable<QuotePublished> events) =>
    host.Services.GetRequiredService<QuotePublisher>().PublishAsync(events.ToList(), CancellationToken.None);

IEnumerable<QuotePublished> Quotes(int count)
{
    string[] authors = ["Ada Lovelace", "Alan Turing", "Grace Hopper", "Edsger Dijkstra"];
    return Enumerable.Range(start, count).Select(id => new QuotePublished(id, authors[id % authors.Length], $"Quote number {id}"));
}

static async Task PrintCountsAsync(QuoteEventStore store)
{
    await store.InitializeAsync(CancellationToken.None);
    Print("Messages processed (subscription | worker | messages)",
        "SELECT Subscription, ProcessedBy, COUNT(*) FROM ProcessedMessages GROUP BY 1, 2 ORDER BY 1, 2");
    Print("AuthorStats (author | quotes)", "SELECT Author, QuoteCount FROM AuthorStats ORDER BY 1");
    Print("AuthorStats total", "SELECT COALESCE(SUM(QuoteCount), 0) FROM AuthorStats");
    Print("QuoteAudit (rows | distinct quotes)", "SELECT COUNT(*), COUNT(DISTINCT QuoteId) FROM QuoteAudit");

    void Print(string title, string sql)
    {
        Console.WriteLine(title);
        foreach (var row in store.Query(sql))
            Console.WriteLine($"  {row}");
    }
}
