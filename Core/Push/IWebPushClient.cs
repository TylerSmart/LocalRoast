namespace App.Core.Push;

public interface IWebPushClient
{
    Task<WebPushSendOutcome> SendAsync(
        WebPushSendRequest request,
        CancellationToken cancellationToken = default
    );

    (string PublicKey, string PrivateKey) GenerateVapidKeyPair();
}
