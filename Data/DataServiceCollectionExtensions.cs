using App.Core.Account;
using App.Core.AiHelpers;
using App.Core.Authentication;
using App.Core.FoodCatalog;
using App.Core.Ingestion;
using App.Core.Maintenance;
using App.Core.Mcp;
using App.Core.MealPlans;
using App.Core.Notifications;
using App.Core.Push;
using App.Core.Recipes;
using App.Core.Shopping;
using App.Core.Timers;
using App.Data.Auditing;
using App.Data.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace App.Data;

public static class DataServiceCollectionExtensions
{
    public static IServiceCollection AddDataServices(
        this IServiceCollection services,
        IConfiguration configuration
    )
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.Configure<RegistrationOptions>(options =>
        {
            var section = configuration.GetSection(RegistrationOptions.SectionName);
            var modeValue = section["Mode"];
            if (Enum.TryParse<RegistrationMode>(modeValue, ignoreCase: true, out var parsedMode))
            {
                options.Mode = parsedMode;
            }

            var allowedEmails = section
                .GetSection("AllowedEmails")
                .GetChildren()
                .Select(c => c.Value)
                .Where(v => !string.IsNullOrWhiteSpace(v))
                .Select(v => v!)
                .ToArray();
            if (allowedEmails.Length > 0)
            {
                options.AllowedEmails = allowedEmails;
            }

            if (
                bool.TryParse(
                    section["GrantAdminOnOpenRegistration"],
                    out var grantAdminOnOpenRegistration
                )
            )
            {
                options.GrantAdminOnOpenRegistration = grantAdminOnOpenRegistration;
            }
        });
        services.AddSingleton(
            new IngestionUrlSecurityOptions(
                bool.TryParse(
                    configuration["Ingestion:AllowPrivateNetworkScrapeUrls"],
                    out var allowPrivateNetworkScrapeUrls
                ) && allowPrivateNetworkScrapeUrls
            )
        );
        services.AddScoped<AuditSaveChangesInterceptor>();
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IAccountService, AccountService>();
        services.AddScoped<IPersonalAccessTokenService, PersonalAccessTokenService>();
        services.AddScoped<IMcpOAuthService, McpOAuthService>();
        services.AddScoped<IUserInviteService, UserInviteService>();
        services.AddScoped<IUserManagementService, UserManagementService>();
        services.AddScoped<IUserDeletionHandler, LocalRoastUserDeletionHandler>();
        services.AddScoped<IFoodCatalogService, FoodCatalogService>();
        services.AddScoped<IRecipeService, RecipeService>();
        services.AddScoped<IExternalRecipeImportService, ExternalRecipeImportService>();
        services.AddScoped<ICookLogService, CookLogService>();
        services.AddScoped<ITaxonomyService, TaxonomyService>();
        services.AddScoped<IShareLinkService, ShareLinkService>();
        services.AddScoped<ILlmSettingsService, LlmSettingsService>();
        services.AddScoped<ILlmConnectionService, LlmConnectionService>();
        services.AddScoped<ICatalogVectorSearchService, CatalogVectorSearchService>();
        services.AddScoped<IRecipeEmbeddingService, RecipeEmbeddingService>();
        services.AddScoped<IIngestionRecipePipeline, IngestionRecipePipeline>();
        services.AddScoped<IIngestionRecipeRefiner, IngestionRecipeRefiner>();
        services.AddScoped<IIngestionProcessor, IngestionProcessor>();
        services.AddScoped<IIngestionService, IngestionService>();
        services.AddScoped<IMcpCookbookService, McpCookbookService>();
        services.AddScoped<IMcpFoodCatalogService, McpFoodCatalogService>();
        services.AddScoped<IMealPlanService, MealPlanService>();
        services.AddScoped<IMealPlanTemplateService, MealPlanTemplateService>();
        services.AddScoped<IShoppingListService, ShoppingListService>();
        services.AddScoped<IKitchenTimerService, KitchenTimerService>();
        services.AddScoped<IMcpMealAndShoppingService, McpMealAndShoppingService>();
        services.AddScoped<IAiKitchenHelperService, AiKitchenHelperService>();
        services.AddScoped<IAppDataMaintenanceService, AppDataMaintenanceService>();
        services.AddScoped<IPushNotificationService, PushNotificationService>();
        services.AddScoped<INotificationService, NotificationService>();

        if (
            string.Equals(
                configuration["UseInMemoryDatabase"],
                "true",
                StringComparison.OrdinalIgnoreCase
            )
        )
        {
            var inMemoryDbName = configuration["InMemoryDatabaseName"] ?? "App_Testing";
            services.AddDbContext<AppDbContext>(
                (provider, options) =>
                {
                    options.UseInMemoryDatabase(inMemoryDbName);
                    options.AddInterceptors(
                        provider.GetRequiredService<AuditSaveChangesInterceptor>()
                    );
                }
            );

            return services;
        }

        var connectionString =
            ResolveConfiguredConnectionString(configuration)
            ?? throw new InvalidOperationException(
                "ConnectionStrings:DefaultConnection is not configured."
            );

        services.AddDbContext<AppDbContext>(
            (provider, options) =>
            {
                options.UseSqlServer(connectionString, sql => sql.EnableRetryOnFailure());
                options.AddInterceptors(provider.GetRequiredService<AuditSaveChangesInterceptor>());
            }
        );

        return services;
    }

    internal static string? ResolveConfiguredConnectionString(IConfiguration configuration)
    {
        var appName = configuration["App:Name"];
        return FirstConfigured(
            configuration.GetConnectionString("DefaultConnection"),
            configuration["ConnectionString:DefaultConnection"],
            !string.IsNullOrWhiteSpace(appName) ? configuration.GetConnectionString(appName) : null,
            !string.IsNullOrWhiteSpace(appName)
                ? configuration[$"ConnectionString:{appName}"]
                : null
        );
    }

    private static string? FirstConfigured(params string?[] candidates)
    {
        foreach (var candidate in candidates)
        {
            if (
                !string.IsNullOrWhiteSpace(candidate)
                && !string.Equals(candidate, "REPLACE_ME", StringComparison.OrdinalIgnoreCase)
            )
            {
                return candidate;
            }
        }

        return null;
    }
}
