using System.Text.Json.Serialization;
using App.API.Authentication;
using App.API.Hosting;
using App.API.Http;
using App.API.Hubs;
using App.API.Mcp;
using App.Core;
using App.Core.Authentication;
using App.Core.Ingestion;
using App.Core.Shopping;
using App.Core.Timers;
using App.Data;
using App.Data.Services;
using App.Infrastructure;
using App.Infrastructure.Media;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.FileProviders;
using Microsoft.OpenApi;
using Scalar.AspNetCore;
using Serilog;
using Serilog.Events;
using TylerSmart.Lenser.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

ApiBuildVersion.Initialize(builder.Configuration["App:Version"]);

builder.Host.UseSerilog(
    (context, services, configuration) =>
        configuration
            .ReadFrom.Configuration(context.Configuration)
            .ReadFrom.Services(services)
            .Enrich.FromLogContext()
);

builder.Services.AddProblemDetails();

builder.Services.AddControllers();

var allowedCorsOrigins = builder
    .Configuration.GetSection("Cors:AllowedOrigins")
    .GetChildren()
    .Select(c => c.Value)
    .Where(v => !string.IsNullOrWhiteSpace(v))
    .Select(v => v!.Trim().TrimEnd('/'))
    .ToHashSet(StringComparer.OrdinalIgnoreCase);

builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
    {
        policy
            .SetIsOriginAllowed(origin =>
            {
                var normalizedOrigin = origin.TrimEnd('/');
                if (allowedCorsOrigins.Contains(normalizedOrigin))
                {
                    return true;
                }

                if (
                    (
                        builder.Environment.IsDevelopment()
                        || builder.Environment.IsEnvironment("Testing")
                    ) && Uri.TryCreate(origin, UriKind.Absolute, out var uri)
                )
                {
                    return DevCorsOriginValidator.IsAllowedDevelopmentOrigin(uri);
                }

                return false;
            })
            .AllowAnyHeader()
            .AllowAnyMethod()
            .AllowCredentials();
    });
});

var openApiEnabled =
    builder.Configuration.GetValue<bool?>("OpenApi:Enabled")
    ?? (builder.Environment.IsDevelopment() || builder.Environment.IsEnvironment("Testing"));

if (openApiEnabled)
{
    builder.Services.AddOpenApi(
        "v1",
        options =>
        {
            options.AddDocumentTransformer(
                (document, context, cancellationToken) =>
                {
                    document.Info.Title = builder.Configuration["App:Name"] ?? "App";
                    document.Info.Version = "v1";
                    document.Servers = [new OpenApiServer { Url = "/api" }];
                    document.Components ??= new OpenApiComponents();
                    document.Components.SecuritySchemes = new Dictionary<
                        string,
                        IOpenApiSecurityScheme
                    >
                    {
                        ["Bearer"] = new OpenApiSecurityScheme
                        {
                            Type = SecuritySchemeType.Http,
                            Scheme = "bearer",
                            BearerFormat = "JWT",
                            Description =
                                "JWT Authorization header using the Bearer scheme. Enter your JWT token to authorize requests across all endpoints.",
                        },
                    };

                    var oidcOptions = builder
                        .Configuration.GetSection(OidcOptions.SectionName)
                        .Get<OidcOptions>();

                    if (oidcOptions?.Enabled == true)
                    {
                        var authEndpoint = !string.IsNullOrWhiteSpace(
                            oidcOptions.AuthorizationEndpoint
                        )
                            ? oidcOptions.AuthorizationEndpoint
                            : (
                                !string.IsNullOrWhiteSpace(oidcOptions.Authority)
                                    ? $"{oidcOptions.Authority}/o/oauth2/v2/auth"
                                    : null
                            );

                        var tokenEndpoint = !string.IsNullOrWhiteSpace(oidcOptions.TokenEndpoint)
                            ? oidcOptions.TokenEndpoint
                            : (
                                !string.IsNullOrWhiteSpace(oidcOptions.Authority)
                                    ? $"{oidcOptions.Authority}/token"
                                    : null
                            );

                        if (
                            Uri.TryCreate(authEndpoint, UriKind.Absolute, out var authUri)
                            && Uri.TryCreate(tokenEndpoint, UriKind.Absolute, out var tokenUri)
                        )
                        {
                            document.Components.SecuritySchemes["OAuth2"] =
                                new OpenApiSecurityScheme
                                {
                                    Type = SecuritySchemeType.OAuth2,
                                    Description =
                                        $"{oidcOptions.ProviderName} OAuth2 / OIDC authentication flow.",
                                    Flows = new OpenApiOAuthFlows
                                    {
                                        AuthorizationCode = new OpenApiOAuthFlow
                                        {
                                            AuthorizationUrl = authUri,
                                            TokenUrl = tokenUri,
                                            Scopes = new Dictionary<string, string>
                                            {
                                                ["openid"] = "OpenID Connect",
                                                ["profile"] = "User Profile",
                                                ["email"] = "User Email",
                                            },
                                        },
                                    },
                                };
                        }
                    }

                    return Task.CompletedTask;
                }
            );

            options.AddOperationTransformer(
                (operation, context, cancellationToken) =>
                {
                    var metadata = context.Description.ActionDescriptor.EndpointMetadata;
                    var hasAuthorize = metadata.OfType<AuthorizeAttribute>().Any();
                    var allowAnonymous = metadata.OfType<AllowAnonymousAttribute>().Any();

                    if (hasAuthorize && !allowAnonymous)
                    {
                        operation.Security ??= [];
                        operation.Security.Add(
                            new OpenApiSecurityRequirement
                            {
                                [new OpenApiSecuritySchemeReference("Bearer", null, null)] = [],
                            }
                        );
                    }

                    return Task.CompletedTask;
                }
            );
        }
    );
}

