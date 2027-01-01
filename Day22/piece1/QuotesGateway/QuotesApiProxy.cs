using System.Net;
using System.Net.Http.Headers;
using Azure.Core;
using Azure.Identity;
using Microsoft.Extensions.Options;
using Polly.CircuitBreaker;
using Polly.RateLimiting;
using Polly.Timeout;

namespace QuotesGateway;

/// <summary>Forwards one request to QuotesApi and adds the managed identity's access token.</summary>
public sealed class QuotesApiProxy(
    HttpClient http, TokenCredential credential, IOptions<GatewayOptions> options, ILogger<QuotesApiProxy> logger)
{
    // Same names as in QuotesApi (GatewayAuthExtensions).
    public const string TokenHeader = "X-Gateway-Authorization";
    public const string RejectedHeader = "X-Gateway-Rejected";

    /// <param name="forwardUserToken">
    /// True only for endpoints that act for a signed-in user: their Authorization header is passed on unchanged and QuotesApi validates it.
    /// </param>
    public async Task ForwardAsync(HttpContext context, bool forwardUserToken)
    {
        var ct = context.RequestAborted;
        try
        {
            using var request = await CreateRequestAsync(context.Request, forwardUserToken, ct);

            request.Headers.Add(TokenHeader, $"Bearer {await GetTokenAsync(ct)}");

            // The whole (small) answer is read before anything is copied. With ResponseHeadersRead, HttpClient.Timeout would
            // stop at the headers, and a body that stalls or breaks off would leave parts of that answer in our error response.
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseContentRead, ct);

            if (response.Headers.Contains(RejectedHeader))
            {
                // Our credential was refused, not the user's. A 401 here would wrongly sign the user out.
                logger.LogError("QuotesApi rejected the gateway's own token with HTTP {StatusCode}", (int)response.StatusCode);
                await WriteProblemAsync(context, StatusCodes.Status502BadGateway);
                return;
            }

            await CopyResponseAsync(response, context.Response, ct);
        }
        catch (Exception) when (ct.IsCancellationRequested)
        {
            // The browser went away; there is nobody to answer.
        }
        catch (BadHttpRequestException e)
        {
            await WriteProblemAsync(context, e.StatusCode); // e.g. 413 for an oversized body
        }
        catch (AuthenticationFailedException e)
        {
            // Includes CredentialUnavailableException. There is no fallback credential on purpose.
            logger.LogError(e, "Could not get a managed identity token");
            await WriteProblemAsync(context, StatusCodes.Status503ServiceUnavailable);
        }
        catch (BrokenCircuitException e)
        {
            // More than 4 s also tells the Angular app to stop retrying.
            logger.LogWarning("Refused: the QuotesApi circuit is open");
            await WriteRefusedAsync(context, e.RetryAfter);
        }
        catch (RateLimiterRejectedException)
        {
            logger.LogWarning("Refused: too many QuotesApi calls in progress (bulkhead full)");
            await WriteRefusedAsync(context, retryAfter: null);
        }
        catch (Exception e) when (e is OperationCanceledException or TimeoutRejectedException)
        {
            logger.LogError(e, "QuotesApi did not answer in time");
            await WriteProblemAsync(context, StatusCodes.Status504GatewayTimeout);
        }
        catch (HttpRequestException e)
        {
            logger.LogError(e, "QuotesApi could not be reached");
            await WriteProblemAsync(context, StatusCodes.Status502BadGateway);
        }
    }

    /// <summary>Azure.Identity caches the token and renews it before it expires.</summary>
    private async Task<string> GetTokenAsync(CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(options.Value.TokenTimeout);
        try
        {
            var token = await credential.GetTokenAsync(new TokenRequestContext([options.Value.TokenScope]), limit.Token);
            return token.Token;
        }
        catch (OperationCanceledException e) when (!ct.IsCancellationRequested)
        {
            throw new AuthenticationFailedException("Timed out getting a managed identity token.", e);
        }
    }

    private static async Task<HttpRequestMessage> CreateRequestAsync(HttpRequest source, bool forwardUserToken, CancellationToken ct)
    {
        // Only the path and query of an already matched route; the host is always HttpClient.BaseAddress.
        var request = new HttpRequestMessage(new HttpMethod(source.Method), $"{source.Path.ToUriComponent()}{source.QueryString.ToUriComponent()}");

        if (HttpMethods.IsPost(source.Method))
        {
            using var body = new MemoryStream();
            await source.Body.CopyToAsync(body, ct);
            request.Content = new ByteArrayContent(body.ToArray());
            if (MediaTypeHeaderValue.TryParse(source.ContentType, out var contentType))
                request.Content.Headers.ContentType = contentType;
        }

        if (forwardUserToken && source.Headers.Authorization is [{ Length: > 0 } authorization])
            request.Headers.TryAddWithoutValidation("Authorization", authorization);

        return request;
    }

    private static async Task CopyResponseAsync(HttpResponseMessage source, HttpResponse target, CancellationToken ct)
    {
        target.StatusCode = (int)source.StatusCode;
        if (source.Headers.RetryAfter is { } retryAfter)
            target.Headers.RetryAfter = retryAfter.ToString();
        if (source.Headers.Location is { } location)
            target.Headers.Location = location.OriginalString;
        if (source.Headers.WwwAuthenticate.Count > 0)
            target.Headers.WWWAuthenticate = source.Headers.WwwAuthenticate.ToString();

        if (source.StatusCode is HttpStatusCode.NoContent)
            return;

        target.ContentType = source.Content.Headers.ContentType?.ToString();
        target.ContentLength = source.Content.Headers.ContentLength;
        await source.Content.CopyToAsync(target.Body, ct);
    }

    /// <summary>503 for a call that was never sent. Retry-After is in whole seconds, rounded up, and at least 1.</summary>
    private static Task WriteRefusedAsync(HttpContext context, TimeSpan? retryAfter)
    {
        var seconds = Math.Max(1, (int)Math.Ceiling((retryAfter ?? TimeSpan.Zero).TotalSeconds));
        context.Response.Headers.RetryAfter = seconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return WriteProblemAsync(context, StatusCodes.Status503ServiceUnavailable);
    }

    private static Task WriteProblemAsync(HttpContext context, int status)
    {
        if (!context.Response.HasStarted)
            return Results.Problem(statusCode: status).ExecuteAsync(context);

        // The answer broke off halfway: drop the connection so the browser sees a failure, not a short but "complete" body.
        context.Abort();
        return Task.CompletedTask;
    }
}
