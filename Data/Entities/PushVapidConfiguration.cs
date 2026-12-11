namespace App.Data.Entities;

public sealed class PushVapidConfiguration : IAuditable
{
    public int Id { get; set; } = 1;

    public string PublicKey { get; set; } = string.Empty;

    public string PrivateKey { get; set; } = string.Empty;

    public string Subject { get; set; } = "mailto:notifications@selfhosted.app";

    public DateTimeOffset CreatedAt { get; set; }

    public string CreatedBy { get; set; } = "System";

    public DateTimeOffset ModifiedAt { get; set; }

    public string ModifiedBy { get; set; } = "System";
}
