namespace App.API.Authentication;

public static class McpOAuthEndpointRouteBuilderExtensions
{
    private static readonly string[] SupportedScopes =
    [
        "mcp:tools",
        "openid",
        "profile",
        "email",
        "offline_access",
    ];
    private static readonly string[] BearerMethods = ["header"];
    private static readonly string[] ResponseTypes = ["code"];
    private static readonly string[] ResponseModes = ["query"];
    private static readonly string[] GrantTypes = ["authorization_code", "refresh_token"];
    private static readonly string[] TokenAuthMethods =
    [
        "client_secret_basic",
        "client_secret_post",
        "none",
    ];
    private static readonly string[] CodeChallengeMethods = ["S256"];

    public static IEndpointRouteBuilder MapMcpOAuthDiscoveryEndpoints(
        this IEndpointRouteBuilder endpoints
    )
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints
            .MapGet(
                "/.well-known/oauth-protected-resource",
                (HttpContext context, IConfiguration configuration) =>
                    BuildProtectedResourceMetadata(context, configuration)
            )
            .AllowAnonymous()
            .ExcludeFromDescription();

        endpoints
            .MapGet(
                "/.well-known/oauth-protected-resource/api/mcp",
                (HttpContext context, IConfiguration configuration) =>
                    BuildProtectedResourceMetadata(context, configuration)
            )
            .AllowAnonymous()
            .ExcludeFromDescription();

        endpoints
            .MapGet(
                "/.well-known/oauth-authorization-server",
                (HttpContext context, IConfiguration configuration) =>
                    BuildAuthorizationServerMetadata(context, configuration)
            )
            .AllowAnonymous()
            .ExcludeFromDescription();

        endpoints
            .MapGet(
                "/.well-known/openid-configuration",
                (HttpContext context, IConfiguration configuration) =>
                    BuildAuthorizationServerMetadata(context, configuration)
            )
            .AllowAnonymous()
            .ExcludeFromDescription();

        endpoints
            .MapFallback("/.well-known/{**unmatched}", () => Results.NotFound())
            .AllowAnonymous()
            .ExcludeFromDescription();

        return endpoints;
    }

    private static IResult BuildProtectedResourceMetadata(
        HttpContext context,
        IConfiguration configuration
    )
    {
        var origin = McpOAuthOriginResolver.GetPublicOrigin(context, configuration);
        var appName = configuration["App:Name"] ?? "App";

        return Results.Ok(
            new
            {
                resource = $"{origin}/api/mcp",
                authorization_servers = new[] { origin },
                scopes_supported = SupportedScopes,
                bearer_methods_supported = BearerMethods,
                resource_name = $"{appName} MCP Server",
            }
        );
    }

    private static IResult BuildAuthorizationServerMetadata(
        HttpContext context,
        IConfiguration configuration
    )
    {
        var origin = McpOAuthOriginResolver.GetPublicOrigin(context, configuration);

        return Results.Ok(
            new
            {
                issuer = origin,
                authorization_endpoint = $"{origin}/oauth/authorize",
                token_endpoint = $"{origin}/api/oauth/token",
                registration_endpoint = $"{origin}/api/oauth/register",
                revocation_endpoint = $"{origin}/api/oauth/revoke",
                userinfo_endpoint = $"{origin}/api/oauth/userinfo",
                scopes_supported = SupportedScopes,
                response_types_supported = ResponseTypes,
                response_modes_supported = ResponseModes,
                grant_types_supported = GrantTypes,
                token_endpoint_auth_methods_supported = TokenAuthMethods,
                code_challenge_methods_supported = CodeChallengeMethods,
            }
        );
    }
}
