namespace App.Core.Authentication;

public interface IMcpOAuthService
{
    Task<IReadOnlyList<McpOAuthClientDto>> GetClientsForUserAsync(
        Guid userId,
        CancellationToken cancellationToken = default
    );

    Task<CreatedMcpOAuthClientDto> CreateClientAsync(
        Guid userId,
        CreateMcpOAuthClientRequest request,
        CancellationToken cancellationToken = default
    );

    Task<McpOAuthClientDto?> RevokeClientAsync(
        Guid userId,
        Guid id,
        CancellationToken cancellationToken = default
    );

    Task<bool> DeleteClientAsync(
        Guid userId,
        Guid id,
        CancellationToken cancellationToken = default
    );

    Task<McpOAuthConsentContextDto> GetConsentContextAsync(
        Guid userId,
        McpOAuthAuthorizeRequest request,
        CancellationToken cancellationToken = default
    );

    Task<McpOAuthAuthorizeDecisionResponse> ProcessAuthorizeDecisionAsync(
        Guid userId,
        McpOAuthAuthorizeDecisionRequest request,
        CancellationToken cancellationToken = default
    );

    Task<McpOAuthDynamicRegistrationResponse> RegisterDynamicClientAsync(
        McpOAuthDynamicRegistrationRequest request,
        CancellationToken cancellationToken = default
    );

    Task<McpOAuthTokenResponse> ExchangeTokenAsync(
        McpOAuthTokenExchangeRequest request,
        CancellationToken cancellationToken = default
    );

    Task RevokeTokenAsync(
        string? token,
        string? clientId,
        string? clientSecret,
        CancellationToken cancellationToken = default
    );

    Task<ValidatedMcpOAuthUser?> ValidateAndTouchAccessTokenAsync(
        string plaintextAccessToken,
        CancellationToken cancellationToken = default
    );
}
