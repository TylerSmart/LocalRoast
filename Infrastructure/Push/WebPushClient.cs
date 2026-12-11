using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using App.Core.Push;
using Microsoft.Extensions.Logging;

namespace App.Infrastructure.Push;

public sealed partial class WebPushClient(
    HttpClient httpClient,
    ILogger<WebPushClient>? logger = null
) : IWebPushClient
{
    private static readonly HttpRequestOptionsKey<bool> LenserSuppressTraceParentOption = new(
        "Lenser.SuppressTraceParent"
    );

    public (string PublicKey, string PrivateKey) GenerateVapidKeyPair() =>
        WebPushCrypto.GenerateVapidKeyPair();

    public async Task<WebPushSendOutcome> SendAsync(
        WebPushSendRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(request);

        if (
            string.IsNullOrWhiteSpace(request.Endpoint)
            || !Uri.TryCreate(request.Endpoint.Trim(), UriKind.Absolute, out var uri)
        )
        {
            return new WebPushSendOutcome(false, false, 0, "Invalid or missing push endpoint URL.");
        }

        if (IsSimulatedEndpoint(uri))
        {
            if (
                uri.Host.Contains("expired", StringComparison.OrdinalIgnoreCase)
                || uri.AbsolutePath.Contains("/expired", StringComparison.OrdinalIgnoreCase)
                || uri.AbsolutePath.Contains("/410", StringComparison.OrdinalIgnoreCase)
            )
            {
                return new WebPushSendOutcome(
                    false,
                    true,
                    410,
                    $"Simulated 410 Gone (WebPush -> {uri.Host})"
                );
            }

            if (
                uri.Host.Contains("fail", StringComparison.OrdinalIgnoreCase)
                || uri.AbsolutePath.Contains("/fail", StringComparison.OrdinalIgnoreCase)
                || uri.AbsolutePath.Contains("/500", StringComparison.OrdinalIgnoreCase)
            )
            {
                return new WebPushSendOutcome(
                    false,
                    false,
                    500,
                    $"Simulated 500 Error (WebPush -> {uri.Host})"
                );
            }

            return new WebPushSendOutcome(
                true,
                false,
                201,
                $"Simulated 201 Created (WebPush -> {uri.Host})"
            );
        }

        if (await ValidatePushTargetAsync(uri, cancellationToken) is { } ssrfError)
        {
            return new WebPushSendOutcome(false, false, 0, ssrfError);
        }

        byte[] encryptedBody;
        string vapidHeader;
        try
        {
            var payloadBytes = Encoding.UTF8.GetBytes(request.PayloadJson ?? "{}");
            encryptedBody = WebPushCrypto.EncryptPayload(
                payloadBytes,
                request.P256dh,
                request.Auth
            );
            vapidHeader = WebPushCrypto.CreateVapidAuthorizationHeader(
                uri,
                request.VapidPublicKey,
                request.VapidPrivateKey,
                request.VapidSubject
            );
        }
        catch (Exception ex)
        {
            return new WebPushSendOutcome(
                false,
                false,
                0,
                $"Failed to encrypt or sign Web Push payload: {ex.Message}"
            );
        }

        using var httpRequest = new HttpRequestMessage(HttpMethod.Post, uri)
        {
            Version = HttpVersion.Version20,
            VersionPolicy = HttpVersionPolicy.RequestVersionOrLower,
            Content = new ByteArrayContent(encryptedBody),
        };
        httpRequest.Content.Headers.ContentType = new MediaTypeHeaderValue(
            "application/octet-stream"
        );
        httpRequest.Content.Headers.ContentEncoding.Add("aes128gcm");

        var ttl = Math.Clamp(request.TtlSeconds, 0, 2419200);
        httpRequest.Headers.TryAddWithoutValidation("TTL", ttl.ToString());
        httpRequest.Headers.TryAddWithoutValidation("Urgency", FormatUrgency(request.Urgency, uri));
        httpRequest.Headers.TryAddWithoutValidation("Authorization", vapidHeader);

        if (NormalizeTopicHeader(request.Topic, uri) is { } normalizedTopic)
        {
            httpRequest.Headers.TryAddWithoutValidation("Topic", normalizedTopic);
        }

        httpRequest.Options.Set(LenserSuppressTraceParentOption, true);

        try
        {
            using var response = await httpClient.SendAsync(httpRequest, cancellationToken);
            var statusCode = (int)response.StatusCode;
            if (response.IsSuccessStatusCode)
            {
                return new WebPushSendOutcome(
                    true,
                    false,
                    statusCode,
                    $"HTTP {statusCode} {response.ReasonPhrase}".Trim()
                );
            }

            var detail = await ReadGatewayErrorDetailAsync(response, cancellationToken);
            if (response.StatusCode is HttpStatusCode.Gone or HttpStatusCode.NotFound)
            {
                logger?.LogInformation(
                    "Web Push subscription on {EndpointHost} expired with HTTP {StatusCode}: {ResponseDetail}",
                    uri.DnsSafeHost,
                    statusCode,
                    detail ?? "Subscription expired"
                );
                var expiredSummary = string.IsNullOrWhiteSpace(detail)
                    ? $"HTTP {statusCode} Subscription Expired"
                    : $"HTTP {statusCode} Subscription Expired ({detail})";
                return new WebPushSendOutcome(false, true, statusCode, expiredSummary);
            }

            var reasonPhrase = string.IsNullOrWhiteSpace(response.ReasonPhrase)
                ? "Error"
                : response.ReasonPhrase;
            logger?.LogWarning(
                "Web Push delivery to {EndpointHost} failed with HTTP {StatusCode} ({ReasonPhrase}): {ResponseDetail}",
                uri.DnsSafeHost,
                statusCode,
                reasonPhrase,
                detail ?? "(empty response body)"
            );
            var failureSummary = string.IsNullOrWhiteSpace(detail)
                ? $"HTTP {statusCode} {reasonPhrase}"
                : $"HTTP {statusCode} {reasonPhrase}: {detail}";
            return new WebPushSendOutcome(false, false, statusCode, failureSummary);
        }
        catch (Exception ex)
        {
            logger?.LogWarning(
                ex,
                "Web Push delivery to {EndpointHost} threw {ExceptionType}: {ErrorMessage}",
                uri.DnsSafeHost,
                ex.GetType().Name,
                ex.Message
            );
            return new WebPushSendOutcome(false, false, 0, $"Delivery failed: {ex.Message}");
        }
    }

    internal static bool IsSimulatedEndpoint(Uri uri)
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

    private static string FormatUrgency(PushNotificationUrgency urgency, Uri endpointUri)
    {
        if (
            urgency == PushNotificationUrgency.VeryLow
            && endpointUri.DnsSafeHost.EndsWith(
                "googleapis.com",
                StringComparison.OrdinalIgnoreCase
            )
        )
        {
            // FCM rejects RFC 8030 "very-low" with HTTP 400 and only accepts high/normal/low.
            return "low";
        }

        return urgency switch
        {
            PushNotificationUrgency.VeryLow => "very-low",
            PushNotificationUrgency.Low => "low",
            PushNotificationUrgency.High => "high",
            _ => "normal",
        };
    }

    private static string? NormalizeTopicHeader(string? topic, Uri endpointUri)
    {
        if (string.IsNullOrWhiteSpace(topic))
        {
            return null;
        }

        var trimmed = topic.Trim();
        var isApple =
            string.Equals(
                endpointUri.DnsSafeHost,
                "web.push.apple.com",
                StringComparison.OrdinalIgnoreCase
            )
            || endpointUri.DnsSafeHost.EndsWith(
                ".push.apple.com",
                StringComparison.OrdinalIgnoreCase
            );

        if (isApple)
        {
            if (ValidTopicRegex().IsMatch(trimmed) && trimmed.Length % 4 == 0)
            {
                return trimmed;
            }

            // Apple APNs strictly validates Base64Url boundaries on Topic; hash non-4x topics to 32 Base64Url chars.
            var digest = SHA256.HashData(Encoding.UTF8.GetBytes(trimmed));
            return WebPushCrypto.Base64UrlEncode(digest.AsSpan(0, 24));
        }

        return ValidTopicRegex().IsMatch(trimmed) ? trimmed : null;
    }

    private static async Task<string?> ReadGatewayErrorDetailAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken
    )
    {
        if (response.Content is null)
        {
            return null;
        }

        string raw;
        try
        {
            raw = await response.Content.ReadAsStringAsync(cancellationToken);
        }
        catch
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var trimmed = raw.Trim();
        string? extracted = null;
        if (trimmed.StartsWith('{'))
        {
            try
            {
                using var doc = JsonDocument.Parse(trimmed);
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    extracted = TryExtractJsonErrorMessage(doc.RootElement);
                }
            }
            catch (JsonException)
            {
                // Fall back to sanitized plain-text truncation.
            }
        }

        var normalized = CollapseWhitespaceRegex().Replace(extracted ?? trimmed, " ").Trim();
        normalized = UrlPathTokenRegex().Replace(normalized, "${origin}/[REDACTED]");
        if (normalized.Length == 0)
        {
            return null;
        }

        return normalized.Length <= 180 ? normalized : $"{normalized[..177]}...";
    }

    private static string? TryExtractJsonErrorMessage(JsonElement root)
    {
        foreach (var prop in root.EnumerateObject())
        {
            if (
                prop.Value.ValueKind == JsonValueKind.String
                && (
                    prop.NameEquals("reason")
                    || prop.NameEquals("message")
                    || prop.NameEquals("error")
                )
            )
            {
                return prop.Value.GetString();
            }

            if (prop.Value.ValueKind == JsonValueKind.Object && prop.NameEquals("error"))
            {
                foreach (var nested in prop.Value.EnumerateObject())
                {
                    if (
                        nested.Value.ValueKind == JsonValueKind.String
                        && nested.NameEquals("message")
                    )
                    {
                        return nested.Value.GetString();
                    }
                }
            }
        }

        return null;
    }

    private static async Task<string?> ValidatePushTargetAsync(
        Uri uri,
        CancellationToken cancellationToken
    )
    {
        if (uri.Scheme != Uri.UriSchemeHttps)
        {
            return "Push subscription endpoints must use https://.";
        }

        var host = uri.DnsSafeHost.Trim().Trim('[', ']').TrimEnd('.').ToLowerInvariant();
        if (
            string.IsNullOrWhiteSpace(host)
            || host == "localhost"
            || host.EndsWith(".localhost", StringComparison.Ordinal)
            || host.EndsWith(".local", StringComparison.Ordinal)
            || host.EndsWith(".internal", StringComparison.Ordinal)
        )
        {
            return "Local or internal push hosts are not permitted.";
        }

        if (IPAddress.TryParse(host, out var literalIp))
        {
            return IsPrivateOrReservedIp(literalIp)
                ? "Private, loopback, or link-local IP push URLs are not permitted."
                : null;
        }

        try
        {
            var addresses = await Dns.GetHostAddressesAsync(host, cancellationToken);
            if (addresses.Any(IsPrivateOrReservedIp))
            {
                return $"Push host '{uri.DnsSafeHost}' resolves to a restricted IP address.";
            }
        }
        catch (SocketException)
        {
            // Let HTTP client handle transient DNS or test handler failures.
        }

        return null;
    }

    private static bool IsPrivateOrReservedIp(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (IPAddress.IsLoopback(address))
        {
            return true;
        }

        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var bytes = address.GetAddressBytes();
            return bytes[0] switch
            {
                0 => true,
                10 => true,
                100 when bytes[1] >= 64 && bytes[1] <= 127 => true,
                127 => true,
                169 when bytes[1] == 254 => true,
                172 when bytes[1] >= 16 && bytes[1] <= 31 => true,
                192 when bytes[1] == 168 => true,
                _ => false,
            };
        }

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            if (
                address.Equals(IPAddress.IPv6Any)
                || address.Equals(IPAddress.IPv6Loopback)
                || address.IsIPv6LinkLocal
                || address.IsIPv6SiteLocal
                || address.IsIPv6Multicast
            )
            {
                return true;
            }

            var bytes = address.GetAddressBytes();
            if ((bytes[0] & 0xfe) == 0xfc)
            {
                return true;
            }
        }

        return false;
    }

    [GeneratedRegex("^[A-Za-z0-9_-]{1,32}$")]
    private static partial Regex ValidTopicRegex();

    [GeneratedRegex("\\s+")]
    private static partial Regex CollapseWhitespaceRegex();

    [GeneratedRegex("(?<origin>https?://[^/\\s\"'<>]+)/[^\\s\"'<>]+", RegexOptions.IgnoreCase)]
    private static partial Regex UrlPathTokenRegex();
}
