using System.Net;
using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace App.API.Http;

public sealed class RateLimitingOptions
{
    public const string SectionName = "RateLimiting";

    public bool Enabled { get; set; } = true;

    public bool TrustPrivateProxyNetworks { get; set; } = true;

    public int GlobalApiPermitLimit { get; set; } = 300;

    public int GlobalApiWindowSeconds { get; set; } = 60;

    public int AuthPermitLimit { get; set; } = 10;

    public int AuthWindowSeconds { get; set; } = 60;

    public int AuthReadPermitLimit { get; set; } = 30;

    public int AuthReadWindowSeconds { get; set; } = 60;

    public int McpPermitLimit { get; set; } = 120;

    public int McpWindowSeconds { get; set; } = 60;

    public int TelemetryIngestPermitLimit { get; set; } = 120;

    public int TelemetryIngestWindowSeconds { get; set; } = 60;

    public int SensitiveWritePermitLimit { get; set; } = 30;

    public int SensitiveWriteWindowSeconds { get; set; } = 60;
}

public static class RateLimitPolicies
{
    public const string AuthStrict = "auth-strict";
    public const string AuthRead = "auth-read";
    public const string Mcp = "mcp";
    public const string TelemetryIngest = "telemetry-ingest";
    public const string SensitiveWrite = "sensitive-write";
}

public static class RateLimitingExtensions
{
    private static readonly string[] PrivateProxyCidrs =
    [
        "127.0.0.0/8",
        "10.0.0.0/8",
        "172.16.0.0/12",
        "192.168.0.0/16",
        "::1/128",
        "fc00::/7",
        "fe80::/10",
        "::ffff:127.0.0.0/104",
        "::ffff:10.0.0.0/104",
        "::ffff:172.16.0.0/108",
        "::ffff:192.168.0.0/112",
    ];