builder.Services.AddAppForwardedHeaders(builder.Configuration);
builder.Services.AddAppRateLimiting(builder.Configuration);

builder.Services.AddCoreServices();

builder.Services.AddInfrastructureServices(builder.Configuration);

builder.Services.AddDataServices(builder.Configuration);

builder.Services.AddAppAuthentication(builder.Configuration);

builder.Services.AddAppMcpServer();
builder.AddLenser(options =>
{
    options.AppVersion = ApiBuildVersion.Info.Version;
    options.ExcludedPathPrefixes.Add("/api/uploads");
});

builder
    .Services.AddSignalR()
    .AddJsonProtocol(options =>
    {
        options.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter());
    });

builder.Services.AddScoped<IShoppingRealtimeNotifier, SignalRShoppingRealtimeNotifier>();
builder.Services.AddScoped<IKitchenTimerRealtimeNotifier, SignalRKitchenTimerRealtimeNotifier>();
builder.Services.AddSingleton<IShareTargetStagingStore, ShareTargetStagingStore>();
builder.Services.AddSingleton<SignalRIngestionRealtimeNotifier>();
builder.Services.AddSingleton<IIngestionRealtimeNotifier>(sp =>
    sp.GetRequiredService<SignalRIngestionRealtimeNotifier>()
);

// Every other Angular asset is content-hashed and safe to cache forever, while index.html,
// the web manifest, and Angular Service Worker control files keep their names across deploys.
// Without no-cache headers, clients or reverse proxies can serve stale manifests/SW scripts.
// Applies to UseStaticFiles and MapFallbackToFile, which both read these options.

builder.Services.Configure<StaticFileOptions>(options =>
{
    options.ContentTypeProvider = SpaHosting.CreateContentTypeProvider();
    options.OnPrepareResponse = context =>
    {
        if (SpaHosting.ShouldDisableCache(context.File.Name))
        {
            context.Context.Response.Headers.CacheControl = "no-cache, must-revalidate";
        }
    };
});

var app = builder.Build();

if (app.Environment.IsProduction())
{
    JwtSecretValidator.EnsureValidProductionSecret(
        app.Configuration[$"{JwtOptions.SectionName}:Secret"]
    );
}

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

    if (db.Database.IsRelational())
    {
        db.Database.Migrate();
        IngestionCatalogMaterializer
            .RepairAllUnresolvedRecipeReferencesAsync(db)
            .GetAwaiter()
            .GetResult();
        TagSeeder.EnsureBuiltInTagsSeededAsync(db).GetAwaiter().GetResult();
        ShoppingListSeeder.EnsureDefaultShoppingListAsync(db).GetAwaiter().GetResult();
    }
}

app.UseForwardedHeaders();

