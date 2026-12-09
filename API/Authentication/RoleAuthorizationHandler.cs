using System.Security.Claims;
using App.Core.Authentication;
using App.Data;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;

namespace App.API.Authentication;

public sealed class RoleRequirement(params string[] allowedRoles) : IAuthorizationRequirement
{
    public IReadOnlyList<string> AllowedRoles { get; } = allowedRoles;
}

public sealed class RoleAuthorizationHandler(IServiceScopeFactory scopeFactory)
    : AuthorizationHandler<RoleRequirement>
{
    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        RoleRequirement requirement
    )
    {
        if (context.User.Identity?.IsAuthenticated != true)
        {
            return;
        }

        var userIdClaim =
            context.User.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? context.User.FindFirstValue("sub");

        if (!Guid.TryParse(userIdClaim, out var userId))
        {
            return;
        }

        await using var scope = scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var user = await db
            .Users.AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new { u.IsAdmin, u.Role })
            .FirstOrDefaultAsync();

        if (user is null)
        {
            return;
        }

        var effectiveRole =
            user.IsAdmin
            && (
                string.IsNullOrWhiteSpace(user.Role)
                || string.Equals(user.Role, AppRoles.User, StringComparison.OrdinalIgnoreCase)
            )
                ? AppRoles.Admin
                : (string.IsNullOrWhiteSpace(user.Role) ? AppRoles.User : user.Role);

        if (
            requirement.AllowedRoles.Any(r =>
                string.Equals(r, effectiveRole, StringComparison.OrdinalIgnoreCase)
                || (
                    user.IsAdmin
                    && string.Equals(r, AppRoles.Admin, StringComparison.OrdinalIgnoreCase)
                )
            )
        )
        {
            context.Succeed(requirement);
        }
    }
}
