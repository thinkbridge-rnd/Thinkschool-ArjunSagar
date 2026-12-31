namespace QuotesApi.Models;

/// <summary>
/// Stable, issuer-aware identity of the authenticated user who created a quote.
/// The issuer is part of the identity so a subject from one provider can never match another's.
/// </summary>
public sealed record QuoteOwner
{
    public string Issuer { get; }
    public string Subject { get; }

    public QuoteOwner(string issuer, string subject)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(issuer);
        ArgumentException.ThrowIfNullOrWhiteSpace(subject);
        Issuer = issuer;
        Subject = subject;
    }
}
