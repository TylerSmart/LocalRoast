using App.Core.Recipes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace App.API.Controllers;

[ApiController]
[Route("cook-logs")]
[Authorize]
public sealed class CookJournalController(ICookLogService cookLogService) : ControllerBase
{
    [HttpGet("recent")]
    [ProducesResponseType(typeof(CookJournalPagedResultDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetRecentJournal(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        [FromQuery] string? search = null,
        [FromQuery] int? minRating = null,
        [FromQuery] bool withNotesOnly = false,
        [FromQuery] bool withPhotosOnly = false,
        CancellationToken cancellationToken = default
    )
    {
        var result = await cookLogService.GetRecentCookJournalAsync(
            page,
            pageSize,
            search,
            minRating,
            withNotesOnly,
            withPhotosOnly,
            cancellationToken
        );
        return Ok(result);
    }
}
