using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using App.Infrastructure.Push;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace App.Infrastructure.UnitTests;

[TestClass]
public sealed class WebPushCryptoTests
{
    [TestMethod]
    public void EncryptPayload_MatchesRfc8291AppendixATestVector()
    {
        // RFC 8291 Appendix A exact test vector
        var plaintext = Encoding.UTF8.GetBytes("When I grow up, I want to be a watermelon");
        var uaPublic = WebPushCrypto.Base64UrlDecode(
            "BCVxsr7N_eNgVRqvHtD0zTZsEc6-VV-JvLexhqUzORcxaOzi6-AYWXvTBHm4bjyPjs7Vd8pZGH6SRpkNtoIAiw4"
        );
        var authSecret = WebPushCrypto.Base64UrlDecode("BTBZMqHH6r4Tts7J_aSIgg");
        var asPublic = WebPushCrypto.Base64UrlDecode(
            "BP4z9KsN6nGRTbVYI_c7VJSPQTBtkgcy27mlmlMoZIIgDll6e3vCYLocInmYWAmS6TlzAC8wEqKK6PBru3jl7A8"
        );
        var asPrivate = WebPushCrypto.Base64UrlDecode(
            "yfWPiYE-n46HLnH0KqZOF1fJJU3MYrct3AELtAQ-oRw"
        );
        var salt = WebPushCrypto.Base64UrlDecode("DGv6ra1nlYgDCS1FRnbzlw");

        var encrypted = WebPushCrypto.EncryptPayload(
            plaintext,
            uaPublic,
            authSecret,
            salt,
            asPrivate,
            asPublic
        );
        var encoded = WebPushCrypto.Base64UrlEncode(encrypted);

        Assert.AreEqual(
            "DGv6ra1nlYgDCS1FRnbzlwAAEABBBP4z9KsN6nGRTbVYI_c7VJSPQTBtkgcy27mlmlMoZIIgDll6e3vCYLocInmYWAmS6TlzAC8wEqKK6PBru3jl7A_yl95bQpu6cVPTpK4Mqgkf1CXztLVBSt2Ks3oZwbuwXPXLWyouBWLVWGNWQexSgSxsj_Qulcy4a-fN",
            encoded
        );
    }

    [TestMethod]
    public void GenerateVapidKeyPair_AndCreateVapidAuthorizationHeader_ProducesVerifiableEs256Jwt()
    {
        var (publicKey, privateKey) = WebPushCrypto.GenerateVapidKeyPair();

        Assert.IsTrue(
            WebPushCrypto.TryValidateUncompressedP256PublicKey(publicKey, out var pubBytes)
        );
        Assert.HasCount(65, pubBytes);
        Assert.AreEqual(0x04, pubBytes[0]);

        var privBytes = WebPushCrypto.Base64UrlDecode(privateKey);
        Assert.HasCount(32, privBytes);

        var fixedNow = new DateTimeOffset(2026, 12, 11, 12, 0, 0, TimeSpan.Zero);
        var header = WebPushCrypto.CreateVapidAuthorizationHeader(
            new Uri("https://fcm.googleapis.com/fcm/send/abc123"),
            publicKey,
            privateKey,
            "mailto:ops@example.com",
            fixedNow
        );

        StringAssert.StartsWith(header, "vapid t=");
        StringAssert.Contains(header, $", k={publicKey}");

        var tokenPart = header["vapid t=".Length..header.IndexOf(", k=", StringComparison.Ordinal)];
        var segments = tokenPart.Split('.');
        Assert.HasCount(3, segments);

        using var payloadDoc = JsonDocument.Parse(WebPushCrypto.Base64UrlDecode(segments[1]));
        Assert.AreEqual(
            "https://fcm.googleapis.com",
            payloadDoc.RootElement.GetProperty("aud").GetString()
        );
        Assert.AreEqual(
            "mailto:ops@example.com",
            payloadDoc.RootElement.GetProperty("sub").GetString()
        );
        Assert.AreEqual(
            fixedNow.AddHours(12).ToUnixTimeSeconds(),
            payloadDoc.RootElement.GetProperty("exp").GetInt64()
        );

        var signingInput = Encoding.UTF8.GetBytes($"{segments[0]}.{segments[1]}");
        var signature = WebPushCrypto.Base64UrlDecode(segments[2]);
        Assert.HasCount(64, signature);

        using var verifier = ECDsa.Create(
            new ECParameters
            {
                Curve = ECCurve.NamedCurves.nistP256,
                Q = new ECPoint { X = pubBytes[1..33], Y = pubBytes[33..65] },
            }
        );

        Assert.IsTrue(
            verifier.VerifyData(
                signingInput,
                signature,
                HashAlgorithmName.SHA256,
                DSASignatureFormat.IeeeP1363FixedFieldConcatenation
            )
        );
    }
}
