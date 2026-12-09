namespace App.Core.Authentication;

public enum RegistrationMode
{
    Open,
    FirstUserOnly,
    InviteOnly,
    Disabled,
}

public sealed class RegistrationOptions
{
    public const string SectionName = "Authentication:Registration";

    public RegistrationMode Mode { get; set; } = RegistrationMode.FirstUserOnly;

    public string[] AllowedEmails { get; set; } = [];

    public bool GrantAdminOnOpenRegistration { get; set; } = false;
}
