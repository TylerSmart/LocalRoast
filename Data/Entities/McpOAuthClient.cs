namespace App.Data.Entities;

public sealed class McpOAuthClient : IAuditable
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid? OwnerUserId { get; set; }

    public string ClientId { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string? ClientSecretPrefix { get; set; }

    public string? ClientSecretHash { get; set; }

    public string RedirectUrisJson { get; set; } = "[]";

    public bool IsDynamic { get; set; }

    public DateTimeOffset? LastUsedAt { get; set; }

    public DateTimeOffset? RevokedAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public string CreatedBy { get; set; } = "System";

    public DateTimeOffset ModifiedAt { get; set; }

    public string ModifiedBy { get; set; } = "System";

    public User? OwnerUser { get; set; }
}
