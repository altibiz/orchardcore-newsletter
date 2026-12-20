using AltiBiz.OrchardCore.Newsletter.Services;
using Microsoft.Extensions.DependencyInjection;
using OrchardCore.BackgroundTasks;

namespace AltiBiz.OrchardCore.Newsletter;

/// <summary>Every minute: starts scheduled newsletters that are due and refreshes stats (each at most every 15 minutes).</summary>
[BackgroundTask(
    Title = "Newsletter dispatcher",
    Schedule = "* * * * *",
    Description = "Starts scheduled newsletters and refreshes their stats.")]
public sealed class NewsletterBackgroundTask : IBackgroundTask
{
    public async Task DoWorkAsync(IServiceProvider serviceProvider, CancellationToken cancellationToken)
    {
        var dispatcher = serviceProvider.GetRequiredService<NewsletterDispatcher>();
        await dispatcher.StartDueAsync(cancellationToken);
        await dispatcher.SyncStatsAsync(cancellationToken: cancellationToken);
    }
}
