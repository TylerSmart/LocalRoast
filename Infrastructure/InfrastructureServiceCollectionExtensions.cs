using App.Core.Authentication;
using App.Core.Ingestion;
using App.Core.Maintenance;
using App.Core.Media;
using App.Core.Push;
using App.Infrastructure.Authentication;
using App.Infrastructure.BackgroundServices;
using App.Infrastructure.Ingestion;
using App.Infrastructure.Maintenance;
using App.Infrastructure.Media;
using App.Infrastructure.Push;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace App.Infrastructure;

public static class InfrastructureServiceCollectionExtensions
{
    public static IServiceCollection AddInfrastructureServices(
        this IServiceCollection services,
        IConfiguration configuration
    )
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.Configure<JwtOptions>(configuration.GetSection(JwtOptions.SectionName));
        services.AddSingleton<IJwtTokenService, JwtTokenService>();

        services.Configure<OidcOptions>(configuration.GetSection(OidcOptions.SectionName));
        services.AddHttpClient<IOidcService, OidcService>();

        services.Configure<MediaStorageOptions>(
            configuration.GetSection(MediaStorageOptions.SectionName)
        );
        services.AddScoped<IMediaStorageService, LocalFileMediaStorageService>();

        services.Configure<LlmDefaultsOptions>(
            configuration.GetSection(LlmDefaultsOptions.SectionName)
        );
        services.AddSingleton<IIngestionQueueSignal, IngestionQueueSignal>();
        services.AddSingleton<IIngestionLiveTracker, IngestionLiveTracker>();
        services.AddSingleton<ILlmRequestGate, LlmRequestGate>();
        services.AddScoped<IPdfIngestionInspector, PdfIngestionInspector>();
        services
            .AddHttpClient<IWebRecipeScraper, WebRecipeScraper>()
            .ConfigurePrimaryHttpMessageHandler(() =>
                new HttpClientHandler { AllowAutoRedirect = false }
            );
        services.AddHttpClient<ILlmExtractionClient, LlmExtractionClient>(client =>
        {
            client.Timeout = Timeout.InfiniteTimeSpan;
        });
        services.AddHostedService<IngestionBackgroundWorker>();
        services.AddHostedService<KitchenTimerPushWorker>();
        services.AddHostedService<PrepReminderPushWorker>();

        services.Configure<ScheduledBackupOptions>(
            configuration.GetSection(ScheduledBackupOptions.SectionName)
        );
        services.AddSingleton<IScheduledBackupService, ScheduledBackupService>();
        services.AddHostedService<ScheduledBackupWorker>();

        services.Configure<WebPushOptions>(configuration.GetSection(WebPushOptions.SectionName));
        services.AddHttpClient<IWebPushClient, WebPushClient>();

        return services;
    }
}
