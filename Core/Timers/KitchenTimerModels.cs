using System.ComponentModel.DataAnnotations;

namespace App.Core.Timers;

public sealed record KitchenTimerDto(
    Guid Id,
    Guid? RecipeId,
    string RecipeTitle,
    int? StepNumber,
    string Label,
    int TotalDurationSeconds,
    DateTimeOffset? EndsAtUtc,
    int? PausedRemainingSeconds,
    bool IsPaused,
    DateTimeOffset? CompletedAtUtc,
    DateTimeOffset CreatedAt,
    DateTimeOffset ModifiedAt
);

public sealed record UpsertKitchenTimerRequest(
    Guid? Id,
    Guid? RecipeId,
    [Required, MaxLength(250)] string RecipeTitle,
    int? StepNumber,
    [Required, MaxLength(150)] string Label,
    [Range(1, 86400)] int TotalDurationSeconds,
    DateTimeOffset? EndsAtUtc,
    [Range(0, 86400)] int? PausedRemainingSeconds,
    bool IsPaused,
    DateTimeOffset? CompletedAtUtc
);

public sealed record KitchenTimersChangedEventDto(
    IReadOnlyList<KitchenTimerDto> Timers,
    DateTimeOffset OccurredAt
);
