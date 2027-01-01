using Azure.Core;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace QuotesGateway.Tests;

/// <summary>The real gateway; only the managed identity and the network connection to QuotesApi are replaced.</summary>
public sealed class GatewayFactory(
    HttpMessageHandler quotesApi, TokenCredential credential, TimeSpan? apiTimeout = null,
    Action<QuotesApiResilienceOptions>? resilience = null, ILoggerProvider? logs = null) : WebApplicationFactory<QuotesApiProxy>
{
    public const string Origin = "https://web.example";
    public const string Audience = "aaaaaaaa-0000-0000-0000-000000000001";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("Gateway:ApiBaseUrl", "https://api.example");
        builder.UseSetting("Gateway:ApiAudience", Audience);
        builder.UseSetting("Gateway:IdentityClientId", "dddddddd-0000-0000-0000-000000000004");
        builder.UseSetting("Gateway:AllowedOrigin", Origin);
        builder.UseSetting("Gateway:TokenTimeout", "00:00:00.200");
        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton(credential);
            services.Configure(resilience ?? (o => o.RetryDelay = TimeSpan.FromMilliseconds(1))); // only the waiting is shortened
            if (logs is not null) services.AddSingleton(logs);
            services.AddHttpClient(nameof(QuotesApiProxy)).ConfigurePrimaryHttpMessageHandler(() => quotesApi)
                .ConfigureHttpClient(http => http.Timeout = apiTimeout ?? http.Timeout);
        });
    }
}

public sealed class FakeCredential(Func<string> token) : TokenCredential
{
    public List<string> Scopes { get; } = [];

    public override AccessToken GetToken(TokenRequestContext context, CancellationToken ct)
    {
        Scopes.AddRange(context.Scopes);
        return new AccessToken(token(), DateTimeOffset.UtcNow.AddHours(1));
    }

    public override ValueTask<AccessToken> GetTokenAsync(TokenRequestContext context, CancellationToken ct) => new(GetToken(context, ct));
}

/// <summary>Never answers, like Azure.Identity while it retries an identity endpoint that is not there.</summary>
public sealed class HangingCredential : TokenCredential
{
    public override AccessToken GetToken(TokenRequestContext context, CancellationToken ct) => throw new NotSupportedException();

    public override async ValueTask<AccessToken> GetTokenAsync(TokenRequestContext context, CancellationToken ct)
    {
        await Task.Delay(TimeSpan.FromSeconds(20), ct);
        return default;
    }
}

/// <summary>A response body that delivers some bytes and then stalls until cancelled, or breaks off.</summary>
public sealed class InterruptedBody(byte[] start, bool stall) : Stream
{
    private int _position;

    public TaskCompletionSource Stalled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource Cancelled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
    {
        if (_position < start.Length)
        {
            var count = Math.Min(buffer.Length, start.Length - _position);
            start.AsMemory(_position, count).CopyTo(buffer);
            _position += count;
            return count;
        }

        if (!stall) throw new IOException("connection reset");

        Stalled.TrySetResult();
        try { await Task.Delay(TimeSpan.FromSeconds(30), ct); }
        catch (OperationCanceledException) { Cancelled.TrySetResult(); throw; }
        return 0;
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) => ReadAsync(buffer.AsMemory(offset, count), ct).AsTask();
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}

public sealed class StubApi(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
{
    public List<(HttpRequestMessage Request, string? Body)> Received { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Received.Add((request, request.Content is null ? null : await request.Content.ReadAsStringAsync(ct)));
        return answer(request);
    }
}
