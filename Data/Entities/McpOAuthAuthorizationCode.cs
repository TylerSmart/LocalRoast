namespace App.Data.Entities;

public sealed class McpOAuthAuthorizationCode : IAuditable
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid OAuthClientId { get; set; }

    public Guid UserId { get; set; }

    public string CodeHash { get; set; } = string.Empty;

    public string RedirectUri { get; set; } = string.Empty;

    public string Scope { get; set; } = "mcp:tools";

    public string? CodeChallenge { get; set; }

    public string? CodeChallengeMethod { get; set; }

    public string? Resource { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }

    public DateTimeOffset? ConsumedAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public string CreatedBy { get; set; } = "System";

    public DateTimeOffset ModifiedAt { get; set; }

    public string ModifiedBy { get; set; } = "System";

    public McpOAuthClient OAuthClient { get; set; } = null!;

    public User User { get; set; } = null!;
}
