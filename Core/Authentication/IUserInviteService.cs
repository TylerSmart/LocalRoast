namespace App.Core.Authentication;

public interface IUserInviteService
{
    Task<IReadOnlyList<UserInviteDto>> GetInvitesAsync(
        Guid adminUserId,
        CancellationToken cancellationToken = default
    );

    Task<CreatedUserInviteDto> CreateInviteAsync(
        Guid adminUserId,
        CreateUserInviteRequest request,
        CancellationToken cancellationToken = default
    );

    Task<UserInviteDto?> RevokeInviteAsync(
        Guid adminUserId,
        Guid inviteId,
        CancellationToken cancellationToken = default
    );

    Task<bool> DeleteInviteAsync(
        Guid adminUserId,
        Guid inviteId,
        CancellationToken cancellationToken = default
    );
}
