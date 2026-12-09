using System.ComponentModel.DataAnnotations;

namespace App.Core.Authentication;

public sealed record ManagedUserDto(
    Guid Id,
    string Username,
    string Email,
    string Role,
    bool IsAdmin,
    bool HasPassword,
    string? ExternalProvider,
    DateTimeOffset CreatedAt,
    int ActiveTokenCount
);

public sealed record UserManagementOverviewDto(
    IReadOnlyList<ManagedUserDto> Users,
    IReadOnlyList<AppRoleDefinition> AvailableRoles
);

public sealed record UpdateUserRoleRequest([Required, MaxLength(50)] string Role);
