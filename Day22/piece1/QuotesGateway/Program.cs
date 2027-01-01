using Azure.Core;
using Azure.Identity;
using Microsoft.Extensions.Options;
using QuotesGateway;

var builder = WebApplication.CreateBuilder(args);

builder.WebHost.ConfigureKestrel(kestrel => kestrel.Limits.MaxRequestBodySize = 64 * 1024); // the largest valid quote is far smaller

builder.Services.AddOptions<GatewayOptions>()
    .BindConfiguration("Gateway")
    .Validate(o => o.IsValid(), "Gateway: ApiBaseUrl and AllowedOrigin must be https origins; ApiAudience and IdentityClientId must be GUIDs.")
    .ValidateOnStart();

// Exactly one way to authenticate. Not DefaultAzureCredential, which could silently use a client secret or a developer's login.
builder.Services.AddSingleton<TokenCredential>(services => new ManagedIdentityCredential(
    ManagedIdentityId.FromUserAssignedClientId(services.GetRequiredService<IOptions<GatewayOptions>>().Value.IdentityClientId!)));

builder.Services.AddHttpClient<QuotesApiProxy>((services, http) =>
    {
        http.BaseAddress = services.GetRequiredService<IOptions<GatewayOptions>>().Value.ApiBaseUrl;
        http.Timeout = TimeSpan.FromSeconds(100); // QuotesApi scales to zero; a cold start was measured at about 28 s
    })
    .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
    {
        AllowAutoRedirect = false, // never carry the token to another address
        UseCookies = false,
    })
    .AddQuotesApiResilience();

// CORS only lets our page read the answers. It is not access control.
builder.Services.AddCors();
builder.Services.AddOptions<Microsoft.AspNetCore.Cors.Infrastructure.CorsOptions>()
    .Configure<IOptions<GatewayOptions>>((cors, gateway) => cors.AddDefaultPolicy(policy => policy
        .WithOrigins(gateway.Value.AllowedOrigin!)
        .WithMethods("GET", "POST")
        .WithHeaders("Authorization", "Content-Type")
        .WithExposedHeaders("Retry-After")
        .SetPreflightMaxAge(TimeSpan.FromHours(1))));

builder.Services.AddProblemDetails();
builder.Services.AddHealthChecks();

var app = builder.Build();

app.UseStatusCodePages();
app.UseCors();

app.MapHealthChecks("/health");

// Exactly what the Angular app calls. Anything else is 404/405 here and never reaches QuotesApi.
app.MapGet("/api/quotes", (HttpContext context, QuotesApiProxy api) => api.ForwardAsync(context, forwardUserToken: false));
app.MapGet("/api/quotes/{id:int}", (HttpContext context, QuotesApiProxy api) => api.ForwardAsync(context, forwardUserToken: false));
app.MapPost("/api/quotes", (HttpContext context, QuotesApiProxy api) => api.ForwardAsync(context, forwardUserToken: true));
app.MapPost("/api/auth/login", (HttpContext context, QuotesApiProxy api) => api.ForwardAsync(context, forwardUserToken: false));
app.MapPost("/api/auth/logout", (HttpContext context, QuotesApiProxy api) => api.ForwardAsync(context, forwardUserToken: false));

app.Run();

public partial class Program { }
