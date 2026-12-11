using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace App.Infrastructure.Push;

public static class WebPushCrypto
{
    private static readonly byte[] WebPushInfoPrefix = "WebPush: info\0"u8.ToArray();
    private static readonly byte[] ContentEncodingAes128Gcm =
        "Content-Encoding: aes128gcm\0"u8.ToArray();
    private static readonly byte[] ContentEncodingNonce = "Content-Encoding: nonce\0"u8.ToArray();

    private const uint DefaultRecordSize = 4096u;
    private const int KeyIdLength = 65;
    private const int SaltLength = 16;
    private const int TagLength = 16;
    private const int Aes128GcmHeaderLength = SaltLength + 4 + 1 + KeyIdLength; // 86 bytes

    public static string Base64UrlEncode(ReadOnlySpan<byte> data) =>
        Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static byte[] Base64UrlDecode(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new FormatException("Base64Url value cannot be empty.");
        }

        var normalized = value.Trim().Replace('-', '+').Replace('_', '/');
        var remainder = normalized.Length % 4;
        if (remainder == 1)
        {
            throw new FormatException("Invalid Base64Url string length.");
        }

        if (remainder > 0)
        {
            normalized = normalized.PadRight(normalized.Length + (4 - remainder), '=');
        }

        return Convert.FromBase64String(normalized);
    }

    public static (string PublicKey, string PrivateKey) GenerateVapidKeyPair()
    {
        using var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var parameters = ecdsa.ExportParameters(includePrivateParameters: true);

        var x = LeftPadTo32(parameters.Q.X);
        var y = LeftPadTo32(parameters.Q.Y);
        var d = LeftPadTo32(parameters.D);

        var uncompressedPublic = new byte[KeyIdLength];
        uncompressedPublic[0] = 0x04;
        x.CopyTo(uncompressedPublic.AsSpan(1, 32));
        y.CopyTo(uncompressedPublic.AsSpan(33, 32));

        return (Base64UrlEncode(uncompressedPublic), Base64UrlEncode(d));
    }

    public static bool TryValidateUncompressedP256PublicKey(
        string base64UrlKey,
        out byte[] rawBytes
    )
    {
        try
        {
            rawBytes = Base64UrlDecode(base64UrlKey);
            return rawBytes.Length == KeyIdLength && rawBytes[0] == 0x04;
        }
        catch (FormatException)
        {
            rawBytes = [];
            return false;
        }
    }

    public static bool TryValidateAuthSecret(string base64UrlAuth, out byte[] rawBytes)
    {
        try
        {
            rawBytes = Base64UrlDecode(base64UrlAuth);
            return rawBytes.Length == 16;
        }
        catch (FormatException)
        {
            rawBytes = [];
            return false;
        }
    }

    public static string CreateVapidAuthorizationHeader(
        Uri endpointUri,
        string vapidPublicKey,
        string vapidPrivateKey,
        string subject,
        DateTimeOffset? utcNow = null
    )
    {
        ArgumentNullException.ThrowIfNull(endpointUri);

        var publicBytes = Base64UrlDecode(vapidPublicKey);
        if (publicBytes.Length != KeyIdLength || publicBytes[0] != 0x04)
        {
            throw new ArgumentException(
                "VAPID public key must be an uncompressed 65-byte P-256 point.",
                nameof(vapidPublicKey)
            );
        }

        var privateBytes = LeftPadTo32(Base64UrlDecode(vapidPrivateKey));
        var normalizedSubject = string.IsNullOrWhiteSpace(subject)
            ? "mailto:notifications@selfhosted.app"
            : subject.Trim();
        var exp = (utcNow ?? DateTimeOffset.UtcNow).AddHours(12).ToUnixTimeSeconds();
        var audience = endpointUri.GetLeftPart(UriPartial.Authority);

        var headerBytes = JsonSerializer.SerializeToUtf8Bytes(new { typ = "JWT", alg = "ES256" });
        var payloadBytes = JsonSerializer.SerializeToUtf8Bytes(
            new
            {
                aud = audience,
                exp,
                sub = normalizedSubject,
            }
        );

        var signingInput = $"{Base64UrlEncode(headerBytes)}.{Base64UrlEncode(payloadBytes)}";

        var ecParameters = new ECParameters
        {
            Curve = ECCurve.NamedCurves.nistP256,
            Q = ParseUncompressedPoint(publicBytes),
            D = privateBytes,
        };

        using var ecdsa = ECDsa.Create(ecParameters);
        var signature = ecdsa.SignData(
            Encoding.UTF8.GetBytes(signingInput),
            HashAlgorithmName.SHA256,
            DSASignatureFormat.IeeeP1363FixedFieldConcatenation
        );

        return $"vapid t={signingInput}.{Base64UrlEncode(signature)}, k={Base64UrlEncode(publicBytes)}";
    }

    public static byte[] EncryptPayload(
        ReadOnlySpan<byte> plaintext,
        string p256dhBase64Url,
        string authBase64Url
    )
    {
        var uaPublic = Base64UrlDecode(p256dhBase64Url);
        var authSecret = Base64UrlDecode(authBase64Url);

        Span<byte> salt = stackalloc byte[SaltLength];
        RandomNumberGenerator.Fill(salt);

        using var asEcdh = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var asParams = asEcdh.ExportParameters(includePrivateParameters: true);
        var asPrivate = LeftPadTo32(asParams.D);
        var asPublic = new byte[KeyIdLength];
        asPublic[0] = 0x04;
        LeftPadTo32(asParams.Q.X).CopyTo(asPublic.AsSpan(1, 32));
        LeftPadTo32(asParams.Q.Y).CopyTo(asPublic.AsSpan(33, 32));

        return EncryptPayload(plaintext, uaPublic, authSecret, salt, asPrivate, asPublic);
    }

    public static byte[] EncryptPayload(
        ReadOnlySpan<byte> plaintext,
        ReadOnlySpan<byte> uaPublic,
        ReadOnlySpan<byte> authSecret,
        ReadOnlySpan<byte> salt,
        ReadOnlySpan<byte> asPrivateKey,
        ReadOnlySpan<byte> asPublicKey
    )
    {
        if (uaPublic.Length != KeyIdLength || uaPublic[0] != 0x04)
        {
            throw new ArgumentException(
                "Subscriber p256dh key must be an uncompressed 65-byte P-256 point.",
                nameof(uaPublic)
            );
        }

        if (authSecret.Length != 16)
        {
            throw new ArgumentException(
                "Subscriber auth secret must be 16 bytes.",
                nameof(authSecret)
            );
        }

        if (salt.Length != SaltLength)
        {
            throw new ArgumentException("Salt must be 16 bytes.", nameof(salt));
        }

        if (asPrivateKey.Length != 32)
        {
            throw new ArgumentException(
                "Server ephemeral private key must be 32 bytes.",
                nameof(asPrivateKey)
            );
        }

        if (asPublicKey.Length != KeyIdLength || asPublicKey[0] != 0x04)
        {
            throw new ArgumentException(
                "Server ephemeral public key must be an uncompressed 65-byte P-256 point.",
                nameof(asPublicKey)
            );
        }

        using var asEcdh = ECDiffieHellman.Create(
            new ECParameters
            {
                Curve = ECCurve.NamedCurves.nistP256,
                D = asPrivateKey.ToArray(),
                Q = ParseUncompressedPoint(asPublicKey),
            }
        );

        using var uaEcdh = ECDiffieHellman.Create(
            new ECParameters
            {
                Curve = ECCurve.NamedCurves.nistP256,
                Q = ParseUncompressedPoint(uaPublic),
            }
        );

        var sharedSecret = asEcdh.DeriveRawSecretAgreement(uaEcdh.PublicKey);

        // RFC 8291 Section 3.3: IKM = HKDF(salt=auth_secret, IKM=ecdh_secret, info="WebPush: info\0" || ua_public || as_public, L=32)
        var keyInfo = new byte[WebPushInfoPrefix.Length + KeyIdLength + KeyIdLength];
        WebPushInfoPrefix.CopyTo(keyInfo.AsSpan(0, WebPushInfoPrefix.Length));
        uaPublic.CopyTo(keyInfo.AsSpan(WebPushInfoPrefix.Length, KeyIdLength));
        asPublicKey.CopyTo(keyInfo.AsSpan(WebPushInfoPrefix.Length + KeyIdLength, KeyIdLength));

        Span<byte> ikm = stackalloc byte[32];
        HKDF.DeriveKey(
            HashAlgorithmName.SHA256,
            sharedSecret,
            ikm,
            salt: authSecret,
            info: keyInfo
        );

        // RFC 8291 Section 3.4 / RFC 8188: PRK = HKDF-Extract(salt, IKM)
        Span<byte> prk = stackalloc byte[32];
        HKDF.Extract(HashAlgorithmName.SHA256, ikm, salt, prk);

        Span<byte> cek = stackalloc byte[16];
        HKDF.Expand(HashAlgorithmName.SHA256, prk, cek, info: ContentEncodingAes128Gcm);

        Span<byte> nonce = stackalloc byte[12];
        HKDF.Expand(HashAlgorithmName.SHA256, prk, nonce, info: ContentEncodingNonce);

        // RFC 8188 final record padding delimiter 0x02
        var paddedPlaintext = new byte[plaintext.Length + 1];
        plaintext.CopyTo(paddedPlaintext);
        paddedPlaintext[^1] = 0x02;

        if (paddedPlaintext.Length + TagLength > DefaultRecordSize)
        {
            throw new ArgumentException(
                "Web Push payload exceeds single-record aes128gcm limit.",
                nameof(plaintext)
            );
        }

        var ciphertext = new byte[paddedPlaintext.Length];
        var tag = new byte[TagLength];

        using var aesGcm = new AesGcm(cek, TagLength);
        aesGcm.Encrypt(nonce, paddedPlaintext, ciphertext, tag);

        var output = new byte[Aes128GcmHeaderLength + ciphertext.Length + TagLength];
        salt.CopyTo(output.AsSpan(0, SaltLength));
        BinaryPrimitives.WriteUInt32BigEndian(output.AsSpan(SaltLength, 4), DefaultRecordSize);
        output[SaltLength + 4] = KeyIdLength;
        asPublicKey.CopyTo(output.AsSpan(SaltLength + 5, KeyIdLength));
        ciphertext.CopyTo(output.AsSpan(Aes128GcmHeaderLength, ciphertext.Length));
        tag.CopyTo(output.AsSpan(Aes128GcmHeaderLength + ciphertext.Length, TagLength));

        return output;
    }

    internal static ECPoint ParseUncompressedPoint(ReadOnlySpan<byte> uncompressedPoint)
    {
        if (uncompressedPoint.Length != KeyIdLength || uncompressedPoint[0] != 0x04)
        {
            throw new ArgumentException(
                "Point must be 65 bytes starting with 0x04.",
                nameof(uncompressedPoint)
            );
        }

        return new ECPoint
        {
            X = uncompressedPoint.Slice(1, 32).ToArray(),
            Y = uncompressedPoint.Slice(33, 32).ToArray(),
        };
    }

    private static byte[] LeftPadTo32(byte[]? raw)
    {
        if (raw is null || raw.Length == 0)
        {
            throw new ArgumentException("EC parameter component cannot be empty.", nameof(raw));
        }

        if (raw.Length == 32)
        {
            return raw;
        }

        if (raw.Length > 32)
        {
            throw new ArgumentException("EC parameter component exceeds 32 bytes.", nameof(raw));
        }

        var padded = new byte[32];
        Buffer.BlockCopy(raw, 0, padded, 32 - raw.Length, raw.Length);
        return padded;
    }
}
