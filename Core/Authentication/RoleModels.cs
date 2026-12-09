namespace App.Core.Authentication;

public static class AppRoles
{
    public const string User = "User";
    public const string Admin = "Admin";
}

public sealed record AppRoleDefinition(
    string Name,
    string DisplayName,
    string Description,
    bool IsAdmin = false
);

public interface IRoleCatalog
{
    IReadOnlyList<AppRoleDefinition> GetRoles();

    bool TryGetRole(string? roleName, out AppRoleDefinition definition);

    AppRoleDefinition GetRequiredRoleOrDefault(string? roleName);
}

public sealed class DefaultRoleCatalog : IRoleCatalog
{
    private static readonly IReadOnlyList<AppRoleDefinition> Roles =
    [
        new(
            Name: AppRoles.User,
            DisplayName: "User",
            Description: "Standard application access",
            IsAdmin: false
        ),
        new(
            Name: AppRoles.Admin,
            DisplayName: "Admin",
            Description: "Full administrative access, user management, and system settings",
            IsAdmin: true
        ),
    ];

    public IReadOnlyList<AppRoleDefinition> GetRoles() => Roles;

    public bool TryGetRole(string? roleName, out AppRoleDefinition definition)
    {
        if (!string.IsNullOrWhiteSpace(roleName))
        {
            var trimmed = roleName.Trim();
            foreach (var role in Roles)
            {
                if (string.Equals(role.Name, trimmed, StringComparison.OrdinalIgnoreCase))
                {
                    definition = role;
                    return true;
                }
            }
        }

        definition = Roles[0];
        return false;
    }

    public AppRoleDefinition GetRequiredRoleOrDefault(string? roleName) =>
        TryGetRole(roleName, out var definition) ? definition : Roles[0];
}
