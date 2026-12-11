using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace App.Core.Authentication;

public sealed class McpOAuthProtocolException(
    string oauthError,
    string errorDescription,
    int statusCode = 400
) : Exception(errorDescription)
{
    public string OAuthError { get; } = oauthError;

    public string ErrorDescription { get; } = errorDescription;

    public int StatusCode { get; } = statusCode;
}

public sealed record McpOAuthClientDto(
    Guid Id,
    string Name,
    string ClientId,
    string? ClientSecretPrefix,
    IReadOnlyList<string> RedirectUris,
    DateTimeOffset CreatedAt,
    DateTimeOffset? LastUsedAt,
    DateTimeOffset? RevokedAt,
    bool IsActive,
    int ActiveSessionCount
)
{
    public bool IsRevoked => RevokedAt is not null;
}

public sealed record CreateMcpOAuthClientRequest(
    [Required, MinLength(2), MaxLength(100)] string Name,
    IReadOnlyList<string>? RedirectUris = null
);

public sealed record CreatedMcpOAuthClientDto(McpOAuthClientDto Client, string ClientSecret);

public sealed record McpOAuthAuthorizeRequest(
    string? ClientId,
    string? RedirectUri,
    string? ResponseType,
    string? Scope,
    string? State,
    string? CodeChallenge,
    string? CodeChallengeMethod,
    string? Resource
);

public sealed record McpOAuthConsentContextDto(
    string ClientId,
    string ClientName,
    bool IsDynamicClient,
    string RedirectUri,
    string RedirectHost,
    IReadOnlyList<string> RequestedScopes,
    string Username,
    string Email
);

public sealed record McpOAuthAuthorizeDecisionRequest(
    [Required] string ClientId,
    [Required] string RedirectUri,
    [Required] string ResponseType,
    string? Scope,
    string? State,
    string? CodeChallenge,
    string? CodeChallengeMethod,
    string? Resource,
    bool Approve
);

public sealed record McpOAuthAuthorizeDecisionResponse(string RedirectUrl);

public sealed record McpOAuthDynamicRegistrationRequest(
    [property: JsonPropertyName("client_name")] string? ClientName,
    [property: JsonPropertyName("redirect_uris")] IReadOnlyList<string>? RedirectUris,
    [property: JsonPropertyName("grant_types")] IReadOnlyList<string>? GrantTypes,
    [property: JsonPropertyName("response_types")] IReadOnlyList<string>? ResponseTypes,
    [property: JsonPropertyName("token_endpoint_auth_method")] string? TokenEndpointAuthMethod,
    [property: JsonPropertyName("scope")] string? Scope
);

public sealed record McpOAuthDynamicRegistrationResponse(
    [property: JsonPropertyName("client_id")] string ClientId,
    [property: JsonPropertyName("client_secret")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        string? ClientSecret,
    [property: JsonPropertyName("client_id_issued_at")] long ClientIdIssuedAt,
    [property: JsonPropertyName("client_secret_expires_at")]
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        long? ClientSecretExpiresAt,
    [property: JsonPropertyName("client_name")] string ClientName,
    [property: JsonPropertyName("redirect_uris")] IReadOnlyList<string> RedirectUris,
    [property: JsonPropertyName("grant_types")] IReadOnlyList<string> GrantTypes,
    [property: JsonPropertyName("response_types")] IReadOnlyList<string> ResponseTypes,
    [property: JsonPropertyName("token_endpoint_auth_method")] string TokenEndpointAuthMethod
);

public sealed record McpOAuthTokenExchangeRequest(
    string? GrantType,
    string? ClientId,
    string? ClientSecret,
    bool UsedBasicAuth,
    string? Code,
    string? RedirectUri,
    string? CodeVerifier,
    string? RefreshToken,
    string? Scope,
    string? Resource
);

public sealed record McpOAuthTokenResponse(
    [property: JsonPropertyName("access_token")] string AccessToken,
    [property: JsonPropertyName("token_type")] string TokenType,
    [property: JsonPropertyName("expires_in")] int ExpiresIn,
    [property: JsonPropertyName("refresh_token")] string RefreshToken,
    [property: JsonPropertyName("scope")] string Scope
);

public sealed record ValidatedMcpOAuthUser(
    Guid TokenId,
    Guid OAuthClientId,
    string ClientId,
    Guid UserId,
    string Email,
    string Username,
    bool IsAdmin = false,
    string Role = AppRoles.User,
    string Scope = "mcp:tools"
);
