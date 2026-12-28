namespace App.Data.Entities;

public sealed class KitchenTimer : IAuditable
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid? OwnerUserId { get; set; }

    public Guid? RecipeId { get; set; }

    public string RecipeTitle { get; set; } = string.Empty;

    public int? StepNumber { get; set; }

    public string Label { get; set; } = string.Empty;

    public int TotalDurationSeconds { get; set; }

    public DateTimeOffset? EndsAtUtc { get; set; }

    public int? PausedRemainingSeconds { get; set; }

    public bool IsPaused { get; set; }

    public DateTimeOffset? CompletedAtUtc { get; set; }

    public DateTimeOffset? PushDispatchedAtUtc { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public string CreatedBy { get; set; } = "System";

    public DateTimeOffset ModifiedAt { get; set; }

    public string ModifiedBy { get; set; } = "System";
}
