using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using Azure.Identity;
using Microsoft.Extensions.Options;

namespace QuotesGateway.Tests;

public class GatewayTests
{
    private const string Token = "managed-identity-token";

    private static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static async Task<(HttpResponseMessage Response, StubApi Api, FakeCredential Credential)> SendAsync(
        HttpRequestMessage request, Func<HttpRequestMessage, HttpResponseMessage>? answer = null, Func<string>? token = null)
    {
        var api = new StubApi(answer ?? (_ => Json("[]")));
        var credential = new FakeCredential(token ?? (() => Token));
        await using var gateway = new GatewayFactory(api, credential);
        var response = await gateway.CreateClient().SendAsync(request);
        await response.Content.LoadIntoBufferAsync();
        return (response, api, credential);
    }

    [Fact]
    public async Task Read_CarriesTheManagedIdentityToken_AndNothingTheCallerInvented()
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/quotes?page=2&size=10");
        request.Headers.Add(QuotesApiProxy.TokenHeader, "Bearer forged");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "user");

        var (response, api, credential) = await SendAsync(request, _ => Json("""[{"id":1,"author":"A","text":"T"}]"""));

        Assert.Equal("""[{"id":1,"author":"A","text":"T"}]""", await response.Content.ReadAsStringAsync());
        var sent = Assert.Single(api.Received).Request;
        Assert.Equal("https://api.example/api/quotes?page=2&size=10", sent.RequestUri!.AbsoluteUri);
        Assert.Equal($"Bearer {Token}", Assert.Single(sent.Headers.GetValues(QuotesApiProxy.TokenHeader)));
        Assert.Null(sent.Headers.Authorization); // reads never act for a user
        Assert.Equal([$"api://{GatewayFactory.Audience}/.default"], credential.Scopes);
    }

    [Fact]
    public async Task Create_PassesTheUsersTokenAndBodyUnchanged()
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/quotes") { Content = JsonContent.Create(new { author = "Zoë", text = "T" }) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "user");

        var (response, api, _) = await SendAsync(request, _ => Json("""{"id":5}""", HttpStatusCode.Created));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var (sent, body) = Assert.Single(api.Received);
        Assert.Equal("Bearer user", sent.Headers.Authorization!.ToString());
        Assert.Equal("""{"author":"Zo\u00EB","text":"T"}""", body);
        Assert.Equal("application/json", sent.Content!.Headers.ContentType!.MediaType);
    }

    [Theory]
    [InlineData("DELETE", "/api/quotes/1")]
    [InlineData("POST", "/api/auth/refresh")]
    [InlineData("GET", "/api/collections/1")]
    [InlineData("GET", "/api/quotes/1/x")]
    [InlineData("GET", "/api/quotes/abc")]
    [InlineData("GET", "/")]
    public async Task AnythingTheAppDoesNotCall_NeverReachesTheApi(string method, string path)
    {
        var (response, api, credential) = await SendAsync(new HttpRequestMessage(new HttpMethod(method), path));

        Assert.True(response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.MethodNotAllowed);
        Assert.Empty(api.Received);
        Assert.Empty(credential.Scopes);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task RejectedGatewayToken_Is502_SoTheUserIsNotSignedOut(HttpStatusCode status)
    {
        var (response, _, _) = await SendAsync(new HttpRequestMessage(HttpMethod.Get, "/api/quotes"), _ =>
        {
            var rejected = Json("{}", status);
            rejected.Headers.Add(QuotesApiProxy.RejectedHeader, "true");
            return rejected;
        });

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
    }

    [Fact]
    public async Task RejectedUser_Stays401()
    {
        var (response, _, _) = await SendAsync(
            new HttpRequestMessage(HttpMethod.Post, "/api/quotes") { Content = JsonContent.Create(new { }) }, _ => Json("{}", HttpStatusCode.Unauthorized));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task NoManagedIdentityToken_Is503_AndTheApiIsNotCalled()
    {
        var (response, api, _) = await SendAsync(new HttpRequestMessage(HttpMethod.Get, "/api/quotes"),
            token: () => throw new CredentialUnavailableException("internal detail"));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.DoesNotContain("internal detail", await response.Content.ReadAsStringAsync());
        Assert.Empty(api.Received);
    }

    [Fact]
    public async Task ManagedIdentityThatNeverAnswers_Is503_WithinTheLimit()
    {
        var api = new StubApi(_ => Json("[]"));
        await using var gateway = new GatewayFactory(api, new HangingCredential());

        var response = await gateway.CreateClient().GetAsync("/api/quotes").WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Empty(api.Received);
    }

    [Fact]
    public async Task ApiUnreachableOrSlow_Is502Or504()
    {
        var (down, _, _) = await SendAsync(new HttpRequestMessage(HttpMethod.Get, "/api/quotes"), _ => throw new HttpRequestException("internal detail"));
        var (slow, _, _) = await SendAsync(new HttpRequestMessage(HttpMethod.Get, "/api/quotes"), _ => throw new TaskCanceledException());

        Assert.Equal(HttpStatusCode.BadGateway, down.StatusCode);
        Assert.DoesNotContain("internal detail", await down.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.GatewayTimeout, slow.StatusCode);
    }

    // The API's headers arrive at once (200, with a length), but the body does not.
    private static HttpResponseMessage Interrupted(InterruptedBody body)
    {
        var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(body) };
        response.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        response.Content.Headers.ContentLength = 5000;
        response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(77));
        return response;
    }

    [Theory]
    [InlineData("", true, HttpStatusCode.GatewayTimeout)]
    [InlineData("[{\"id\":1,", true, HttpStatusCode.GatewayTimeout)]
    [InlineData("", false, HttpStatusCode.BadGateway)]
    [InlineData("[{\"id\":1,", false, HttpStatusCode.BadGateway)]
    public async Task ApiBodyThatStallsOrBreaks_IsACleanError_WithinTheTimeout(string start, bool stall, HttpStatusCode expected)
    {
        var body = new InterruptedBody(Encoding.UTF8.GetBytes(start), stall);
        await using var gateway = new GatewayFactory(new StubApi(_ => Interrupted(body)), new FakeCredential(() => Token), TimeSpan.FromMilliseconds(500));

        var response = await gateway.CreateClient().GetAsync("/api/quotes").WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(expected, response.StatusCode);
        Assert.Null(response.Headers.RetryAfter); // nothing of the abandoned answer is left
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType!.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<System.Text.Json.JsonElement>();
        Assert.Equal((int)expected, problem.GetProperty("status").GetInt32());
    }

    [Fact]
    public async Task BrowserThatLeaves_CancelsTheApiCall_AlsoDuringTheBody()
    {
        var body = new InterruptedBody([], stall: true);
        await using var gateway = new GatewayFactory(new StubApi(_ => Interrupted(body)), new FakeCredential(() => Token));
        using var browser = new CancellationTokenSource();

        var call = gateway.CreateClient().GetAsync("/api/quotes", browser.Token);
        await body.Stalled.Task.WaitAsync(TimeSpan.FromSeconds(5));
        browser.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call);
        await body.Cancelled.Task.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task Cors_AllowsOnlyTheStaticWebApp_AlsoOnErrors()
    {
        static HttpRequestMessage From(string origin, HttpMethod method)
        {
            var request = new HttpRequestMessage(method, "/api/quotes");
            request.Headers.Add("Origin", origin);
            if (method == HttpMethod.Options)
            {
                request.Headers.Add("Access-Control-Request-Method", "POST");
                request.Headers.Add("Access-Control-Request-Headers", "authorization,content-type");
            }
            return request;
        }
        const string header = "Access-Control-Allow-Origin";

        var (preflight, api, _) = await SendAsync(From(GatewayFactory.Origin, HttpMethod.Options));
        Assert.Equal(GatewayFactory.Origin, Assert.Single(preflight.Headers.GetValues(header)));
        Assert.Empty(api.Received);

        // Without the header the app would see "network error" instead of the real status.
        var (failed, _, _) = await SendAsync(From(GatewayFactory.Origin, HttpMethod.Get), token: () => throw new CredentialUnavailableException("x"));
        Assert.Equal(GatewayFactory.Origin, Assert.Single(failed.Headers.GetValues(header)));

        var (other, _, _) = await SendAsync(From("https://evil.example", HttpMethod.Get));
        Assert.False(other.Headers.Contains(header));
    }

    [Theory]
    [InlineData("http://api.example", GatewayFactory.Origin)]           // a token must not travel in clear text
    [InlineData("https://api.example", GatewayFactory.Origin + "/")]    // would never equal a browser's Origin header
    [InlineData("https://api.example", "*")]
    public void UnsafeSettings_AreInvalid(string api, string origin) =>
        Assert.False(new GatewayOptions
        {
            ApiBaseUrl = new Uri(api), AllowedOrigin = origin, ApiAudience = GatewayFactory.Audience, IdentityClientId = GatewayFactory.Audience,
        }.IsValid());
}
