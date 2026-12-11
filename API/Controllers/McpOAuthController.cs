using System.Security.Claims;
using System.Text;
using System.Text.Json;
using App.API.Http;
using App.Core.Authentication;
using App.Core.Exceptions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Net.Http.Headers;

namespace App.API.Controllers;

[ApiController]
[Route("oauth")]
public sealed class McpOAuthController(IMcpOAuthService mcpOAuthService) : ControllerBase
{
    private Guid? TryGetCurrentUserId()
    {
        var raw = User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? User.FindFirst("sub")?.Value;
        return Guid.TryParse(raw, out var id) ? id : null;
    }

    [HttpGet("authorize")]
    [AllowAnonymous]
    [ProducesResponseType(StatusCodes.Status302Found)]
    public IActionResult AuthorizeRedirect()
    {
        return Redirect($"/oauth/authorize{Request.QueryString}");
    }

    [HttpGet("authorize/context")]
    [Authorize]
    [EnableRateLimiting(RateLimitPolicies.AuthRead)]
    [ProducesResponseType(typeof(McpOAuthConsentContextDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetConsentContext(
        [FromQuery(Name = "client_id")] string? clientId,
        [FromQuery(Name = "redirect_uri")] string? redirectUri,
        [FromQuery(Name = "response_type")] string? responseType,
        [FromQuery(Name = "scope")] string? scope,
        [FromQuery(Name = "state")] string? state,
        [FromQuery(Name = "code_challenge")] string? codeChallenge,
        [FromQuery(Name = "code_challenge_method")] string? codeChallengeMethod,
        [FromQuery(Name = "resource")] string? resource,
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
            var context = await mcpOAuthService.GetConsentContextAsync(
                userId.Value,
                new McpOAuthAuthorizeRequest(
                    clientId,
                    redirectUri,
                    responseType,
                    scope,
                    state,
                    codeChallenge,
                    codeChallengeMethod,
                    resource
                ),
                cancellationToken
            );
            return Ok(context);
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
        catch (NotFoundException ex)
        {
            return NotFound(
                new ProblemDetails
                {
                    Status = StatusCodes.Status404NotFound,
                    Title = "Not found",
                    Detail = ex.Message,
                }
            );
        }
    }

    [HttpPost("authorize/decision")]
    [Authorize]
    [EnableRateLimiting(RateLimitPolicies.AuthStrict)]
    [ProducesResponseType(typeof(McpOAuthAuthorizeDecisionResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status403Forbidden)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> SubmitConsentDecision(
        [FromBody] McpOAuthAuthorizeDecisionRequest request,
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
            var decision = await mcpOAuthService.ProcessAuthorizeDecisionAsync(
                userId.Value,
                request,
                cancellationToken
            );
            return Ok(decision);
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
        catch (NotFoundException ex)
        {
            return NotFound(
                new ProblemDetails
                {
                    Status = StatusCodes.Status404NotFound,
                    Title = "Not found",
                    Detail = ex.Message,
                }
            );
        }
    }

    [HttpPost("register")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitPolicies.AuthStrict)]
    [ProducesResponseType(
        typeof(McpOAuthDynamicRegistrationResponse),
        StatusCodes.Status201Created
    )]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> RegisterDynamicClient(
        [FromBody] McpOAuthDynamicRegistrationRequest request,
        CancellationToken cancellationToken
    )
    {
        try
        {
            var registered = await mcpOAuthService.RegisterDynamicClientAsync(
                request,
                cancellationToken
            );
            return StatusCode(StatusCodes.Status201Created, registered);
        }
        catch (McpOAuthProtocolException ex)
        {
            return StatusCode(
                ex.StatusCode,
                new { error = ex.OAuthError, error_description = ex.ErrorDescription }
            );
        }
    }

    [HttpPost("token")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitPolicies.AuthStrict)]
    [ProducesResponseType(typeof(McpOAuthTokenResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Token(CancellationToken cancellationToken)
    {
        Response.Headers.CacheControl = "no-store";
        Response.Headers.Pragma = "no-cache";

        var (usedBasicAuth, basicError, basicClientId, basicClientSecret) =
            TryParseBasicAuthorization(Request.Headers[HeaderNames.Authorization]);
        if (basicError is not null)
        {
            Response.Headers.Append(HeaderNames.WWWAuthenticate, "Basic realm=\"OAuth\"");
            return StatusCode(
                StatusCodes.Status401Unauthorized,
                new { error = "invalid_client", error_description = basicError }
            );
        }

        var parameters = await ReadOAuthParametersAsync(cancellationToken);
        var bodyClientId = parameters.GetValueOrDefault("client_id");
        var bodyClientSecret = parameters.GetValueOrDefault("client_secret");

        if (
            usedBasicAuth
            && !string.IsNullOrWhiteSpace(bodyClientId)
            && !string.Equals(basicClientId, bodyClientId.Trim(), StringComparison.Ordinal)
        )
        {
            return BadRequest(
                new
                {
                    error = "invalid_request",
                    error_description = "Multiple conflicting client_id values provided.",
                }
            );
        }

        var effectiveClientId = usedBasicAuth ? basicClientId : bodyClientId;
        var effectiveClientSecret = usedBasicAuth
            ? (!string.IsNullOrEmpty(basicClientSecret) ? basicClientSecret : bodyClientSecret)
            : bodyClientSecret;

        try
        {
            var tokenResponse = await mcpOAuthService.ExchangeTokenAsync(
                new McpOAuthTokenExchangeRequest(
                    GrantType: parameters.GetValueOrDefault("grant_type"),
                    ClientId: effectiveClientId,
                    ClientSecret: effectiveClientSecret,
                    UsedBasicAuth: usedBasicAuth,
                    Code: parameters.GetValueOrDefault("code"),
                    RedirectUri: parameters.GetValueOrDefault("redirect_uri"),
                    CodeVerifier: parameters.GetValueOrDefault("code_verifier"),
                    RefreshToken: parameters.GetValueOrDefault("refresh_token"),
                    Scope: parameters.GetValueOrDefault("scope"),
                    Resource: parameters.GetValueOrDefault("resource")
                ),
                cancellationToken
            );

            return Ok(tokenResponse);
        }
        catch (McpOAuthProtocolException ex)
        {
            if (ex.StatusCode == StatusCodes.Status401Unauthorized && usedBasicAuth)
            {
                Response.Headers.Append(HeaderNames.WWWAuthenticate, "Basic realm=\"OAuth\"");
            }

            return StatusCode(
                ex.StatusCode,
                new { error = ex.OAuthError, error_description = ex.ErrorDescription }
            );
        }
    }

    [HttpPost("revoke")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitPolicies.AuthStrict)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Revoke(CancellationToken cancellationToken)
    {
        var (usedBasicAuth, basicError, basicClientId, basicClientSecret) =
            TryParseBasicAuthorization(Request.Headers[HeaderNames.Authorization]);
        if (basicError is not null)
        {
            Response.Headers.Append(HeaderNames.WWWAuthenticate, "Basic realm=\"OAuth\"");
            return StatusCode(
                StatusCodes.Status401Unauthorized,
                new { error = "invalid_client", error_description = basicError }
            );
        }

        var parameters = await ReadOAuthParametersAsync(cancellationToken);
        var effectiveClientId = usedBasicAuth
            ? basicClientId
            : parameters.GetValueOrDefault("client_id");
        var effectiveClientSecret = usedBasicAuth
            ? basicClientSecret
            : parameters.GetValueOrDefault("client_secret");

        try
        {
            await mcpOAuthService.RevokeTokenAsync(
                parameters.GetValueOrDefault("token"),
                effectiveClientId,
                effectiveClientSecret,
                cancellationToken
            );
            return Ok();
        }
        catch (McpOAuthProtocolException ex)
        {
            if (ex.StatusCode == StatusCodes.Status401Unauthorized && usedBasicAuth)
            {
                Response.Headers.Append(HeaderNames.WWWAuthenticate, "Basic realm=\"OAuth\"");
            }

            return StatusCode(
                ex.StatusCode,
                new { error = ex.OAuthError, error_description = ex.ErrorDescription }
            );
        }
    }

    [HttpGet("userinfo")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitPolicies.AuthRead)]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> UserInfo(CancellationToken cancellationToken)
    {
        string? authHeader = Request.Headers[HeaderNames.Authorization];
        if (
            string.IsNullOrWhiteSpace(authHeader)
            || !authHeader.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)
        )
        {
            Response.Headers.Append(HeaderNames.WWWAuthenticate, "Bearer");
            return Unauthorized();
        }

        var token = authHeader["Bearer ".Length..].Trim();
        var validated = await mcpOAuthService.ValidateAndTouchAccessTokenAsync(
            token,
            cancellationToken
        );
        if (validated is null)
        {
            Response.Headers.Append(HeaderNames.WWWAuthenticate, "Bearer error=\"invalid_token\"");
            return Unauthorized();
        }

        return Ok(
            new
            {
                sub = validated.UserId.ToString(),
                email = validated.Email,
                email_verified = true,
                name = validated.Username,
                preferred_username = validated.Username,
            }
        );
    }

    private async Task<Dictionary<string, string?>> ReadOAuthParametersAsync(
        CancellationToken cancellationToken
    )
    {
        var result = new Dictionary<string, string?>(StringComparer.Ordinal);

        if (Request.HasFormContentType)
        {
            var form = await Request.ReadFormAsync(cancellationToken);
            foreach (var pair in form)
            {
                result[pair.Key] = pair.Value.ToString();
            }

            return result;
        }

        if (
            Request.ContentLength is > 0
            && Request.ContentType is not null
            && Request.ContentType.Contains("application/json", StringComparison.OrdinalIgnoreCase)
        )
        {
            try
            {
                using var doc = await JsonDocument.ParseAsync(
                    Request.Body,
                    cancellationToken: cancellationToken
                );
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    foreach (var prop in doc.RootElement.EnumerateObject())
                    {
                        if (prop.Value.ValueKind == JsonValueKind.String)
                        {
                            result[prop.Name] = prop.Value.GetString();
                        }
                    }
                }
            }
            catch (JsonException)
            {
                // Ignore malformed JSON and let token service validate missing grant_type
            }
        }

        return result;
    }

    private static (
        bool UsedBasicAuth,
        string? Error,
        string? ClientId,
        string? ClientSecret
    ) TryParseBasicAuthorization(string? authorizationHeader)
    {
        if (
            string.IsNullOrWhiteSpace(authorizationHeader)
            || !authorizationHeader.StartsWith("Basic ", StringComparison.OrdinalIgnoreCase)
        )
        {
            return (false, null, null, null);
        }

        var encoded = authorizationHeader["Basic ".Length..].Trim();
        if (string.IsNullOrEmpty(encoded))
        {
            return (true, "Malformed Basic authorization header.", null, null);
        }

        try
        {
            var decoded = Encoding.UTF8.GetString(Convert.FromBase64String(encoded));
            var separatorIndex = decoded.IndexOf(':');
            if (separatorIndex < 0)
            {
                return (true, "Malformed Basic authorization credentials.", null, null);
            }

            var rawClientId = decoded[..separatorIndex];
            var rawClientSecret = decoded[(separatorIndex + 1)..];
            return (
                true,
                null,
                Uri.UnescapeDataString(rawClientId),
                Uri.UnescapeDataString(rawClientSecret)
            );
        }
        catch (FormatException)
        {
            return (true, "Invalid Base64 in Basic authorization header.", null, null);
        }
    }
}
