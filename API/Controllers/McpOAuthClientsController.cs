using System.Security.Claims;
using App.API.Http;
using App.Core.Authentication;
using App.Core.Exceptions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace App.API.Controllers;

[ApiController]
[Route("account/oauth-clients")]
[Authorize]
public sealed class McpOAuthClientsController(IMcpOAuthService mcpOAuthService) : ControllerBase
{
    private Guid? TryGetCurrentUserId()
    {
        var raw = User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? User.FindFirst("sub")?.Value;
        return Guid.TryParse(raw, out var id) ? id : null;
    }

    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<McpOAuthClientDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> GetClients(CancellationToken cancellationToken)
    {
        var userId = TryGetCurrentUserId();
        if (userId is null)
        {
            return Unauthorized();
        }

        var clients = await mcpOAuthService.GetClientsForUserAsync(userId.Value, cancellationToken);
        return Ok(clients);
    }

    [HttpPost]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [ProducesResponseType(typeof(CreatedMcpOAuthClientDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> CreateClient(
        [FromBody] CreateMcpOAuthClientRequest request,
        CancellationToken cancellationToken
    )
    {
        var userId = TryGetCurrentUserId();
        if (userId is null)
        {
            return Unauthorized();
        }

        try
        {
            var created = await mcpOAuthService.CreateClientAsync(
                userId.Value,
                request,
                cancellationToken
            );
            return StatusCode(StatusCodes.Status201Created, created);
        }
        catch (DomainValidationException ex)
        {
            return BadRequest(
                new ProblemDetails
                {
                    Status = StatusCodes.Status400BadRequest,
                    Title = ex.Title,
                    Detail = ex.Message,
                }
            );
        }
        catch (NotFoundException ex)
        {
            return NotFound(
                new ProblemDetails
                {
                    Status = StatusCodes.Status404NotFound,
                    Title = "User not found",
                    Detail = ex.Message,
                }
            );
        }
    }

    [HttpPost("{id:guid}/revoke")]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [ProducesResponseType(typeof(McpOAuthClientDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> RevokeClient(Guid id, CancellationToken cancellationToken)
    {
        var userId = TryGetCurrentUserId();
        if (userId is null)
        {
            return Unauthorized();
        }

        try
        {
            var revoked = await mcpOAuthService.RevokeClientAsync(
                userId.Value,
                id,
                cancellationToken
            );
            if (revoked is null)
            {
                return NotFound(
                    new ProblemDetails
                    {
                        Status = StatusCodes.Status404NotFound,
                        Title = "OAuth client not found",
                        Detail = "MCP OAuth client was not found.",
                    }
                );
            }

            return Ok(revoked);
        }
        catch (ForbiddenException ex)
        {
            return StatusCode(
                StatusCodes.Status403Forbidden,
                new ProblemDetails
                {
                    Status = StatusCodes.Status403Forbidden,
                    Title = "Forbidden",
                    Detail = ex.Message,
                }
            );
        }
    }

    [HttpDelete("{id:guid}")]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeleteClient(Guid id, CancellationToken cancellationToken)
    {
        var userId = TryGetCurrentUserId();
        if (userId is null)
        {
            return Unauthorized();
        }

        try
        {
            var deleted = await mcpOAuthService.DeleteClientAsync(
                userId.Value,
                id,
                cancellationToken
            );
            if (!deleted)
            {
                return NotFound(
                    new ProblemDetails
                    {
                        Status = StatusCodes.Status404NotFound,
                        Title = "OAuth client not found",
                        Detail = "MCP OAuth client was not found.",
                    }
                );
            }

            return NoContent();
        }
        catch (ForbiddenException ex)
        {
            return StatusCode(
                StatusCodes.Status403Forbidden,
                new ProblemDetails
                {
                    Status = StatusCodes.Status403Forbidden,
                    Title = "Forbidden",
                    Detail = ex.Message,
                }
            );
        }
    }
}
