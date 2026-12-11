using System.Security.Cryptography;
using System.Text;

namespace App.Core.Authentication;

public readonly record struct GeneratedOAuthSecret(
    string PlaintextSecret,
    string SecretPrefix,
    string SecretHash
);

public readonly record struct GeneratedHashedToken(string PlaintextToken, string TokenHash);

public static class McpOAuthTokenGenerator
{
    public const string ClientIdPrefix = "mcpc_";
    public const string ClientSecretPrefix = "mcps_";
    public const string AuthorizationCodePrefix = "mcpoc_";
    public const string AccessTokenPrefix = "mcpoa_";
    public const string RefreshTokenPrefix = "mcpor_";

    public const int ClientIdByteLength = 18;
    public const int SecretByteLength = 32;
    public const int DisplayPrefixLength = 15;
    public const int MinPrefixedLength = 20;
    public const int MaxPrefixedLength = 128;

    public static string GenerateClientId()
    {
        return $"{ClientIdPrefix}{GenerateRandomBase64Url(ClientIdByteLength)}";
    }

    public static GeneratedOAuthSecret GenerateClientSecret()
    {
        var plaintext = $"{ClientSecretPrefix}{GenerateRandomBase64Url(SecretByteLength)}";
        var prefix = plaintext[..Math.Min(DisplayPrefixLength, plaintext.Length)];
        var hash = PersonalAccessTokenGenerator.ComputeSha256Hex(plaintext);
        return new GeneratedOAuthSecret(plaintext, prefix, hash);
    }

    public static GeneratedHashedToken GenerateAuthorizationCode()
    {
        return GeneratePrefixedHashedToken(AuthorizationCodePrefix);
    }

    public static GeneratedHashedToken GenerateAccessToken()
    {
        return GeneratePrefixedHashedToken(AccessTokenPrefix);
    }

    public static GeneratedHashedToken GenerateRefreshToken()
    {
        return GeneratePrefixedHashedToken(RefreshTokenPrefix);
    }

    public static bool IsWellFormedPrefixedToken(
        string? value,
        string prefix,
        int minLength = MinPrefixedLength,
        int maxLength = MaxPrefixedLength
    )
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var trimmed = value.Trim();
        if (
            trimmed.Length < minLength
            || trimmed.Length > maxLength
            || !trimmed.StartsWith(prefix, StringComparison.Ordinal)
        )
        {
            return false;
        }

        for (var i = prefix.Length; i < trimmed.Length; i++)
        {
            var c = trimmed[i];
            var isValid =
                (c >= 'A' && c <= 'Z')
                || (c >= 'a' && c <= 'z')
                || (c >= '0' && c <= '9')
                || c == '-'
                || c == '_';
            if (!isValid)
            {
                return false;
            }
        }

        return true;
    }

    public static bool VerifyPkceS256(string? codeVerifier, string? expectedCodeChallenge)
    {
        if (
            string.IsNullOrWhiteSpace(codeVerifier)
            || string.IsNullOrWhiteSpace(expectedCodeChallenge)
        )
        {
            return false;
        }

        var trimmedVerifier = codeVerifier.Trim();
        if (trimmedVerifier.Length < 43 || trimmedVerifier.Length > 128)
        {
            return false;
        }

        foreach (var c in trimmedVerifier)
        {
            var isUnreserved =
                (c >= 'A' && c <= 'Z')
                || (c >= 'a' && c <= 'z')
                || (c >= '0' && c <= '9')
                || c == '-'
                || c == '.'
                || c == '_'
                || c == '~';
            if (!isUnreserved)
            {
                return false;
            }
        }

        var digest = SHA256.HashData(Encoding.ASCII.GetBytes(trimmedVerifier));
        var computedChallenge = Base64UrlEncode(digest);

        var expectedBytes = Encoding.UTF8.GetBytes(expectedCodeChallenge.Trim());
        var computedBytes = Encoding.UTF8.GetBytes(computedChallenge);
        return CryptographicOperations.FixedTimeEquals(expectedBytes, computedBytes);
    }

    public static bool IsValidRedirectUriSyntax(string? redirectUri, out Uri? parsedUri)
    {
        parsedUri = null;
        if (string.IsNullOrWhiteSpace(redirectUri))
        {
            return false;
        }

        var trimmed = redirectUri.Trim();
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
        {
            return false;
        }

        if (!string.IsNullOrEmpty(uri.Fragment) || !string.IsNullOrEmpty(uri.UserInfo))
        {
            return false;
        }

        if (string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(uri.Host))
            {
                return false;
            }

            parsedUri = uri;
            return true;
        }

        if (
            string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
            && IsLoopbackHost(uri.Host)
        )
        {
            parsedUri = uri;
            return true;
        }

        return false;
    }

    public static bool IsRedirectUriAllowed(
        string? redirectUri,
        IReadOnlyList<string> configuredRedirectUris
    )
    {
        if (!IsValidRedirectUriSyntax(redirectUri, out var parsedUri) || parsedUri is null)
        {
            return false;
        }

        if (configuredRedirectUris.Count == 0)
        {
            return true;
        }

        var trimmed = redirectUri!.Trim();
        foreach (var allowed in configuredRedirectUris)
        {
            if (string.Equals(trimmed, allowed, StringComparison.Ordinal))
            {
                return true;
            }

            // RFC 8252 Section 7.3: native/CLI loopback clients may bind an ephemeral port on localhost/127.0.0.1/[::1].
            if (
                Uri.TryCreate(allowed, UriKind.Absolute, out var allowedUri)
                && string.Equals(
                    parsedUri.Scheme,
                    Uri.UriSchemeHttp,
                    StringComparison.OrdinalIgnoreCase
                )
                && string.Equals(
                    allowedUri.Scheme,
                    Uri.UriSchemeHttp,
                    StringComparison.OrdinalIgnoreCase
                )
                && IsLoopbackHost(parsedUri.Host)
                && IsLoopbackHost(allowedUri.Host)
                && string.Equals(
                    parsedUri.Host,
                    allowedUri.Host,
                    StringComparison.OrdinalIgnoreCase
                )
                && string.Equals(
                    parsedUri.PathAndQuery,
                    allowedUri.PathAndQuery,
                    StringComparison.Ordinal
                )
            )
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsLoopbackHost(string host)
    {
        return string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)
            || string.Equals(host, "127.0.0.1", StringComparison.Ordinal)
            || string.Equals(host, "[::1]", StringComparison.Ordinal)
            || string.Equals(host, "::1", StringComparison.Ordinal);
    }

    private static GeneratedHashedToken GeneratePrefixedHashedToken(string prefix)
    {
        var plaintext = $"{prefix}{GenerateRandomBase64Url(SecretByteLength)}";
        var hash = PersonalAccessTokenGenerator.ComputeSha256Hex(plaintext);
        return new GeneratedHashedToken(plaintext, hash);
    }

    private static string GenerateRandomBase64Url(int byteLength)
    {
        Span<byte> bytes = stackalloc byte[byteLength];
        RandomNumberGenerator.Fill(bytes);
        return Base64UrlEncode(bytes);
    }

    private static string Base64UrlEncode(ReadOnlySpan<byte> bytes)
    {
        return Convert.ToBase64String(bytes).Replace('+', '-').Replace('/', '_').TrimEnd('=');
    }
}
