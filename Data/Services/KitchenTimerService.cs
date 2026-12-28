using App.Core.Exceptions;
using App.Core.Push;
using App.Core.Timers;
using App.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace App.Data.Services;

public sealed class KitchenTimerService(
    AppDbContext dbContext,
    TimeProvider? timeProvider = null,
    IKitchenTimerRealtimeNotifier? realtimeNotifier = null,
    IPushNotificationService? pushNotificationService = null,
    ILogger<KitchenTimerService>? logger = null
) : IKitchenTimerService
{
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    public async Task<IReadOnlyList<KitchenTimerDto>> GetActiveTimersAsync(
        CancellationToken cancellationToken = default
    )
    {
        return await dbContext
            .KitchenTimers.AsNoTracking()
            .OrderBy(t => t.CreatedAt)
            .Select(t => MapDto(t))
            .ToListAsync(cancellationToken);
    }

    public async Task<KitchenTimerDto> UpsertTimerAsync(
        Guid? userId,
        UpsertKitchenTimerRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        var recipeTitle = request.RecipeTitle?.Trim() ?? string.Empty;
        var label = request.Label?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(recipeTitle) || recipeTitle.Length > 250)
        {
            throw new DomainValidationException(
                "Recipe title must be between 1 and 250 characters."
            );
        }

        if (string.IsNullOrWhiteSpace(label) || label.Length > 150)
        {
            throw new DomainValidationException(
                "Timer label must be between 1 and 150 characters."
            );
        }

        if (request.TotalDurationSeconds is < 1 or > 86400)
        {
            throw new DomainValidationException(
                "Timer duration must be between 1 and 86,400 seconds."
            );
        }

        var id = request.Id is { } provided && provided != Guid.Empty ? provided : Guid.NewGuid();
        var existing = await dbContext.KitchenTimers.FirstOrDefaultAsync(
            t => t.Id == id,
            cancellationToken
        );

        var now = _timeProvider.GetUtcNow();
        if (existing is null)
        {
            existing = new KitchenTimer
            {
                Id = id,
                OwnerUserId = userId,
                RecipeId = request.RecipeId,
                RecipeTitle = recipeTitle,
                StepNumber = request.StepNumber,
                Label = label,
                TotalDurationSeconds = request.TotalDurationSeconds,
                EndsAtUtc = request.EndsAtUtc,
                PausedRemainingSeconds = request.PausedRemainingSeconds,
                IsPaused = request.IsPaused,
                CompletedAtUtc = request.CompletedAtUtc,
                PushDispatchedAtUtc = request.CompletedAtUtc.HasValue ? now : null,
            };
            dbContext.KitchenTimers.Add(existing);
        }
        else
        {
            var previousEndsAt = existing.EndsAtUtc;
            existing.RecipeId = request.RecipeId;
            existing.RecipeTitle = recipeTitle;
            existing.StepNumber = request.StepNumber;
            existing.Label = label;
            existing.TotalDurationSeconds = request.TotalDurationSeconds;
            existing.EndsAtUtc = request.EndsAtUtc;
            existing.PausedRemainingSeconds = request.PausedRemainingSeconds;
            existing.IsPaused = request.IsPaused;
            existing.CompletedAtUtc = request.CompletedAtUtc;

            // If timer was restarted or bumped into the future, allow a fresh Web Push on completion.
            if (
                !request.CompletedAtUtc.HasValue
                && request.EndsAtUtc.HasValue
                && request.EndsAtUtc.Value > now
                && previousEndsAt != request.EndsAtUtc
            )
            {
                existing.PushDispatchedAtUtc = null;
            }
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        await BroadcastAsync(cancellationToken);
        return MapDto(existing);
    }

    public async Task<bool> DeleteTimerAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var timer = await dbContext.KitchenTimers.FirstOrDefaultAsync(
            t => t.Id == id,
            cancellationToken
        );
        if (timer is null)
        {
            return false;
        }

        dbContext.KitchenTimers.Remove(timer);
        await dbContext.SaveChangesAsync(cancellationToken);
        await BroadcastAsync(cancellationToken);
        return true;
    }

    public async Task<int> ClearCompletedAsync(CancellationToken cancellationToken = default)
    {
        var now = _timeProvider.GetUtcNow();
        var completed = await dbContext
            .KitchenTimers.Where(t =>
                t.CompletedAtUtc != null
                || (!t.IsPaused && t.EndsAtUtc != null && t.EndsAtUtc <= now)
            )
            .ToListAsync(cancellationToken);

        if (completed.Count == 0)
        {
            return 0;
        }

        dbContext.KitchenTimers.RemoveRange(completed);
        await dbContext.SaveChangesAsync(cancellationToken);
        await BroadcastAsync(cancellationToken);
        return completed.Count;
    }

    public async Task<int> ProcessDueTimerPushNotificationsAsync(
        CancellationToken cancellationToken = default
    )
    {
        var now = _timeProvider.GetUtcNow();
        var dueTimers = await dbContext
            .KitchenTimers.Where(t =>
                !t.IsPaused
                && t.PushDispatchedAtUtc == null
                && t.EndsAtUtc != null
                && t.EndsAtUtc <= now
            )
            .ToListAsync(cancellationToken);

        if (dueTimers.Count == 0)
        {
            return 0;
        }

        var hasSubscribers =
            pushNotificationService is not null
            && await dbContext.PushSubscriptions.AnyAsync(s => s.IsEnabled, cancellationToken);

        foreach (var timer in dueTimers)
        {
            timer.PushDispatchedAtUtc = now;
            timer.CompletedAtUtc ??= now;
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        await BroadcastAsync(cancellationToken);

        if (!hasSubscribers || pushNotificationService is null)
        {
            return dueTimers.Count;
        }

        foreach (var timer in dueTimers)
        {
            try
            {
                var url = timer.RecipeId.HasValue
                    ? $"/recipes/{timer.RecipeId.Value}/cook"
                    : "/recipes";
                var body = timer.StepNumber.HasValue
                    ? $"{timer.RecipeTitle} (Step {timer.StepNumber.Value}) timer finished"
                    : $"{timer.RecipeTitle} timer finished";

                await pushNotificationService.SendToAllSubscribedUsersAsync(
                    new PushNotificationMessage(
                        Title: $"Timer Done: {timer.Label}",
                        Body: body,
                        Url: url,
                        Tag: $"kitchen-timer-{timer.Id:N}",
                        Urgency: PushNotificationUrgency.High,
                        TtlSeconds: 300
                    ),
                    cancellationToken
                );
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger?.LogWarning(
                    ex,
                    "Failed to dispatch Web Push for completed kitchen timer {TimerId}.",
                    timer.Id
                );
            }
        }

        return dueTimers.Count;
    }

    private async Task BroadcastAsync(CancellationToken cancellationToken)
    {
        if (realtimeNotifier is null)
        {
            return;
        }

        try
        {
            var timers = await GetActiveTimersAsync(cancellationToken);
            await realtimeNotifier.NotifyTimersChangedAsync(
                new KitchenTimersChangedEventDto(timers, _timeProvider.GetUtcNow()),
                cancellationToken
            );
        }
        catch
        {
            // Non-blocking broadcast
        }
    }

    private static KitchenTimerDto MapDto(KitchenTimer t) =>
        new(
            t.Id,
            t.RecipeId,
            t.RecipeTitle,
            t.StepNumber,
            t.Label,
            t.TotalDurationSeconds,
            t.EndsAtUtc,
            t.PausedRemainingSeconds,
            t.IsPaused,
            t.CompletedAtUtc,
            t.CreatedAt,
            t.ModifiedAt
        );
}
