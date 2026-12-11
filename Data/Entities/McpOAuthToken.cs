namespace App.Data.Entities;

public sealed class McpOAuthToken : IAuditable
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid OAuthClientId { get; set; }

    public Guid UserId { get; set; }

    public Guid? AuthorizationCodeId { get; set; }

    public string AccessTokenHash { get; set; } = string.Empty;

    public string RefreshTokenHash { get; set; } = string.Empty;

    public string Scope { get; set; } = "mcp:tools";

    public string? Resource { get; set; }

    public DateTimeOffset AccessTokenExpiresAt { get; set; }

    public DateTimeOffset RefreshTokenExpiresAt { get; set; }

    public DateTimeOffset? LastUsedAt { get; set; }

    public DateTimeOffset? RevokedAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public string CreatedBy { get; set; } = "System";

    public DateTimeOffset ModifiedAt { get; set; }

    public string ModifiedBy { get; set; } = "System";

    public McpOAuthClient OAuthClient { get; set; } = null!;

    public User User { get; set; } = null!;

    public McpOAuthAuthorizationCode? AuthorizationCode { get; set; }
}
