namespace QuotesApi.Models;

public class User
{
    public int Id { get; set; }
    public string Email { get; set; } = null!;
    public string PasswordHash { get; set; } = null!;

    /// <summary>Grants the quotes.write scope in issued access tokens. Secure default: false.</summary>
    public bool CanEditQuotes { get; set; }
}
