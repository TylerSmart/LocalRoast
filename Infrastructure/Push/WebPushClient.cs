using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using App.Core.Push;

namespace App.Infrastructure.Push;

public sealed partial class WebPushClient(HttpClient httpClient) : IWebPushClient
{
    private static readonly HttpRequestOptionsKey<bool> LenserInternalRequestOption = new(
        "Lenser.SdkInternalRequest"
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
            Content = new ByteArrayContent(encryptedBody),
        };
        httpRequest.Content.Headers.ContentType = new MediaTypeHeaderValue(
            "application/octet-stream"
        );
        httpRequest.Content.Headers.ContentEncoding.Add("aes128gcm");

        var ttl = Math.Clamp(request.TtlSeconds, 0, 2419200);
        httpRequest.Headers.TryAddWithoutValidation("TTL", ttl.ToString());
        httpRequest.Headers.TryAddWithoutValidation("Urgency", FormatUrgency(request.Urgency));
        httpRequest.Headers.TryAddWithoutValidation("Authorization", vapidHeader);

        if (
            !string.IsNullOrWhiteSpace(request.Topic)
            && ValidTopicRegex().IsMatch(request.Topic.Trim())
        )
        {
            httpRequest.Headers.TryAddWithoutValidation("Topic", request.Topic.Trim());
        }

        httpRequest.Options.Set(LenserInternalRequestOption, true);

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
                    $"HTTP {statusCode} {response.ReasonPhrase}"
                );
            }

            if (response.StatusCode is HttpStatusCode.Gone or HttpStatusCode.NotFound)
            {
                return new WebPushSendOutcome(
                    false,
                    true,
                    statusCode,
                    $"HTTP {statusCode} Subscription Expired"
                );
            }

            return new WebPushSendOutcome(
                false,
                false,
                statusCode,
                $"HTTP {statusCode} {response.ReasonPhrase}"
            );
        }
        catch (Exception ex)
        {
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

    private static string FormatUrgency(PushNotificationUrgency urgency) =>
        urgency switch
        {
            PushNotificationUrgency.VeryLow => "very-low",
            PushNotificationUrgency.Low => "low",
            PushNotificationUrgency.High => "high",
            _ => "normal",
        };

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
}
