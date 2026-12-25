using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using QuotesApi.Services;

namespace QuotesApi.Extensions;

/// <summary>
/// Workload authentication: proves that a request comes from the gateway's managed identity. It is separate from user
/// authentication (<see cref="AuthExtensions"/>): the token has its own header, and it never becomes HttpContext.User, so
/// the gateway gains no scope, no ownership and no write permission. Users still need their own bearer token for those.
/// Direct clients (curl, Postman) do not need the gateway: they sign in and send their user token, as before.
/// </summary>
public static class GatewayAuthExtensions
{
    public const string Scheme = "Gateway";

    /// <summary>Carries "Bearer {token}". Authorization stays free for the signed-in user's token.</summary>
    public const string TokenHeader = "X-Gateway-Authorization";

    /// <summary>Set on a 401/403 caused by the gateway's token, so the gateway never mistakes it for the user's.</summary>
    public const string RejectedHeader = "X-Gateway-Rejected";

    public static IServiceCollection AddGatewayAuth(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<GatewayOptions>()
            .Bind(configuration.GetSection(GatewayOptions.SectionName))
            .PostConfigure<IHostEnvironment>((o, env) => o.Required ??= env.IsProduction())
            .Validate(o => o.Required != true || o.IsComplete(),
                "Gateway:TenantId, Gateway:Audience and Gateway:PrincipalId must be GUIDs when Gateway:Required is true (the default in Production).")
            .ValidateOnStart();

        services.AddAuthentication().AddJwtBearer(Scheme, _ => { });

        services.AddOptions<JwtBearerOptions>(Scheme)
            .Configure<IOptions<GatewayOptions>, IHttpClientFactory>((bearer, gateway, httpClients) =>
            {
                var o = gateway.Value;
                if (o.Required != true)
                    return;

                bearer.Authority = o.Authority;
                bearer.MapInboundClaims = false;
                bearer.Backchannel = httpClients.CreateClient(EntraBackchannel.ClientName);
                bearer.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuerSigningKey = true,
                    RequireSignedTokens = true,
                    ValidAlgorithms = new[] { SecurityAlgorithms.RsaSha256 },
                    ValidateIssuer = true,
                    ValidIssuer = o.Authority,
                    ValidateAudience = true,
                    ValidAudience = o.Audience,
                    ValidateLifetime = true,
                    RequireExpirationTime = true,
                    ClockSkew = TimeSpan.Zero,
                };
                bearer.Events = new JwtBearerEvents
                {
                    OnMessageReceived = context =>
                    {
                        const string prefix = "Bearer ";
                        var header = context.Request.Headers[TokenHeader].ToString();

                        // Without NoResult the handler would fall back to Authorization, which belongs to the user.
                        if (header.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && header.Length > prefix.Length)
                            context.Token = header[prefix.Length..].Trim();
                        else
                            context.NoResult();

                        return Task.CompletedTask;
                    }
                };
            });

        return services;
    }

    /// <summary>
    /// Every /api request needs one valid credential: the gateway's token, or a user's bearer token. Only /api/auth is open
    /// without either, because that is where a direct client gets its token. /health stays open for probes.
    /// Endpoint policies (scopes, ownership) still run afterwards, whichever way the request came in.
    /// </summary>
    public static WebApplication UseGatewayAuth(this WebApplication app)
    {
        var options = app.Services.GetRequiredService<IOptions<GatewayOptions>>().Value;
        if (options.Required != true)
            return app;

        var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("QuotesApi.GatewayAuth");

        app.UseWhen(context => context.Request.Path.StartsWithSegments("/api"), api => api.Use(async (context, next) =>
        {
            if (!context.Request.Headers.ContainsKey(TokenHeader))
            {
                if (context.Request.Path.StartsWithSegments("/api/auth") || (await context.AuthenticateAsync()).Succeeded)
                    await next(context);
                else
                    await context.ChallengeAsync(); // 401 Bearer, the same answer a protected endpoint gives
                return;
            }

            // A gateway token that is present must be valid; a user token never makes up for a bad one.
            var result = await context.AuthenticateAsync(Scheme);
            if (!result.Succeeded)
            {
                // The type only: exception messages can quote parts of the token.
                logger.LogWarning("Gateway token rejected: {Reason}", result.Failure?.GetType().Name ?? "missing");
                Reject(context, StatusCodes.Status401Unauthorized);
                return;
            }

            var caller = result.Principal.FindFirst("oid")?.Value;
            if (!string.Equals(caller, options.PrincipalId, StringComparison.OrdinalIgnoreCase))
            {
                logger.LogWarning("Gateway token rejected: valid token of another caller {CallerObjectId}", caller);
                Reject(context, StatusCodes.Status403Forbidden);
                return;
            }

            logger.LogInformation(
                "Gateway token accepted: issuer {TokenIssuer}, audience {TokenAudience}, caller {CallerObjectId}, expires {TokenExpires:u}",
                options.Authority, options.Audience, caller, result.Properties?.ExpiresUtc);

            await next(context);
        }));

        return app;
    }

    // The body is written by UseStatusCodePages, like every other bare 401/403 of this API.
    private static void Reject(HttpContext context, int status)
    {
        context.Response.StatusCode = status;
        context.Response.Headers[RejectedHeader] = "true";
    }
}