    public static IServiceCollection AddAppForwardedHeaders(
        this IServiceCollection services,
        IConfiguration configuration
    )
    {
        var rateLimitingOptions =
            configuration.GetSection(RateLimitingOptions.SectionName).Get<RateLimitingOptions>()
            ?? new RateLimitingOptions();

        services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders =
                ForwardedHeaders.XForwardedFor
                | ForwardedHeaders.XForwardedProto
                | ForwardedHeaders.XForwardedHost;
            options.ForwardLimit = 2;

            if (rateLimitingOptions.TrustPrivateProxyNetworks)
            {
                foreach (var cidr in PrivateProxyCidrs)
                {
                    options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(cidr));
                }
            }
        });

        return services;
    }

    public static IServiceCollection AddAppRateLimiting(
        this IServiceCollection services,
        IConfiguration configuration
    )
    {
        var options =
            configuration.GetSection(RateLimitingOptions.SectionName).Get<RateLimitingOptions>()
            ?? new RateLimitingOptions();

        services.Configure<RateLimitingOptions>(
            configuration.GetSection(RateLimitingOptions.SectionName)
        );

        services.AddRateLimiter(limiterOptions =>
        {
            limiterOptions.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            limiterOptions.OnRejected = async (context, cancellationToken) =>
            {
                var retryAfterSeconds = context.Lease.TryGetMetadata(
                    MetadataName.RetryAfter,
                    out var retryAfter
                )
                    ? Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds))
                    : 60;

                context.HttpContext.Response.Headers.RetryAfter = retryAfterSeconds.ToString(
                    System.Globalization.CultureInfo.InvariantCulture
                );
                context.HttpContext.Response.ContentType = "application/problem+json";

                var problem = new ProblemDetails
                {
                    Status = StatusCodes.Status429TooManyRequests,
                    Title = "Too many requests",
                    Detail = "Too many requests. Please wait a moment before trying again.",
                };

                await context.HttpContext.Response.WriteAsJsonAsync(problem, cancellationToken);
            };

            limiterOptions.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(
                httpContext =>
                {
                    if (!options.Enabled)
                    {
                        return RateLimitPartition.GetNoLimiter("disabled");
                    }

                    var path = httpContext.Request.Path;
                    if (
                        (
                            !path.StartsWithSegments("/api")
                            && !path.Equals("/version", StringComparison.OrdinalIgnoreCase)
                        ) || path.StartsWithSegments("/api/hubs")
                    )
                    {
                        return RateLimitPartition.GetNoLimiter("unthrottled");
                    }

                    var userId =
                        httpContext.User.FindFirst(ClaimTypes.NameIdentifier)?.Value
                        ?? httpContext.User.FindFirst("sub")?.Value;
                    var partitionKey = !string.IsNullOrWhiteSpace(userId)
                        ? $"user:{userId}"
                        : $"ip:{ResolveClientIpPartitionKey(httpContext, options.TrustPrivateProxyNetworks)}";

                    return RateLimitPartition.GetFixedWindowLimiter(
                        partitionKey,
                        _ => new FixedWindowRateLimiterOptions
                        {
                            PermitLimit = Math.Max(1, options.GlobalApiPermitLimit),
                            Window = TimeSpan.FromSeconds(
                                Math.Max(1, options.GlobalApiWindowSeconds)
                            ),
                            QueueLimit = 0,
                            AutoReplenishment = true,
                        }
                    );
                }
            );

            AddIpFixedWindowPolicy(
                limiterOptions,
                RateLimitPolicies.AuthStrict,
                options.Enabled,
                options.TrustPrivateProxyNetworks,
                options.AuthPermitLimit,
                options.AuthWindowSeconds
            );

            AddIpFixedWindowPolicy(
                limiterOptions,
                RateLimitPolicies.AuthRead,
                options.Enabled,
                options.TrustPrivateProxyNetworks,
                options.AuthReadPermitLimit,
                options.AuthReadWindowSeconds
            );

            AddIpFixedWindowPolicy(
                limiterOptions,
                RateLimitPolicies.Mcp,
                options.Enabled,
                options.TrustPrivateProxyNetworks,
                options.McpPermitLimit,
                options.McpWindowSeconds
            );

            AddIpFixedWindowPolicy(
                limiterOptions,
                RateLimitPolicies.TelemetryIngest,
                options.Enabled,
                options.TrustPrivateProxyNetworks,
                options.TelemetryIngestPermitLimit,
                options.TelemetryIngestWindowSeconds
            );

            AddUserOrIpFixedWindowPolicy(
                limiterOptions,
                RateLimitPolicies.SensitiveWrite,
                options.Enabled,
                options.TrustPrivateProxyNetworks,
                options.SensitiveWritePermitLimit,
                options.SensitiveWriteWindowSeconds
            );
        });

        return services;
    }

    private static void AddUserOrIpFixedWindowPolicy(
        RateLimiterOptions limiterOptions,
        string policyName,
        bool enabled,
        bool trustPrivateProxyNetworks,
        int permitLimit,
        int windowSeconds
    )
    {
        limiterOptions.AddPolicy(
            policyName,
            httpContext =>
            {
                if (!enabled)
                {
                    return RateLimitPartition.GetNoLimiter("disabled");
                }

                var userId =
                    httpContext.User.FindFirst(ClaimTypes.NameIdentifier)?.Value
                    ?? httpContext.User.FindFirst("sub")?.Value;
                var partitionKey = !string.IsNullOrWhiteSpace(userId)
                    ? $"user:{userId}"
                    : $"ip:{ResolveClientIpPartitionKey(httpContext, trustPrivateProxyNetworks)}";

                return RateLimitPartition.GetFixedWindowLimiter(
                    partitionKey,
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = Math.Max(1, permitLimit),
                        Window = TimeSpan.FromSeconds(Math.Max(1, windowSeconds)),
                        QueueLimit = 0,
                        AutoReplenishment = true,
                    }
                );
            }
        );
    }

    private static void AddIpFixedWindowPolicy(
        RateLimiterOptions limiterOptions,
        string policyName,
        bool enabled,
        bool trustPrivateProxyNetworks,
        int permitLimit,
        int windowSeconds
    )
    {
        limiterOptions.AddPolicy(
            policyName,
            httpContext =>
            {
                if (!enabled)
                {
                    return RateLimitPartition.GetNoLimiter("disabled");
                }

                var clientIp = ResolveClientIpPartitionKey(httpContext, trustPrivateProxyNetworks);
                return RateLimitPartition.GetFixedWindowLimiter(
                    clientIp,
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = Math.Max(1, permitLimit),
                        Window = TimeSpan.FromSeconds(Math.Max(1, windowSeconds)),
                        QueueLimit = 0,
                        AutoReplenishment = true,
                    }
                );
            }
        );
    }

    internal static string ResolveClientIpPartitionKey(
        HttpContext context,
        bool trustPrivateProxyNetworks
    )
    {
        var remoteIp = context.Connection.RemoteIpAddress;
        if (remoteIp is not null)
        {
            var normalized = remoteIp.IsIPv4MappedToIPv6 ? remoteIp.MapToIPv4() : remoteIp;
            return normalized.ToString();
        }

        if (
            trustPrivateProxyNetworks
            && context.Request.Headers.TryGetValue("X-Forwarded-For", out var xffValues)
        )
        {
            var rawFirst = xffValues.ToString().Split(',', StringSplitOptions.TrimEntries)[0];
            if (IPAddress.TryParse(rawFirst, out var parsedIp))
            {
                var normalized = parsedIp.IsIPv4MappedToIPv6 ? parsedIp.MapToIPv4() : parsedIp;
                return normalized.ToString();
            }
        }

        return "unknown";
    }
}