app.UseSerilogRequestLogging(options =>
{
    options.MessageTemplate =
        "HTTP {RequestMethod} {RequestPath} responded {StatusCode} in {Elapsed:0.0000} ms";

    // Successful GETs are dominated by client polling (queue refresh, summaries) and SPA
    // assets, so they are logged at Debug to keep the rolling log files small.
    options.GetLevel = (httpContext, _, exception) =>
        exception is not null
        || httpContext.Response.StatusCode >= StatusCodes.Status500InternalServerError
            ? LogEventLevel.Error
        : httpContext.Response.StatusCode >= StatusCodes.Status400BadRequest ? LogEventLevel.Warning
        : HttpMethods.IsGet(httpContext.Request.Method)
        || httpContext.Request.Path.StartsWithSegments("/api/_lenser")
            ? LogEventLevel.Debug
        : LogEventLevel.Information;

    options.EnrichDiagnosticContext = (diagnosticContext, httpContext) =>
    {
        diagnosticContext.Set("TraceIdentifier", httpContext.TraceIdentifier);

        diagnosticContext.Set("RequestHost", httpContext.Request.Host.Value);

        diagnosticContext.Set("RequestScheme", httpContext.Request.Scheme);
    };
});

app.UseMiddleware<ApiVersionHeaderMiddleware>();

app.UseExceptionHandler();

var hasHttpsUrl =
    builder
        .Configuration["ASPNETCORE_URLS"]
        ?.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Any(url => url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) == true;

if (hasHttpsUrl)
{
    app.UseHttpsRedirection();
}

var uploadsRoot = MediaStorageOptions.ResolveUploadsRoot(
    builder.Configuration["MediaStorage:UploadsPath"],
    app.Environment.ContentRootPath
);

Directory.CreateDirectory(uploadsRoot);

var uploadsContentTypeProvider = new FileExtensionContentTypeProvider();

uploadsContentTypeProvider.Mappings[".webp"] = "image/webp";

uploadsContentTypeProvider.Mappings[".jpg"] = "image/jpeg";

uploadsContentTypeProvider.Mappings[".jpeg"] = "image/jpeg";

uploadsContentTypeProvider.Mappings[".png"] = "image/png";

uploadsContentTypeProvider.Mappings[".gif"] = "image/gif";

uploadsContentTypeProvider.Mappings[".pdf"] = "application/pdf";

uploadsContentTypeProvider.Mappings[".txt"] = "text/plain";

uploadsContentTypeProvider.Mappings[".md"] = "text/markdown";

app.UseStaticFiles(
    new StaticFileOptions
    {
        FileProvider = new PhysicalFileProvider(uploadsRoot),

        RequestPath = "/api/uploads",

        ContentTypeProvider = uploadsContentTypeProvider,

        OnPrepareResponse = ctx =>
        {
            ctx.Context.Response.Headers["X-Content-Type-Options"] = "nosniff";

            ctx.Context.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
        },
    }
);

var serveSpa = SpaHosting.HasIndexHtml(app.Environment.WebRootPath);

if (serveSpa)
{
    app.UseDefaultFiles();

    app.UseStaticFiles();
}

app.UseRouting();

if (openApiEnabled)
{
    app.MapOpenApi("/api/openapi/{documentName}.json").AllowAnonymous();

    app.MapScalarApiReference(
            "/api/scalar",
            options =>
            {
                options.WithOpenApiRoutePattern("/api/openapi/{documentName}.json");
                options.WithTitle(builder.Configuration["App:Name"] ?? "App");
                options.PersistentAuthentication = true;
                options.Authentication = new ScalarAuthenticationOptions
                {
                    PreferredSecuritySchemes = ["Bearer"],
                };

                var oidcConfig = builder
                    .Configuration.GetSection(OidcOptions.SectionName)
                    .Get<OidcOptions>();

                if (oidcConfig?.Enabled == true)
                {
                    options.AddAuthorizationCodeFlow(
                        "OAuth2",
                        flow =>
                        {
                            flow.ClientId = oidcConfig.ClientId;
                            flow.SelectedScopes = ["openid", "profile", "email"];
                            flow.Pkce = Pkce.Sha256;
                        }
                    );
                }
            }
        )
        .AllowAnonymous();
}

app.UseCors();

app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();

app.MapGroup("/api").MapControllers();

