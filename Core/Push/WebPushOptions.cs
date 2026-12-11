namespace App.Core.Push;

public sealed class WebPushOptions
{
    public const string SectionName = "WebPush";

    public bool Enabled { get; set; } = true;

    public string? PublicKey { get; set; }

    public string? PrivateKey { get; set; }

    public string Subject { get; set; } = "mailto:notifications@selfhosted.app";
}
