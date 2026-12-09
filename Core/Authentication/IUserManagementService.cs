namespace App.Core.Authentication;

public interface IUserDeletionHandler
{
    Task PrepareForUserDeletionAsync(
        Guid actorAdminUserId,
        Guid targetUserId,
        CancellationToken cancellationToken = default
    );
}

public interface IUserManagementService
{
    Task<UserManagementOverviewDto> GetOverviewAsync(
        Guid actorUserId,
        CancellationToken cancellationToken = default
    );

    Task<ManagedUserDto> UpdateUserRoleAsync(
        Guid actorUserId,
        Guid targetUserId,
        UpdateUserRoleRequest request,
        CancellationToken cancellationToken = default
    );

    Task<bool> DeleteUserAsync(
        Guid actorUserId,
        Guid targetUserId,
        CancellationToken cancellationToken = default
    );
}