app.MapGet("/version", () => Results.Ok(ApiBuildVersion.Info))
    .AllowAnonymous()
    .ExcludeFromDescription();

app.MapPost("/api/_lenser/ingest", () => Results.Accepted())
    .AllowAnonymous()
    .RequireRateLimiting(RateLimitPolicies.TelemetryIngest)
    .ExcludeFromDescription();

app.MapHub<ShoppingHub>("/api/hubs/shopping").RequireAuthorization().ExcludeFromDescription();
app.MapHub<IngestionHub>("/api/hubs/ingestion").RequireAuthorization().ExcludeFromDescription();
app.MapHub<KitchenTimersHub>("/api/hubs/kitchen-timers")
    .RequireAuthorization()
    .ExcludeFromDescription();

app.MapMcpOAuthDiscoveryEndpoints();

app.MapMcp("/api/mcp")
    .RequireAuthorization(
        App.API.Authentication.AuthenticationServiceCollectionExtensions.McpAuthorizationPolicy
    )
    .RequireRateLimiting(RateLimitPolicies.Mcp)
    .ExcludeFromDescription();

app.MapMethods(
        "/api/mcp",
        [HttpMethods.Get, HttpMethods.Head, HttpMethods.Delete],
        (HttpContext context) =>
        {
            context.Response.Headers.Allow = HttpMethods.Post;
            return Results.StatusCode(StatusCodes.Status405MethodNotAllowed);
        }
    )
    .RequireAuthorization(
        App.API.Authentication.AuthenticationServiceCollectionExtensions.McpAuthorizationPolicy
    )
    .RequireRateLimiting(RateLimitPolicies.Mcp)
    .ExcludeFromDescription();

app.MapPost(
        "/share-target",
        async (
            HttpContext httpContext,
            IShareTargetStagingStore stagingStore,
            CancellationToken cancellationToken
        ) =>
        {
            if (!httpContext.Request.HasFormContentType)
            {
                return Results.Redirect("/ingest", permanent: false, preserveMethod: false);
            }

            var form = await httpContext.Request.ReadFormAsync(cancellationToken);
            var title = form["title"].ToString();
            var text = form["text"].ToString();
            var url = form["url"].ToString();
            var files = form.Files.GetFiles("files");
            if (files.Count == 0 && form.Files.Count > 0)
            {
                files = form.Files;
            }

            var queryParts = new List<string>();
            if (!string.IsNullOrWhiteSpace(title))
            {
                queryParts.Add($"title={Uri.EscapeDataString(title)}");
            }

            if (files.Count > 0)
            {
                var token = await stagingStore.StageFilesAsync(
                    string.IsNullOrWhiteSpace(title) ? null : title,
                    string.IsNullOrWhiteSpace(text) ? null : text,
                    string.IsNullOrWhiteSpace(url) ? null : url,
                    files,
                    cancellationToken
                );
                if (!string.IsNullOrEmpty(token))
                {
                    queryParts.Add($"shareToken={Uri.EscapeDataString(token)}");
                    var target = $"/ingest?{string.Join("&", queryParts)}";
                    httpContext.Response.StatusCode = StatusCodes.Status303SeeOther;
                    httpContext.Response.Headers.Location = target;
                    return Results.Empty;
                }
            }

            if (!string.IsNullOrWhiteSpace(text))
            {
                queryParts.Add($"text={Uri.EscapeDataString(text)}");
            }
            if (!string.IsNullOrWhiteSpace(url))
            {
                queryParts.Add($"url={Uri.EscapeDataString(url)}");
            }

            var fallbackTarget =
                queryParts.Count > 0 ? $"/ingest?{string.Join("&", queryParts)}" : "/ingest";
            httpContext.Response.StatusCode = StatusCodes.Status303SeeOther;
            httpContext.Response.Headers.Location = fallbackTarget;
            return Results.Empty;
        }
    )
    .AllowAnonymous()
    .RequireRateLimiting(RateLimitPolicies.SensitiveWrite)
    .WithMetadata(new Microsoft.AspNetCore.Mvc.RequestSizeLimitAttribute(67_108_864))
    .ExcludeFromDescription();

if (serveSpa)
{
    app.MapFallbackToFile("{*path:regex(^(?!api(?:/|$)|share-target(?:/|$)).*)}", "index.html");
}

app.Run();

public partial class Program;
