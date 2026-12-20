using AltiBiz.OrchardCore.Newsletter.Drivers;
using AltiBiz.OrchardCore.Newsletter.Indexes;
using AltiBiz.OrchardCore.Newsletter.Models;
using AltiBiz.OrchardCore.Newsletter.Services;
using Microsoft.Extensions.DependencyInjection;
using OrchardCore.BackgroundTasks;
using OrchardCore.ContentManagement;
using OrchardCore.ContentManagement.Display.ContentDisplay;
using OrchardCore.Data;
using OrchardCore.Data.Migration;
using OrchardCore.DisplayManagement.Handlers;
using OrchardCore.Modules;
using OrchardCore.Navigation;
using OrchardCore.Security.Permissions;

namespace AltiBiz.OrchardCore.Newsletter;

public sealed class Startup : StartupBase
{
    public override void ConfigureServices(IServiceCollection services)
    {
        services.AddContentPart<NewsletterPart>()
            .UseDisplayDriver<NewsletterPartDisplayDriver>();

        services.AddDataMigration<Migrations>();
        services.AddIndexProvider<NewsletterDispatchIndexProvider>();
        services.AddPermissionProvider<Permissions>();
        services.AddNavigationProvider<AdminMenu>();
        services.AddSiteDisplayDriver<NewsletterSettingsDisplayDriver>();
        services.AddSingleton<IBackgroundTask, NewsletterBackgroundTask>();

        services.AddHttpClient(NewsletterProviderFactory.HttpClientName, http => http.Timeout = TimeSpan.FromSeconds(60));
        services.AddScoped<NewsletterProviderFactory>();
        services.AddScoped<NewsletterRenderer>();
        services.AddScoped<NewsletterListCache>();
        services.AddScoped<NewsletterDispatcher>();
        services.AddScoped<INewsletterSubscriptionService, NewsletterSubscriptionService>();
    }
}
