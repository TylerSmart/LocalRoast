using System.Security.Claims;
using App.Core.Exceptions;
using App.Core.Timers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace App.API.Controllers;

[ApiController]
[Route("kitchen-timers")]
[Authorize]
public sealed class KitchenTimersController(IKitchenTimerService kitchenTimerService)
    : ControllerBase
{
    private Guid? TryGetCurrentUserId()
    {
        var raw = User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? User.FindFirst("sub")?.Value;
        return Guid.TryParse(raw, out var id) ? id : null;
    }

    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<KitchenTimerDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetActiveTimers(CancellationToken cancellationToken)
    {
        var timers = await kitchenTimerService.GetActiveTimersAsync(cancellationToken);
        return Ok(timers);
    }

    [HttpPut]
    [ProducesResponseType(typeof(KitchenTimerDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> UpsertTimer(
        [FromBody] UpsertKitchenTimerRequest request,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var timer = await kitchenTimerService.UpsertTimerAsync(
                TryGetCurrentUserId(),
                request,
                cancellationToken
            );
            return Ok(timer);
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

    [HttpDelete("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeleteTimer(Guid id, CancellationToken cancellationToken)
    {
        var deleted = await kitchenTimerService.DeleteTimerAsync(id, cancellationToken);
        return deleted ? NoContent() : NotFound();
    }

    [HttpDelete("completed")]
    [ProducesResponseType(typeof(object), StatusCodes.Status200OK)]
    public async Task<IActionResult> ClearCompleted(CancellationToken cancellationToken)
    {
        var removedCount = await kitchenTimerService.ClearCompletedAsync(cancellationToken);
        return Ok(new { removedCount });
    }
}
