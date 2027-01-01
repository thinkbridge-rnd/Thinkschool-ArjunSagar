using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Azure.Messaging.ServiceBus;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using QuotesApi.Data;
using QuotesApi.Outbox;

namespace Quotes.Tests.Integration;

/// <summary>The real endpoint, database and relay. Only the Service Bus sender is a fake; the crash demo uses the real one.</summary>
[Collection(IntegrationCollection.Name)]
public sealed class OutboxTests : IDisposable
{
    // A file database: the relay and the requests use separate connections, as in production.
    private readonly QuotesApiFactory _factory = new(useFileDatabase: true);
    private readonly FakeSender _sender = new();
    private HttpClient? _http;

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task Post_SavesTheQuoteAndOnePendingEventWithItsGeneratedId_WhileTheRelayIsOff()
    {
        var id = await PostAsync("Ada");

        var saved = Assert.Single(await OutboxAsync());
        Assert.NotEqual(Guid.Empty, saved.EventId);
        Assert.Null(saved.SentAtUtc);
        Assert.Equal(_factory.Clock.UtcNow.UtcDateTime, saved.CreatedAtUtc);
        Assert.Equal(new QuotePublished(id, "Ada", "Text"), JsonSerializer.Deserialize<QuotePublished>(saved.Payload));

        Assert.DoesNotContain(_factory.Services.GetServices<IHostedService>(), s => s is OutboxRelay);
        Assert.Null(_factory.Services.GetService<ServiceBusClient>());
    }

    [Fact]
    public async Task Post_WhenTheOutboxInsertFails_RollsBackTheQuoteToo()
    {
        var http = await _factory.CreateClient().LoginAsync(_factory.Services);
        await RenameTableAsync("OutboxMessages", "Unavailable");

        var failed = await http.PostAsJsonAsync("/api/quotes", new { author = "Ada", text = "Text" });

        Assert.Equal(HttpStatusCode.InternalServerError, failed.StatusCode);
        // The quote INSERT itself had succeeded: the failing statement is the one after it, on the outbox table.
        Assert.Contains(_factory.Logs.Entries, l =>
            l.Message.StartsWith("Failed executing DbCommand") && l.Message.Contains("OutboxMessages"));
        Assert.Equal(0, await InDbAsync(db => db.Quotes.IgnoreQueryFilters().CountAsync()));
    }

    [Fact]
    public async Task Relay_KeepsAFailedEventPending_PublishesTheOnesAfterIt_AndRetriesWithTheSameMessageId()
    {
        await PostAsync("First");
        _factory.Clock.UtcNow = _factory.Clock.UtcNow.AddSeconds(1);
        await PostAsync("Second");
        var events = (await OutboxAsync()).OrderBy(m => m.CreatedAtUtc).ToList();
        var (first, second) = (events[0].EventId, events[1].EventId);

        _sender.OnSend = id => id == $"{first}" ? throw new ServiceBusException("rejected", ServiceBusFailureReason.GeneralError) : Task.CompletedTask;
        await RunRelayPassAsync();

        Assert.Equal([$"{first}", $"{second}"], _sender.Attempts);
        Assert.Null(await SentAtAsync(first));
        Assert.NotNull(await SentAtAsync(second));

        DateTime? sentAtDuringSend = DateTime.MaxValue;
        _sender.OnSend = async _ => sentAtDuringSend = await SentAtAsync(first);
        await RunRelayPassAsync();
        await RunRelayPassAsync(); // nothing is left to send

        Assert.Equal([$"{first}", $"{second}", $"{first}"], _sender.Attempts);
        Assert.Null(sentAtDuringSend); // marked only after the send
        Assert.NotNull(await SentAtAsync(first));
    }

    [Fact]
    public async Task Relay_WhenMarkingSentFails_PublishesAgainWithTheSameMessageId()
    {
        await PostAsync("Ada");
        var eventId = Assert.Single(await OutboxAsync()).EventId;

        // The broker accepts the message, and then the database is unavailable for the update.
        _sender.OnSend = _ => RenameTableAsync("OutboxMessages", "Unavailable");
        await RunRelayPassAsync();
        await RenameTableAsync("Unavailable", "OutboxMessages");
        Assert.Null(await SentAtAsync(eventId));

        _sender.OnSend = _ => Task.CompletedTask;
        await RunRelayPassAsync();

        Assert.Equal([$"{eventId}", $"{eventId}"], _sender.Attempts);
        Assert.NotNull(await SentAtAsync(eventId));
    }

    [Fact]
    public void DemoPause_OutsideDevelopment_StopsStartup()
    {
        using var host = _factory.WithWebHostBuilder(b => b.UseSetting("Outbox:DemoPauseAt", "BeforePublish")); // environment: Testing

        var failure = Assert.Throws<OptionsValidationException>(() => host.CreateClient());

        Assert.Contains("only in the Development environment", failure.Message);
    }

    private async Task<int> PostAsync(string author)
    {
        // One login per test: a token issued after a test advances the clock would not be valid yet.
        _http ??= await _factory.CreateClient().LoginAsync(_factory.Services);
        var res = await _http.PostAsJsonAsync("/api/quotes", new { author, text = "Text" });
        Assert.Equal(HttpStatusCode.Created, res.StatusCode);
        return (await res.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
    }

    private async Task RunRelayPassAsync()
    {
        using var relay = new OutboxRelay(_factory.Services.GetRequiredService<IServiceScopeFactory>(), _sender, _factory.Clock,
            Options.Create(new OutboxOptions()), NullLogger<OutboxRelay>.Instance);
        await relay.PublishPendingAsync(CancellationToken.None);
    }

    private Task<List<OutboxMessage>> OutboxAsync() => InDbAsync(db => db.OutboxMessages.AsNoTracking().ToListAsync());

    private Task<DateTime?> SentAtAsync(Guid eventId) =>
        InDbAsync(db => db.OutboxMessages.Where(m => m.EventId == eventId).Select(m => m.SentAtUtc).SingleAsync());

    private Task<int> RenameTableAsync(string from, string to) => InDbAsync(db => db.Database.ExecuteSqlRawAsync(
        DatabaseFixture.UsesSqlServer ? $"EXEC sp_rename '{from}', '{to}'" : $"ALTER TABLE {from} RENAME TO {to}"));

    private async Task<T> InDbAsync<T>(Func<QuotesDbContext, Task<T>> action)
    {
        await using var scope = _factory.Services.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<QuotesDbContext>());
    }

    private sealed class FakeSender : ServiceBusSender
    {
        public List<string> Attempts { get; } = [];
        public Func<string, Task> OnSend { get; set; } = _ => Task.CompletedTask;

        public override Task SendMessageAsync(ServiceBusMessage message, CancellationToken cancellationToken = default)
        {
            Attempts.Add(message.MessageId);
            return OnSend(message.MessageId);
        }
    }
}
