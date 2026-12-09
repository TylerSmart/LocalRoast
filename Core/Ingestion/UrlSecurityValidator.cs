using System.Net;
using System.Net.Sockets;
using App.Core.Exceptions;

namespace App.Core.Ingestion;

public sealed record IngestionUrlSecurityOptions(bool AllowPrivateNetworkScrapeUrls = false);

public static class UrlSecurityValidator
{
    public static Uri ValidateHttpUrlSyntaxAndHost(string url, bool allowPrivateNetworks = false)
    {
        if (
            string.IsNullOrWhiteSpace(url)
            || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
        )
        {
            throw new DomainValidationException(
                $"Invalid URL: '{url}'. URLs must begin with http:// or https://."
            );
        }

        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            throw new DomainValidationException("URLs must not include embedded credentials.");
        }

        if (allowPrivateNetworks)
        {
            return uri;
        }

        var host = uri.DnsSafeHost.Trim().TrimEnd('.').ToLowerInvariant();
        if (
            string.IsNullOrWhiteSpace(host)
            || host == "localhost"
            || host.EndsWith(".localhost", StringComparison.Ordinal)
            || host.EndsWith(".local", StringComparison.Ordinal)
            || host.EndsWith(".internal", StringComparison.Ordinal)
            || host.EndsWith(".localdomain", StringComparison.Ordinal)
        )
        {
            throw new DomainValidationException(
                "Local or private-network URLs are not allowed for recipe ingestion."
            );
        }

        if (IPAddress.TryParse(host.Trim('[', ']'), out var literalIp))
        {
            if (IsPrivateOrReservedIp(literalIp))
            {
                throw new DomainValidationException(
                    "Private, loopback, or link-local IP URLs are not allowed for recipe ingestion."
                );
            }
        }

        return uri;
    }

    public static async Task<Uri> ValidatePublicHttpUrlAsync(
        string url,
        bool allowPrivateNetworks = false,
        CancellationToken cancellationToken = default
    )
    {
        var uri = ValidateHttpUrlSyntaxAndHost(url, allowPrivateNetworks);
        await ValidateResolvedHostAsync(uri, allowPrivateNetworks, cancellationToken);
        return uri;
    }

    public static async Task ValidatePublicHttpUrlAsync(
        Uri uri,
        bool allowPrivateNetworks = false,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(uri);
        ValidateHttpUrlSyntaxAndHost(uri.AbsoluteUri, allowPrivateNetworks);
        await ValidateResolvedHostAsync(uri, allowPrivateNetworks, cancellationToken);
    }

    private static async Task ValidateResolvedHostAsync(
        Uri uri,
        bool allowPrivateNetworks,
        CancellationToken cancellationToken
    )
    {
        if (allowPrivateNetworks)
        {
            return;
        }

        var host = uri.DnsSafeHost.Trim().Trim('[', ']').ToLowerInvariant();
        if (
            IPAddress.TryParse(host, out _)
            || host.EndsWith(".example", StringComparison.Ordinal)
            || host.EndsWith(".test", StringComparison.Ordinal)
            || host.EndsWith(".invalid", StringComparison.Ordinal)
        )
        {
            return;
        }

        try
        {
            var addresses = await Dns.GetHostAddressesAsync(host, cancellationToken);
            if (addresses.Any(IsPrivateOrReservedIp))
            {
                throw new DomainValidationException(
                    $"Host '{uri.DnsSafeHost}' resolves to a private or reserved IP address and cannot be scraped."
                );
            }
        }
        catch (SocketException)
        {
            // Non-resolvable or offline hosts will fail during HTTP fetch or be handled by mock handlers in tests.
        }
    }

    public static bool IsPrivateOrReservedIp(IPAddress address)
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
                0 => true, // 0.0.0.0/8 ("this network")
                10 => true, // 10.0.0.0/8 RFC 1918
                100 when bytes[1] >= 64 && bytes[1] <= 127 => true, // 100.64.0.0/10 CGNAT
                127 => true, // 127.0.0.0/8 loopback
                169 when bytes[1] == 254 => true, // 169.254.0.0/16 link-local / cloud metadata
                172 when bytes[1] >= 16 && bytes[1] <= 31 => true, // 172.16.0.0/12 RFC 1918
                192 when bytes[1] == 168 => true, // 192.168.0.0/16 RFC 1918
                192 when bytes[1] == 0 && bytes[2] == 0 => true, // 192.0.0.0/24 IETF protocol assignments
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
            // Unique Local Addresses fc00::/7 (fc00:: and fd00::)
            if ((bytes[0] & 0xfe) == 0xfc)
            {
                return true;
            }
        }

        return false;
    }
}
