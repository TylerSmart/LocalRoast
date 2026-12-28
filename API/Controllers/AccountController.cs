using System.Security.Claims;
using App.API.Http;
using App.Core.Account;
using App.Core.Authentication;
using App.Core.Exceptions;
using App.Core.Maintenance;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.RateLimiting;

namespace App.API.Controllers;

[ApiController]
[Route("account")]
[Authorize]
public sealed class AccountController(IAccountService accountService) : ControllerBase
{
    private Guid? TryGetCurrentUserId()
    {
        var raw = User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? User.FindFirst("sub")?.Value;
        return Guid.TryParse(raw, out var id) ? id : null;
    }

    [HttpGet]
    [ProducesResponseType(typeof(AccountDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetAccount(CancellationToken cancellationToken)
    {
        var userId = TryGetCurrentUserId();
        if (userId is null)
        {
            return Unauthorized();
        }

        var account = await accountService.GetAccountAsync(userId.Value, cancellationToken);
        if (account is null)
        {
            return NotFound(
                new ProblemDetails
                {
                    Status = StatusCodes.Status404NotFound,
                    Title = "User not found",
                    Detail = "The authenticated user could not be found.",
                }
            );
        }

        return Ok(account);
    }

    [HttpPut("profile")]
    [EnableRateLimiting(RateLimitPolicies.AuthStrict)]
    [ProducesResponseType(typeof(AuthResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> UpdateProfile(
        [FromBody] UpdateProfileRequest request,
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
            var response = await accountService.UpdateProfileAsync(
                userId.Value,
                request,
                cancellationToken
            );
            return Ok(response);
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
        catch (ConflictException ex)
        {
            return Conflict(
                new ProblemDetails
                {
                    Status = StatusCodes.Status409Conflict,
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

    [HttpPut("password")]
    [EnableRateLimiting(RateLimitPolicies.AuthStrict)]
    [ProducesResponseType(typeof(AuthResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ChangePassword(
        [FromBody] ChangePasswordRequest request,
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
            var response = await accountService.ChangePasswordAsync(
                userId.Value,
                request,
                cancellationToken
            );
            return Ok(response);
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

    [HttpPut("theme")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdateThemeSettings(
        [FromBody] UpdateThemeSettingsRequest request,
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
            var saved = await accountService.UpdateThemeSettingsAsync(
                userId.Value,
                request,
                cancellationToken
            );
            return Ok(new { themeSettings = saved });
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

    [HttpPost("reset-data")]
    [Authorize(
        Policy = App.API
            .Authentication
            .AuthenticationServiceCollectionExtensions
            .AdminAuthorizationPolicy
    )]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [ProducesResponseType(typeof(ResetAppDataResultDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> ResetAppData(
        [FromServices] IAppDataMaintenanceService maintenanceService,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] ResetAppDataRequest? request = null,
        CancellationToken cancellationToken = default
    )
    {
        var userId = TryGetCurrentUserId();
        if (userId is null)
        {
            return Unauthorized();
        }

        var result = await maintenanceService.ResetAppDataAsync(request, cancellationToken);
        return Ok(result);
    }

    [HttpPost("backfill-recipe-times")]
    [Authorize(
        Policy = App.API
            .Authentication
            .AuthenticationServiceCollectionExtensions
            .AdminAuthorizationPolicy
    )]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [ProducesResponseType(typeof(BackfillRecipeTimesResultDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> BackfillRecipeTimes(
        [FromServices] IAppDataMaintenanceService maintenanceService,
        CancellationToken cancellationToken = default
    )
    {
        var userId = TryGetCurrentUserId();
        if (userId is null)
        {
            return Unauthorized();
        }

        var result = await maintenanceService.BackfillRecipeTimesAsync(cancellationToken);
        return Ok(result);
    }

    [HttpPost("backup/preview")]
    [Authorize(
        Policy = App.API
            .Authentication
            .AuthenticationServiceCollectionExtensions
            .AdminAuthorizationPolicy
    )]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(AppDataBackupHttpHelper.MaxBackupUploadBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = AppDataBackupHttpHelper.MaxBackupUploadBytes)]
    [ProducesResponseType(typeof(BackupArchivePreviewDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public Task<IActionResult> PreviewBackup(
        [FromServices] IAppDataMaintenanceService maintenanceService,
        IFormFile? file,
        CancellationToken cancellationToken = default
    )
    {
        var userId = TryGetCurrentUserId();
        if (userId is null)
        {
            return Task.FromResult<IActionResult>(Unauthorized());
        }

        return AppDataBackupHttpHelper.PreviewBackupAsync(
            this,
            maintenanceService,
            file,
            cancellationToken
        );
    }

    [HttpGet("backup/scheduled")]
    [Authorize(
        Policy = App.API
            .Authentication
            .AuthenticationServiceCollectionExtensions
            .AdminAuthorizationPolicy
    )]
    [ProducesResponseType(typeof(ScheduledBackupStatusDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetScheduledBackups(
        [FromServices] IScheduledBackupService scheduledBackupService,
        CancellationToken cancellationToken = default
    )
    {
        var status = await scheduledBackupService.GetStatusAsync(cancellationToken);
        return Ok(status);
    }

    [HttpPost("backup/scheduled/run")]
    [Authorize(
        Policy = App.API
            .Authentication
            .AuthenticationServiceCollectionExtensions
            .AdminAuthorizationPolicy
    )]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [ProducesResponseType(typeof(ScheduledBackupFileDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> RunScheduledBackupNow(
        [FromServices] IScheduledBackupService scheduledBackupService,
        CancellationToken cancellationToken = default
    )
    {
        var file = await scheduledBackupService.RunBackupNowAsync(cancellationToken);
        return Ok(file);
    }

    [HttpGet("backup/export")]
    [Authorize(
        Policy = App.API
            .Authentication
            .AuthenticationServiceCollectionExtensions
            .AdminAuthorizationPolicy
    )]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [Produces("application/zip")]
    [ProducesResponseType(typeof(FileStreamResult), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public Task<IActionResult> ExportBackup(
        [FromServices] IAppDataMaintenanceService maintenanceService,
        [FromQuery] bool includeMedia = true,
        CancellationToken cancellationToken = default
    )
    {
        var userId = TryGetCurrentUserId();
        if (userId is null)
        {
            return Task.FromResult<IActionResult>(Unauthorized());
        }

        return AppDataBackupHttpHelper.ExportBackupAsync(
            this,
            maintenanceService,
            includeMedia,
            cancellationToken
        );
    }

    [HttpPost("backup/import")]
    [Authorize(
        Policy = App.API
            .Authentication
            .AuthenticationServiceCollectionExtensions
            .AdminAuthorizationPolicy
    )]
    [EnableRateLimiting(RateLimitPolicies.SensitiveWrite)]
    [Consumes("multipart/form-data")]
    [RequestSizeLimit(AppDataBackupHttpHelper.MaxBackupUploadBytes)]
    [RequestFormLimits(MultipartBodyLengthLimit = AppDataBackupHttpHelper.MaxBackupUploadBytes)]
    [ProducesResponseType(typeof(ImportAppDataBackupResultDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public Task<IActionResult> ImportBackup(
        [FromServices] IAppDataMaintenanceService maintenanceService,
        IFormFile? file,
        CancellationToken cancellationToken = default
    )
    {
        var userId = TryGetCurrentUserId();
        if (userId is null)
        {
            return Task.FromResult<IActionResult>(Unauthorized());
        }

        return AppDataBackupHttpHelper.ImportBackupAsync(
            this,
            maintenanceService,
            file,
            userId,
            cancellationToken
        );
    }
}
