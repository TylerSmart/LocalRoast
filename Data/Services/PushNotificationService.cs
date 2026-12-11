using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using App.Core.Exceptions;
using App.Core.Push;
using App.Data.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace App.Data.Services;

public sealed class PushNotificationService(
    AppDbContext dbContext,
    IWebPushClient webPushClient,
    IOptions<WebPushOptions> options,
    IConfiguration configuration
) : IPushNotificationService
{
    private const string DefaultVapidSubject = "mailto:notifications@selfhosted.app";
    private static readonly SemaphoreSlim VapidProvisionLock = new(1, 1);

    private static readonly JsonSerializerOptions PayloadJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public async Task<PushConfigDto> GetConfigAsync(CancellationToken cancellationToken = default)
    {
        if (!options.Value.Enabled)
        {
            return new PushConfigDto(false, string.Empty);
        }

        var vapid = await EnsureVapidConfigurationAsync(cancellationToken);
        return new PushConfigDto(true, vapid.PublicKey);
    }

    public async Task<IReadOnlyList<PushSubscriptionDto>> GetUserSubscriptionsAsync(
        Guid userId,
        CancellationToken cancellationToken = default
    )
    {
        var items = await dbContext
            .PushSubscriptions.AsNoTracking()
            .Where(s => s.UserId == userId)
            .OrderByDescending(s => s.ModifiedAt)
            .ThenBy(s => s.DeviceName)
            .ToListAsync(cancellationToken);

        return items.Select(ToDto).ToList();
    }

    public async Task<PushSubscriptionDto> SubscribeAsync(
        Guid userId,
        RegisterPushSubscriptionRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        var (endpoint, p256dh, auth) = ValidateSubscriptionKeys(
            request.Endpoint,
            request.P256dh,
            request.Auth
        );
        var endpointHash = ComputeSha256Hex(endpoint);
        var deviceName = NormalizeDeviceName(request.DeviceName);
        var userAgent = TrimOrNull(request.UserAgent, 512);

        var existing = await dbContext.PushSubscriptions.FirstOrDefaultAsync(
            s => s.EndpointHash == endpointHash,
            cancellationToken
        );

        if (existing is not null)
        {
            existing.UserId = userId;
            existing.Endpoint = endpoint;
            existing.P256dh = p256dh;
            existing.Auth = auth;
            existing.DeviceName = deviceName;
            existing.UserAgent = userAgent;
            existing.IsEnabled = true;

            await dbContext.SaveChangesAsync(cancellationToken);
            return ToDto(existing);
        }

        var entity = new PushSubscription
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Endpoint = endpoint,
            EndpointHash = endpointHash,
            P256dh = p256dh,
            Auth = auth,
            DeviceName = deviceName,
            UserAgent = userAgent,
            IsEnabled = true,
        };

        dbContext.PushSubscriptions.Add(entity);
        await dbContext.SaveChangesAsync(cancellationToken);
        return ToDto(entity);
    }

    public async Task<PushSubscriptionDto?> UpdateSubscriptionAsync(
        Guid userId,
        Guid subscriptionId,
        UpdatePushSubscriptionRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        var entity = await dbContext.PushSubscriptions.FirstOrDefaultAsync(
            s => s.Id == subscriptionId,
            cancellationToken
        );

        if (entity is null)
        {
            return null;
        }

        if (entity.UserId != userId)
        {
            throw new ForbiddenException(
                "You do not have permission to modify this push subscription."
            );
        }

        if (string.IsNullOrWhiteSpace(request.DeviceName))
        {
            throw new DomainValidationException(
                "Device name cannot be empty.",
                "Invalid push subscription"
            );
        }

        entity.DeviceName = NormalizeDeviceName(request.DeviceName);
        entity.IsEnabled = request.IsEnabled;

        await dbContext.SaveChangesAsync(cancellationToken);
        return ToDto(entity);
    }

    public async Task<bool> UnsubscribeByEndpointAsync(
        Guid userId,
        string endpoint,
        CancellationToken cancellationToken = default
    )
    {
        if (string.IsNullOrWhiteSpace(endpoint))
        {
            return false;
        }

        var endpointHash = ComputeSha256Hex(endpoint.Trim());
        var entity = await dbContext.PushSubscriptions.FirstOrDefaultAsync(
            s => s.EndpointHash == endpointHash && s.UserId == userId,
            cancellationToken
        );

        if (entity is null)
        {
            return false;
        }

        dbContext.PushSubscriptions.Remove(entity);
        await dbContext.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<bool> DeleteSubscriptionAsync(
        Guid userId,
        Guid subscriptionId,
        CancellationToken cancellationToken = default
    )
    {
        var entity = await dbContext.PushSubscriptions.FirstOrDefaultAsync(
            s => s.Id == subscriptionId,
            cancellationToken
        );

        if (entity is null)
        {
            return false;
        }

        if (entity.UserId != userId)
        {
            throw new ForbiddenException(
                "You do not have permission to delete this push subscription."
            );
        }

        dbContext.PushSubscriptions.Remove(entity);
        await dbContext.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<PushDispatchResultDto> SendTestToUserAsync(
        Guid userId,
        Guid? subscriptionId = null,
        CancellationToken cancellationToken = default
    )
    {
        if (!options.Value.Enabled)
        {
            return new PushDispatchResultDto(0, 0, 0, 0, []);
        }

        List<PushSubscription> targets;
        if (subscriptionId.HasValue)
        {
            var single =
                await dbContext.PushSubscriptions.FirstOrDefaultAsync(
                    s => s.Id == subscriptionId.Value,
                    cancellationToken
                )
                ?? throw new NotFoundException(
                    $"Push subscription '{subscriptionId.Value}' was not found."
                );

            if (single.UserId != userId)
            {
                throw new ForbiddenException(
                    "You do not have permission to test this push subscription."
                );
            }

            targets = [single];
        }
        else
        {
            targets = await dbContext
                .PushSubscriptions.Where(s => s.UserId == userId && s.IsEnabled)
                .ToListAsync(cancellationToken);
        }

        var appName = configuration["App:Name"];
        var displayName = string.IsNullOrWhiteSpace(appName) ? "App" : appName.Trim();

        var message = new PushNotificationMessage(
            Title: $"{displayName} — Test Notification",
            Body: "Push notifications are active on this device.",
            Url: "/",
            Tag: "push-test",
            Urgency: PushNotificationUrgency.Normal
        );

        return await DispatchToTargetsAsync(targets, message, cancellationToken);
    }

    public async Task<PushDispatchResultDto> SendToUserAsync(
        Guid userId,
        PushNotificationMessage message,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(message);
        if (!options.Value.Enabled)
        {
            return new PushDispatchResultDto(0, 0, 0, 0, []);
        }

        var targets = await dbContext
            .PushSubscriptions.Where(s => s.UserId == userId && s.IsEnabled)
            .ToListAsync(cancellationToken);

        return await DispatchToTargetsAsync(targets, message, cancellationToken);
    }

    public async Task<PushDispatchResultDto> SendToUsersAsync(
        IEnumerable<Guid> userIds,
        PushNotificationMessage message,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(userIds);
        ArgumentNullException.ThrowIfNull(message);

        if (!options.Value.Enabled)
        {
            return new PushDispatchResultDto(0, 0, 0, 0, []);
        }

        var distinctIds = userIds.Distinct().ToList();
        if (distinctIds.Count == 0)
        {
            return new PushDispatchResultDto(0, 0, 0, 0, []);
        }

        var targets = await dbContext
            .PushSubscriptions.Where(s => s.IsEnabled && distinctIds.Contains(s.UserId))
            .ToListAsync(cancellationToken);

        return await DispatchToTargetsAsync(targets, message, cancellationToken);
    }

    public async Task<PushDispatchResultDto> SendToAllSubscribedUsersAsync(
        PushNotificationMessage message,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(message);

        if (!options.Value.Enabled)
        {
            return new PushDispatchResultDto(0, 0, 0, 0, []);
        }

        var targets = await dbContext
            .PushSubscriptions.Where(s => s.IsEnabled)
            .ToListAsync(cancellationToken);

        return await DispatchToTargetsAsync(targets, message, cancellationToken);
    }

    internal static string BuildAngularSwPushPayload(PushNotificationMessage message)
    {
        var title = Truncate(
            string.IsNullOrWhiteSpace(message.Title) ? "Notification" : message.Title.Trim(),
            200
        )!;
        var body = Truncate(message.Body?.Trim() ?? string.Empty, 1000)!;
        var targetUrl = NormalizeRelativeUrl(message.Url);
        var icon = string.IsNullOrWhiteSpace(message.Icon)
            ? "/icons/icon-192.png"
            : message.Icon.Trim();
        var badge = string.IsNullOrWhiteSpace(message.Badge)
            ? "/icons/icon-monochrome-192.png"
            : message.Badge.Trim();

        var payload = new
        {
            notification = new
            {
                title,
                body,
                icon,
                badge,
                tag = TrimOrNull(message.Tag, 100),
                data = new
                {
                    url = targetUrl,
                    extra = message.Data is { Count: > 0 } ? message.Data : null,
                    onActionClick = new Dictionary<string, object>
                    {
                        ["default"] = new
                        {
                            operation = "navigateLastFocusedOrOpen",
                            url = targetUrl,
                        },
                    },
                },
            },
        };

        return JsonSerializer.Serialize(payload, PayloadJsonOptions);
    }

    private async Task<PushDispatchResultDto> DispatchToTargetsAsync(
        List<PushSubscription> targets,
        PushNotificationMessage message,
        CancellationToken cancellationToken
    )
    {
        if (targets.Count == 0)
        {
            return new PushDispatchResultDto(0, 0, 0, 0, []);
        }

        var vapid = await EnsureVapidConfigurationAsync(cancellationToken);
        var payloadJson = BuildAngularSwPushPayload(message);
        var topic = SanitizeTopic(message.Topic);
        var attempts = new List<PushDeliveryAttemptDto>(targets.Count);

        var successCount = 0;
        var failureCount = 0;
        var expiredRemovedCount = 0;
        var now = DateTimeOffset.UtcNow;

        foreach (var sub in targets)
        {
            var sendRequest = new WebPushSendRequest(
                sub.Endpoint,
                sub.P256dh,
                sub.Auth,
                payloadJson,
                vapid.PublicKey,
                vapid.PrivateKey,
                vapid.Subject,
                message.Urgency,
                message.TtlSeconds,
                topic
            );

            var outcome = await webPushClient.SendAsync(sendRequest, cancellationToken);
            attempts.Add(
                new PushDeliveryAttemptDto(
                    sub.Id,
                    sub.DeviceName,
                    outcome.Success,
                    outcome.IsSubscriptionExpired,
                    outcome.ResponseSummary
                )
            );

            if (outcome.Success)
            {
                successCount++;
                sub.LastDeliveredAt = now;
                sub.LastDeliveryStatus = Truncate(outcome.ResponseSummary, 500);
            }
            else if (outcome.IsSubscriptionExpired)
            {
                failureCount++;
                expiredRemovedCount++;
                dbContext.PushSubscriptions.Remove(sub);
            }
            else
            {
                failureCount++;
                sub.LastDeliveredAt = now;
                sub.LastDeliveryStatus = Truncate(outcome.ResponseSummary, 500);
            }
        }

        await dbContext.SaveChangesAsync(cancellationToken);

        return new PushDispatchResultDto(
            targets.Count,
            successCount,
            failureCount,
            expiredRemovedCount,
            attempts
        );
    }

    private async Task<(
        string PublicKey,
        string PrivateKey,
        string Subject
    )> EnsureVapidConfigurationAsync(CancellationToken cancellationToken)
    {
        var opts = options.Value;
        var configuredSubject = ResolveEffectiveSubject(null, opts.Subject);

        if (
            !string.IsNullOrWhiteSpace(opts.PublicKey)
            && !string.IsNullOrWhiteSpace(opts.PrivateKey)
        )
        {
            return (opts.PublicKey.Trim(), opts.PrivateKey.Trim(), configuredSubject);
        }

        var existingNoTrack = await dbContext
            .PushVapidConfigurations.AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == 1, cancellationToken);
        if (existingNoTrack is not null)
        {
            return (
                existingNoTrack.PublicKey,
                existingNoTrack.PrivateKey,
                ResolveEffectiveSubject(existingNoTrack.Subject, opts.Subject)
            );
        }

        await VapidProvisionLock.WaitAsync(cancellationToken);
        try
        {
            var existing = await dbContext.PushVapidConfigurations.FirstOrDefaultAsync(
                c => c.Id == 1,
                cancellationToken
            );
            if (existing is not null)
            {
                return (
                    existing.PublicKey,
                    existing.PrivateKey,
                    ResolveEffectiveSubject(existing.Subject, opts.Subject)
                );
            }

            var (publicKey, privateKey) = webPushClient.GenerateVapidKeyPair();
            var created = new PushVapidConfiguration
            {
                Id = 1,
                PublicKey = publicKey,
                PrivateKey = privateKey,
                Subject = configuredSubject,
            };

            dbContext.PushVapidConfigurations.Add(created);
            try
            {
                await dbContext.SaveChangesAsync(cancellationToken);
                return (created.PublicKey, created.PrivateKey, created.Subject);
            }
            catch (DbUpdateException)
            {
                dbContext.Entry(created).State = EntityState.Detached;
                var concurrent = await dbContext
                    .PushVapidConfigurations.AsNoTracking()
                    .FirstAsync(c => c.Id == 1, cancellationToken);
                return (
                    concurrent.PublicKey,
                    concurrent.PrivateKey,
                    ResolveEffectiveSubject(concurrent.Subject, opts.Subject)
                );
            }
        }
        finally
        {
            VapidProvisionLock.Release();
        }
    }

    private static string ResolveEffectiveSubject(
        string? storedSubject,
        string? configuredOptionSubject
    )
    {
        var configured = configuredOptionSubject?.Trim();
        if (
            !string.IsNullOrWhiteSpace(configured)
            && !string.Equals(configured, DefaultVapidSubject, StringComparison.OrdinalIgnoreCase)
        )
        {
            return configured;
        }

        return string.IsNullOrWhiteSpace(storedSubject)
            ? DefaultVapidSubject
            : storedSubject.Trim();
    }

    private static (string Endpoint, string P256dh, string Auth) ValidateSubscriptionKeys(
        string endpoint,
        string p256dh,
        string auth
    )
    {
        var trimmedEndpoint = endpoint?.Trim() ?? string.Empty;
        if (
            string.IsNullOrWhiteSpace(trimmedEndpoint)
            || !Uri.TryCreate(trimmedEndpoint, UriKind.Absolute, out var uri)
            || (
                !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
                && !IsSimulatedEndpoint(uri)
            )
        )
        {
            throw new DomainValidationException(
                "Push subscription endpoint must be a valid https:// URL.",
                "Invalid push subscription"
            );
        }

        var trimmedP256dh = p256dh?.Trim() ?? string.Empty;
        if (
            !TryBase64UrlDecode(trimmedP256dh, out var p256Bytes)
            || p256Bytes.Length != 65
            || p256Bytes[0] != 0x04
        )
        {
            throw new DomainValidationException(
                "Invalid Web Push p256dh public key (expected uncompressed 65-byte P-256 key).",
                "Invalid push subscription"
            );
        }

        var trimmedAuth = auth?.Trim() ?? string.Empty;
        if (!TryBase64UrlDecode(trimmedAuth, out var authBytes) || authBytes.Length != 16)
        {
            throw new DomainValidationException(
                "Invalid Web Push auth secret (expected 16-byte key).",
                "Invalid push subscription"
            );
        }

        return (trimmedEndpoint, trimmedP256dh, trimmedAuth);
    }

    private static bool TryBase64UrlDecode(string value, out byte[] bytes)
    {
        bytes = [];
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var normalized = value.Replace('-', '+').Replace('_', '/');
        var remainder = normalized.Length % 4;
        if (remainder == 1)
        {
            return false;
        }

        if (remainder > 0)
        {
            normalized = normalized.PadRight(normalized.Length + (4 - remainder), '=');
        }

        try
        {
            bytes = Convert.FromBase64String(normalized);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private static bool IsSimulatedEndpoint(Uri uri)
    {
        if (string.Equals(uri.Scheme, "mock", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var host = uri.Host;
        return string.Equals(host, "mock.local", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".mock.local", StringComparison.OrdinalIgnoreCase)
            || string.Equals(host, "example.com", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".example.com", StringComparison.OrdinalIgnoreCase)
            || string.Equals(host, "example", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".example", StringComparison.OrdinalIgnoreCase)
            || string.Equals(host, "invalid", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".invalid", StringComparison.OrdinalIgnoreCase);
    }

    private static PushSubscriptionDto ToDto(PushSubscription entity)
    {
        var endpointHost = Uri.TryCreate(entity.Endpoint, UriKind.Absolute, out var uri)
            ? uri.Host
            : "unknown";

        return new PushSubscriptionDto(
            entity.Id,
            entity.DeviceName,
            endpointHost,
            entity.EndpointHash,
            entity.IsEnabled,
            entity.LastDeliveredAt,
            entity.LastDeliveryStatus,
            entity.CreatedAt,
            entity.ModifiedAt
        );
    }

    private static string NormalizeDeviceName(string? deviceName)
    {
        var trimmed = deviceName?.Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            return "This Device";
        }

        return trimmed.Length <= 150 ? trimmed : trimmed[..150];
    }

    private static string NormalizeRelativeUrl(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return "/";
        }

        var trimmed = url.Trim();
        return trimmed.StartsWith('/') ? trimmed : "/";
    }

    private static string? SanitizeTopic(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag))
        {
            return null;
        }

        var sb = new StringBuilder(Math.Min(tag.Length, 32));
        foreach (var ch in tag.Trim())
        {
            if (char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_')
            {
                sb.Append(ch);
                if (sb.Length == 32)
                {
                    break;
                }
            }
        }

        return sb.Length > 0 ? sb.ToString() : null;
    }

    private static string ComputeSha256Hex(string input)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexStringLower(bytes);
    }

    private static string? TrimOrNull(string? val, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(val))
        {
            return null;
        }

        var trimmed = val.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }

    private static string? Truncate(string? value, int maxLength)
    {
        if (string.IsNullOrEmpty(value))
        {
            return value;
        }

        return value.Length <= maxLength ? value : value[..maxLength];
    }
}
