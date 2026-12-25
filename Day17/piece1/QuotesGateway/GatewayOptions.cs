namespace QuotesGateway;

/// <summary>Public addresses and identifiers only; the gateway has no secret.</summary>
public sealed class GatewayOptions
{
    /// <summary>Base URL of QuotesApi. HTTPS only, because every call carries a token.</summary>
    public Uri? ApiBaseUrl { get; set; }

    /// <summary>Application (client) ID of the app registration that represents QuotesApi.</summary>
    public string? ApiAudience { get; set; }

    /// <summary>Client ID of the gateway's user-assigned managed identity.</summary>
    public string? IdentityClientId { get; set; }

    /// <summary>The Static Web App's origin, e.g. https://name.azurestaticapps.net (no trailing slash).</summary>
    public string? AllowedOrigin { get; set; }

    /// <summary>Limit for getting a token. Azure.Identity's own retries can take more than a minute when no identity is available.</summary>
    public TimeSpan TokenTimeout { get; set; } = TimeSpan.FromSeconds(10);

    public string TokenScope => $"api://{ApiAudience}/.default";

    public bool IsValid() =>
        ApiBaseUrl is { IsAbsoluteUri: true, Scheme: "https", AbsolutePath: "/" } &&
        Guid.TryParseExact(ApiAudience, "D", out _) &&
        Guid.TryParseExact(IdentityClientId, "D", out _) &&
        Uri.TryCreate(AllowedOrigin, UriKind.Absolute, out var origin) &&
        origin.Scheme == "https" && origin.GetLeftPart(UriPartial.Authority) == AllowedOrigin;
}
