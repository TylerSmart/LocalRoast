using System.Security.Claims;
using App.API.Http;
using App.Core.Exceptions;
using App.Core.Notifications;
using App.Core.Push;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace App.API.Controllers;

[ApiController]
[Route("push")]
[Authorize]
public sealed class PushNotificationsController(
    IPushNotificationService pushNotificationService,
    INotificationService? notificationService = null
) : ControllerBase
{
    private Guid? TryGetCurrentUserId()
    {
        var raw = User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? User.FindFirst("sub")?.Value;
        return Guid.TryParse(raw, out var id) ? id : null;
    }

    [HttpGet("config")]
    [ProducesResponseType(typeof(PushConfigDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> GetConfig(CancellationToken cancellationToken)
    {
        var config = await pushNotificationService.GetConfigAsync(cancellationToken);
        return Ok(config);
    }

    [HttpGet("subscriptions")]
    [ProducesResponseType(typeof(IReadOnlyList<PushSubscriptionDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> GetSubscriptions(CancellationToken cancellationToken)
    {
        var userId = TryGetCurrentUserId();
        if (userId is null)
        {
            return Unauthorized();
        }

        var subscriptions = await pushNotificationService.GetUserSubscriptionsAsync(
            userId.Value,
            cancellationToken
        );
        return Ok(subscriptions);
    }

    [HttpPost("subscriptions")]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [ProducesResponseType(typeof(PushSubscriptionDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Subscribe(
        [FromBody] RegisterPushSubscriptionRequest request,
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
            var subscription = await pushNotificationService.SubscribeAsync(
                userId.Value,
                request,
                cancellationToken
            );
            return Ok(subscription);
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
    }

    [HttpPut("subscriptions/{id:guid}")]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [ProducesResponseType(typeof(PushSubscriptionDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdateSubscription(
        Guid id,
        [FromBody] UpdatePushSubscriptionRequest request,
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
            var updated = await pushNotificationService.UpdateSubscriptionAsync(
                userId.Value,
                id,
                request,
                cancellationToken
            );
            if (updated is null)
            {
                return NotFound(
                    new ProblemDetails
                    {
                        Status = StatusCodes.Status404NotFound,
                        Title = "Push subscription not found",
                        Detail = "The specified push subscription could not be found.",
                    }
                );
            }

            return Ok(updated);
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

    [HttpPost("subscriptions/unsubscribe")]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> UnsubscribeByEndpoint(
        [FromBody] UnsubscribePushRequest request,
        CancellationToken cancellationToken
    )
    {
        var userId = TryGetCurrentUserId();
        if (userId is null)
        {
            return Unauthorized();
        }

        await pushNotificationService.UnsubscribeByEndpointAsync(
            userId.Value,
            request.Endpoint,
            cancellationToken
        );
        return NoContent();
    }

    [HttpDelete("subscriptions/{id:guid}")]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeleteSubscription(
        Guid id,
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
            var deleted = await pushNotificationService.DeleteSubscriptionAsync(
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
                        Title = "Push subscription not found",
                        Detail = "The specified push subscription could not be found.",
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

    [HttpPost("test")]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [ProducesResponseType(typeof(PushDispatchResultDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> SendTestNotification(
        [FromQuery] Guid? subscriptionId = null,
        CancellationToken cancellationToken = default
    )
    {
        var userId = TryGetCurrentUserId();
        if (userId is null)
        {
            return Unauthorized();
        }

        try
        {
            var result = await pushNotificationService.SendTestToUserAsync(
                userId.Value,
                subscriptionId,
                cancellationToken
            );
            if (result.SuccessCount > 0 && notificationService is not null)
            {
                await notificationService.NotifyAsync(
                    new CreateNotificationInput(
                        userId.Value,
                        NotificationType.General,
                        "Push test delivered",
                        "Web Push delivery succeeded for your subscribed device.",
                        BridgeToWebPush: false
                    ),
                    cancellationToken
                );
            }
            return Ok(result);
        }
        catch (NotFoundException ex)
        {
            return NotFound(
                new ProblemDetails
                {
                    Status = StatusCodes.Status404NotFound,
                    Title = "Push subscription not found",
                    Detail = ex.Message,
                }
            );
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
