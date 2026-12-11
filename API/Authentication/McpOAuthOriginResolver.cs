namespace App.API.Authentication;

public static class McpOAuthOriginResolver
{
    public static string GetPublicOrigin(HttpContext context, IConfiguration configuration)
    {
        var configuredPublicUrl = configuration["App:PublicUrl"];
        if (!string.IsNullOrWhiteSpace(configuredPublicUrl))
        {
            return configuredPublicUrl.Trim().TrimEnd('/');
        }

        var pathBase = context.Request.PathBase.HasValue
            ? context.Request.PathBase.Value?.TrimEnd('/')
            : string.Empty;

        return $"{context.Request.Scheme}://{context.Request.Host}{pathBase}".TrimEnd('/');
    }
}
