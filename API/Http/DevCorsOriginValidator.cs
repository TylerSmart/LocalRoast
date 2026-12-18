using System.Net;
using System.Net.Sockets;

namespace App.API.Http;

public static class DevCorsOriginValidator
{
    private static readonly string[] AllowedLocalHostSuffixes =
    [
        ".localhost",
        ".local",
        ".lan",
        ".home",
        ".home.arpa",
        ".internal",
        ".localdomain",
        ".ts.net",
    ];

    public static bool IsAllowedDevelopmentOrigin(Uri uri)
    {
        if (
            !uri.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
            && !uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
        )
        {
            return false;
        }

        if (uri.IsLoopback)
        {
            return true;
        }

        var host = uri.DnsSafeHost;
        if (string.IsNullOrWhiteSpace(host))
        {
            return false;
        }

        var scopeIndex = host.IndexOf('%');
        if (scopeIndex >= 0)
        {
            host = host[..scopeIndex];
        }

        if (IPAddress.TryParse(host, out var ip))
        {
            if (ip.IsIPv4MappedToIPv6)
            {
                ip = ip.MapToIPv4();
            }

            if (IPAddress.IsLoopback(ip))
            {
                return true;
            }

            if (ip.AddressFamily == AddressFamily.InterNetwork)
            {
                var bytes = ip.GetAddressBytes();
                return bytes[0] == 10
                    || (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31)
                    || (bytes[0] == 192 && bytes[1] == 168)
                    || (bytes[0] == 100 && bytes[1] >= 64 && bytes[1] <= 127)
                    || (bytes[0] == 169 && bytes[1] == 254);
            }

            if (ip.AddressFamily == AddressFamily.InterNetworkV6)
            {
                if (ip.IsIPv6LinkLocal)
                {
                    return true;
                }

                var bytes = ip.GetAddressBytes();
                return (bytes[0] & 0xfe) == 0xfc;
            }

            return false;
        }

        var trimmedHost = host.TrimEnd('.');
        if (trimmedHost.Equals("localhost", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!trimmedHost.Contains('.'))
        {
            return true;
        }

        foreach (var suffix in AllowedLocalHostSuffixes)
        {
            if (trimmedHost.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
