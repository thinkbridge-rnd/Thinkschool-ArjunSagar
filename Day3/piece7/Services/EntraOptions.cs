using System.ComponentModel.DataAnnotations;

namespace QuotesApi.Services;

/// <summary>
/// Microsoft Entra ID settings. Kept separate from <see cref="JwtOptions"/>: these are
/// public identifiers (no secrets), and signing keys come from Microsoft's discovery metadata.
/// </summary>
public sealed class EntraOptions
{
    public const string SectionName = "Entra";

    /// <summary>Directory (tenant) ID GUID. "common"/"organizations" are deliberately rejected.</summary>
    [Required]
    public string TenantId { get; init; } = null!;

    /// <summary>Application (client) ID of this API; the expected `aud` of v2 access tokens.</summary>
    [Required]
    public string ClientId { get; init; } = null!;

    /// <summary>Tenant-specific v2.0 authority. Also the exact `iss` of v2 tokens from that tenant.</summary>
    public string Authority => $"https://login.microsoftonline.com/{TenantId}/v2.0";
}
