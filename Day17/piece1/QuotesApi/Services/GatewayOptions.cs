namespace QuotesApi.Services;

/// <summary>
/// Which workload may call this API. All values are public identifiers; there is no secret.
/// </summary>
public sealed class GatewayOptions
{
    public const string SectionName = "Gateway";

    /// <summary>
    /// When true, every /api request must carry a valid Entra token of the gateway's managed identity, or a valid user token.
    /// Unset means true in Production (so a forgotten setting stops the start-up instead of opening the API) and false elsewhere.
    /// </summary>
    public bool? Required { get; set; }

    /// <summary>Tenant of the Azure subscription that holds the managed identity (not the tenant in <see cref="EntraOptions"/>).</summary>
    public string? TenantId { get; set; }

    /// <summary>Application (client) ID of the app registration that represents this API; the `aud` of v2 access tokens.</summary>
    public string? Audience { get; set; }

    /// <summary>Object (principal) ID of the gateway's managed identity; the `oid` of its tokens.</summary>
    public string? PrincipalId { get; set; }

    public string Authority => $"https://login.microsoftonline.com/{TenantId}/v2.0";

    public bool IsComplete() =>
        Guid.TryParseExact(TenantId, "D", out _) &&
        Guid.TryParseExact(Audience, "D", out _) &&
        Guid.TryParseExact(PrincipalId, "D", out _);
}
