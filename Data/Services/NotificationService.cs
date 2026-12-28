using App.Core.Exceptions;
using App.Core.Notifications;
using App.Core.Push;
using App.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace App.Data.Services;

public sealed class NotificationService(
    AppDbContext dbContext,
    IPushNotificationService pushNotificationService,
    ILogger<NotificationService> logger
) : INotificationService
{
    public async Task<NotificationFeedDto> GetFeedAsync(
        Guid userId,
        bool unreadOnly = false,
        int limit = 40,
        CancellationToken cancellationToken = default
    )
    {
        var boundedLimit = Math.Clamp(limit, 1, 100);
        var unreadCount = await dbContext
            .UserNotifications.AsNoTracking()
            .CountAsync(n => n.UserId == userId && !n.IsRead, cancellationToken);

        var items = await dbContext
            .UserNotifications.AsNoTracking()
            .Where(n => n.UserId == userId && (!unreadOnly || !n.IsRead))
            .OrderByDescending(n => n.CreatedAt)
            .Take(boundedLimit)
            .Select(n => new UserNotificationDto(
                n.Id,
                n.Type,
                n.Title,
                n.Body,
                n.ActionUrl,
                n.IsRead,
                n.ReadAt,
                n.CreatedAt
            ))
            .ToListAsync(cancellationToken);

        return new NotificationFeedDto(unreadCount, items);
    }

    public Task<int> GetUnreadCountAsync(
        Guid userId,
        CancellationToken cancellationToken = default
    ) =>
        dbContext
            .UserNotifications.AsNoTracking()
            .CountAsync(n => n.UserId == userId && !n.IsRead, cancellationToken);

    public async Task MarkReadAsync(
        Guid userId,
        Guid notificationId,
        CancellationToken cancellationToken = default
    )
    {
        var notification =
            await dbContext.UserNotifications.FirstOrDefaultAsync(
                n => n.Id == notificationId && n.UserId == userId,
                cancellationToken
            ) ?? throw new NotFoundException($"Notification '{notificationId}' was not found.");

        if (!notification.IsRead)
        {
            notification.IsRead = true;
            notification.ReadAt = DateTimeOffset.UtcNow;
            await dbContext.SaveChangesAsync(cancellationToken);
        }
    }

    public async Task MarkAllReadAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var unread = await dbContext
            .UserNotifications.Where(n => n.UserId == userId && !n.IsRead)
            .ToListAsync(cancellationToken);

        if (unread.Count == 0)
        {
            return;
        }

        var now = DateTimeOffset.UtcNow;
        foreach (var item in unread)
        {
            item.IsRead = true;
            item.ReadAt = now;
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task<UserNotificationPreferenceDto> GetPreferencesAsync(
        Guid userId,
        CancellationToken cancellationToken = default
    )
    {
        var prefs = await dbContext
            .UserNotificationPreferences.AsNoTracking()
            .FirstOrDefaultAsync(p => p.UserId == userId, cancellationToken);

        return prefs is null
            ? new UserNotificationPreferenceDto(
                NotifyOnGeneral: true,
                NotifyOnRecipeImported: true,
                NotifyOnRecipeReviewNeeded: true,
                NotifyOnRecipeImportFailed: true,
                NotifyOnSystem: true,
                EnableWebPush: true,
                QuietHoursStartUtc: null,
                QuietHoursEndUtc: null,
                TimeZoneId: null
            )
            : MapPreferences(prefs);
    }

    public async Task<UserNotificationPreferenceDto> UpdatePreferencesAsync(
        Guid userId,
        UpdateNotificationPreferencesRequest request,
        CancellationToken cancellationToken = default
    )
    {
        if (request.QuietHoursStartUtc.HasValue != request.QuietHoursEndUtc.HasValue)
        {
            throw new DomainValidationException(
                "Both quiet hours start and end UTC hours must be set together.",
                "Invalid quiet hours"
            );
        }

        string? normalizedTimeZoneId = null;
        if (!string.IsNullOrWhiteSpace(request.TimeZoneId))
        {
            var tzCandidate = request.TimeZoneId.Trim();
            if (!TimeZoneInfo.TryFindSystemTimeZoneById(tzCandidate, out _))
            {
                throw new DomainValidationException(
                    $"Time zone '{tzCandidate}' is not recognized.",
                    "Invalid time zone"
                );
            }

            normalizedTimeZoneId = tzCandidate;
        }

        var userExists = await dbContext
            .Users.AsNoTracking()
            .AnyAsync(u => u.Id == userId, cancellationToken);
        if (!userExists)
        {
            throw new NotFoundException($"User '{userId}' was not found.");
        }

        var prefs = await dbContext.UserNotificationPreferences.FirstOrDefaultAsync(
            p => p.UserId == userId,
            cancellationToken
        );
        if (prefs is null)
        {
            prefs = new UserNotificationPreference { Id = Guid.NewGuid(), UserId = userId };
            dbContext.UserNotificationPreferences.Add(prefs);
        }

        prefs.NotifyOnGeneral = request.NotifyOnGeneral;
        prefs.NotifyOnRecipeImported = request.NotifyOnRecipeImported;
        prefs.NotifyOnRecipeReviewNeeded = request.NotifyOnRecipeReviewNeeded;
        prefs.NotifyOnRecipeImportFailed = request.NotifyOnRecipeImportFailed;
        prefs.NotifyOnSystem = request.NotifyOnSystem;
        prefs.EnableWebPush = request.EnableWebPush;
        prefs.NotifyOnPrepReminder = request.NotifyOnPrepReminder;
        prefs.PrepReminderLocalHour = request.PrepReminderLocalHour ?? 18;
        prefs.QuietHoursStartUtc = request.QuietHoursStartUtc;
        prefs.QuietHoursEndUtc = request.QuietHoursEndUtc;
        prefs.TimeZoneId = normalizedTimeZoneId;

        await dbContext.SaveChangesAsync(cancellationToken);
        return MapPreferences(prefs);
    }

    public async Task<bool> SyncTimeZoneIfUnsetAsync(
        Guid userId,
        string timeZoneId,
        CancellationToken cancellationToken = default
    )
    {
        if (string.IsNullOrWhiteSpace(timeZoneId))
        {
            return false;
        }

        var candidate = timeZoneId.Trim();
        if (!TimeZoneInfo.TryFindSystemTimeZoneById(candidate, out _))
        {
            return false;
        }

        var userExists = await dbContext
            .Users.AsNoTracking()
            .AnyAsync(u => u.Id == userId, cancellationToken);
        if (!userExists)
        {
            return false;
        }

        var prefs = await dbContext.UserNotificationPreferences.FirstOrDefaultAsync(
            p => p.UserId == userId,
            cancellationToken
        );
        if (prefs is null)
        {
            prefs = new UserNotificationPreference
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                TimeZoneId = candidate,
            };
            dbContext.UserNotificationPreferences.Add(prefs);
            await dbContext.SaveChangesAsync(cancellationToken);
            return true;
        }

        if (!string.IsNullOrWhiteSpace(prefs.TimeZoneId))
        {
            return false;
        }

        prefs.TimeZoneId = candidate;
        await dbContext.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<bool> NotifyAsync(
        CreateNotificationInput input,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(input);
        var created = await NotifyUsersCoreAsync(
            [input.UserId],
            new BroadcastNotificationInput(
                input.Type,
                input.Title,
                input.Body,
                input.ActionUrl,
                input.DeduplicationKey,
                input.BridgeToWebPush,
                input.PushTag,
                input.Urgency
            ),
            allowAllBroadcast: false,
            cancellationToken
        );
        return created > 0;
    }

    public Task<int> NotifyUsersAsync(
        IEnumerable<Guid> userIds,
        BroadcastNotificationInput input,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(userIds);
        ArgumentNullException.ThrowIfNull(input);

        var distinctIds = userIds.Where(id => id != Guid.Empty).Distinct().ToList();
        if (distinctIds.Count == 0)
        {
            return Task.FromResult(0);
        }

        return NotifyUsersCoreAsync(
            distinctIds,
            input,
            allowAllBroadcast: false,
            cancellationToken
        );
    }

    public async Task<int> NotifyAllUsersAsync(
        BroadcastNotificationInput input,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(input);

        var userIds = await dbContext
            .Users.AsNoTracking()
            .Select(u => u.Id)
            .ToListAsync(cancellationToken);

        if (userIds.Count == 0)
        {
            return 0;
        }

        return await NotifyUsersCoreAsync(
            userIds,
            input,
            allowAllBroadcast: true,
            cancellationToken
        );
    }

    private async Task<int> NotifyUsersCoreAsync(
        IReadOnlyList<Guid> distinctIds,
        BroadcastNotificationInput input,
        bool allowAllBroadcast,
        CancellationToken cancellationToken
    )
    {
        var existingUserIds = await dbContext
            .Users.AsNoTracking()
            .Where(u => distinctIds.Contains(u.Id))
            .Select(u => u.Id)
            .ToListAsync(cancellationToken);
        if (existingUserIds.Count == 0)
        {
            return 0;
        }

        var prefsByUser = await dbContext
            .UserNotificationPreferences.AsNoTracking()
            .Where(p => existingUserIds.Contains(p.UserId))
            .ToDictionaryAsync(p => p.UserId, cancellationToken);

        var dedupKey = string.IsNullOrWhiteSpace(input.DeduplicationKey)
            ? null
            : Truncate(input.DeduplicationKey.Trim(), 200);

        HashSet<Guid> alreadyNotifiedUserIds = [];
        if (dedupKey is not null)
        {
            var existingDedupIds = await dbContext
                .UserNotifications.AsNoTracking()
                .Where(n => existingUserIds.Contains(n.UserId) && n.DeduplicationKey == dedupKey)
                .Select(n => n.UserId)
                .ToListAsync(cancellationToken);
            alreadyNotifiedUserIds = [.. existingDedupIds];
        }

        var now = DateTimeOffset.UtcNow;
        var title = Truncate(input.Title.Trim(), 200);
        var body = Truncate(input.Body.Trim(), 1000);
        var actionUrl = string.IsNullOrWhiteSpace(input.ActionUrl)
            ? null
            : Truncate(input.ActionUrl.Trim(), 500);

        var createdEntities = new List<UserNotification>();
        var eligiblePushUserIds = new List<Guid>();

        foreach (var userId in existingUserIds)
        {
            prefsByUser.TryGetValue(userId, out var prefs);
            if (!IsTypeEnabled(prefs, input.Type) || alreadyNotifiedUserIds.Contains(userId))
            {
                continue;
            }

            createdEntities.Add(
                new UserNotification
                {
                    Id = Guid.NewGuid(),
                    UserId = userId,
                    Type = input.Type,
                    Title = title,
                    Body = body,
                    ActionUrl = actionUrl,
                    DeduplicationKey = dedupKey,
                    IsRead = false,
                }
            );

            if (
                input.BridgeToWebPush
                && (prefs?.EnableWebPush ?? true)
                && !IsWithinQuietHours(prefs, now)
            )
            {
                eligiblePushUserIds.Add(userId);
            }
        }

        if (createdEntities.Count > 0)
        {
            dbContext.UserNotifications.AddRange(createdEntities);
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        if (eligiblePushUserIds.Count > 0)
        {
            var pushMessage = new PushNotificationMessage(
                title,
                body,
                Url: actionUrl,
                Tag: input.PushTag ?? dedupKey ?? $"localroast-{input.Type}",
                Urgency: input.Urgency
            );

            try
            {
                if (allowAllBroadcast && eligiblePushUserIds.Count == existingUserIds.Count)
                {
                    await pushNotificationService.SendToAllSubscribedUsersAsync(
                        pushMessage,
                        cancellationToken
                    );
                }
                else
                {
                    await pushNotificationService.SendToUsersAsync(
                        eligiblePushUserIds,
                        pushMessage,
                        cancellationToken
                    );
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(
                    ex,
                    "Failed to bridge notification type {NotificationType} to Web Push.",
                    input.Type
                );
            }
        }

        return createdEntities.Count;
    }

    private static bool IsTypeEnabled(UserNotificationPreference? prefs, NotificationType type)
    {
        if (prefs is null)
        {
            return type != NotificationType.PrepReminder;
        }

        return type switch
        {
            NotificationType.General => prefs.NotifyOnGeneral,
            NotificationType.RecipeImported => prefs.NotifyOnRecipeImported,
            NotificationType.RecipeReviewNeeded => prefs.NotifyOnRecipeReviewNeeded,
            NotificationType.RecipeImportFailed => prefs.NotifyOnRecipeImportFailed,
            NotificationType.System => prefs.NotifyOnSystem,
            NotificationType.PrepReminder => prefs.NotifyOnPrepReminder,
            _ => true,
        };
    }

    internal static bool IsWithinQuietHours(
        UserNotificationPreference? prefs,
        DateTimeOffset utcNow
    )
    {
        if (prefs?.QuietHoursStartUtc is not int start || prefs.QuietHoursEndUtc is not int end)
        {
            return false;
        }

        var hour = utcNow.UtcDateTime.Hour;
        if (start < end)
        {
            return hour >= start && hour < end;
        }

        if (start > end)
        {
            return hour >= start || hour < end;
        }

        return false;
    }

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];

    private static UserNotificationPreferenceDto MapPreferences(UserNotificationPreference p) =>
        new(
            p.NotifyOnGeneral,
            p.NotifyOnRecipeImported,
            p.NotifyOnRecipeReviewNeeded,
            p.NotifyOnRecipeImportFailed,
            p.NotifyOnSystem,
            p.EnableWebPush,
            p.QuietHoursStartUtc,
            p.QuietHoursEndUtc,
            p.TimeZoneId,
            p.NotifyOnPrepReminder,
            p.PrepReminderLocalHour
        );
}
