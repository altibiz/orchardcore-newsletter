using AltiBiz.OrchardCore.Newsletter.Indexes;
using AltiBiz.OrchardCore.Newsletter.Models;
using AltiBiz.OrchardCore.Newsletter.Providers;
using Microsoft.Extensions.Logging;
using OrchardCore.ContentManagement;
using OrchardCore.Locking.Distributed;
using OrchardCore.Modules;
using YesSql;

namespace AltiBiz.OrchardCore.Newsletter.Services;

/// <summary>A newsletter action that cannot be done; the message is shown to the admin.</summary>
public sealed class NewsletterException(string message) : Exception(message);

/// <summary>
/// Moves newsletters through Draft → Scheduled → Sending → Sent. Only the admin controller
/// (behind the SendNewsletters permission) and the background task call the sending methods.
/// </summary>
public sealed class NewsletterDispatcher(
    ISession session,
    IContentManager contentManager,
    NewsletterProviderFactory providerFactory,
    NewsletterRenderer renderer,
    IDistributedLock distributedLock,
    IClock clock,
    ILogger<NewsletterDispatcher> logger)
{
    private const string StartLockKey = "AltiBiz.OrchardCore.Newsletter.Start";
    private static readonly TimeSpan s_statsInterval = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan s_statsWindow = TimeSpan.FromDays(30);

    public async Task<NewsletterDispatch?> GetCurrentAsync(string contentItemId) =>
        await session.Query<NewsletterDispatch, NewsletterDispatchIndex>(x => x.ContentItemId == contentItemId)
            .OrderByDescending(x => x.CreatedUtc)
            .FirstOrDefaultAsync();

    public async Task<IReadOnlyList<NewsletterDispatch>> GetRecentAsync(int count) =>
        (await session.Query<NewsletterDispatch, NewsletterDispatchIndex>()
            .OrderByDescending(x => x.CreatedUtc)
            .Take(count)
            .ListAsync()).ToList();

    /// <summary>Pushes the latest version (draft or published) to the provider and sends it to <paramref name="emails"/>.</summary>
    public async Task SendTestAsync(string contentItemId, IReadOnlyList<string> emails, string? user)
    {
        if (emails.Count == 0)
        {
            throw new NewsletterException("Enter at least one test address.");
        }

        var contentItem = await contentManager.GetAsync(contentItemId, VersionOptions.Latest)
            ?? throw new NewsletterException("The newsletter was not found.");

        var (settings, provider) = await GetProviderAsync();
        var dispatch = await GetCurrentAsync(contentItemId);

        if (dispatch is { Status: DispatchStatus.Scheduled or DispatchStatus.Sending or DispatchStatus.Sent })
        {
            // The approved campaign must keep the approved content: test this version as a new campaign.
            dispatch = null;
        }

        var rendered = await renderer.RenderAsync(contentItem, settings, provider);
        var content = ToCampaign(rendered, settings, lists: rendered.ListIds.Length > 0 ? rendered.ListIds : await AnyListAsync(provider));

        var testCampaignId = await provider.SaveCampaignAsync(SameProvider(dispatch, provider) ? dispatch?.CampaignId : null, content);
        await provider.SendTestAsync(testCampaignId, content, emails);

        if (dispatch is null)
        {
            var current = await GetCurrentAsync(contentItemId);
            if (current is null || current.Status is DispatchStatus.Draft or DispatchStatus.Failed)
            {
                dispatch = current ?? NewDispatch(contentItemId, provider);
            }
        }

        if (dispatch is not null)
        {
            dispatch.Provider = provider.Name;
            dispatch.CampaignId = testCampaignId;
            dispatch.Subject = rendered.Subject;
            dispatch.AddLog(clock.UtcNow, user, $"Test sent to {string.Join(", ", emails)}.");
            await session.SaveAsync(dispatch);
        }
    }

    /// <summary>
    /// Approves the published version: pushes it to the provider and schedules it, or starts it
    /// now when <paramref name="scheduledUtc"/> is null or in the past.
    /// </summary>
    public async Task<NewsletterDispatch> ApproveAsync(string contentItemId, DateTime? scheduledUtc, string? user)
    {
        var contentItem = await contentManager.GetAsync(contentItemId, VersionOptions.Published)
            ?? throw new NewsletterException("Publish the newsletter before approving it. Only the published version is sent.");

        contentItem.TryGet<NewsletterPart>(out var part);
        if (string.IsNullOrWhiteSpace(part?.Subject))
        {
            throw new NewsletterException("The newsletter has no subject.");
        }

        if (part.ListIds is not { Length: > 0 })
        {
            throw new NewsletterException("Choose at least one list to send to.");
        }

        var (settings, provider) = await GetProviderAsync();
        var dispatch = await GetCurrentAsync(contentItemId);

        switch (dispatch?.Status)
        {
            case DispatchStatus.Scheduled:
                throw new NewsletterException("The newsletter is already scheduled. Cancel it first to change it.");
            case DispatchStatus.Sending or DispatchStatus.Sent:
                throw new NewsletterException("The newsletter was already sent. Clone it to send it again.");
        }

        dispatch ??= NewDispatch(contentItemId, provider);

        var rendered = await renderer.RenderAsync(contentItem, settings, provider);
        var content = ToCampaign(rendered, settings, rendered.ListIds);
        dispatch.CampaignId = await provider.SaveCampaignAsync(SameProvider(dispatch, provider) ? dispatch.CampaignId : null, content);

        var now = clock.UtcNow;
        dispatch.Provider = provider.Name;
        dispatch.ContentItemVersionId = contentItem.ContentItemVersionId;
        dispatch.Subject = rendered.Subject;
        dispatch.ListIds = rendered.ListIds;
        dispatch.Status = DispatchStatus.Scheduled;
        dispatch.ScheduledUtc = scheduledUtc is { } s && s > now ? s : now;
        dispatch.ApprovedBy = user;
        dispatch.ApprovedUtc = now;
        dispatch.LastError = null;
        dispatch.AddLog(now, user, scheduledUtc > now ? $"Approved, scheduled for {dispatch.ScheduledUtc:u}." : "Approved, sending now.");

        await session.SaveAsync(dispatch);
        await session.SaveChangesAsync();

        if (dispatch.ScheduledUtc <= now)
        {
            await StartDueAsync();

            // Starting reloads the document; return the stored state, not this copy.
            return await GetCurrentAsync(contentItemId) ?? dispatch;
        }

        return dispatch;
    }

    public async Task CancelAsync(string contentItemId, string? user)
    {
        var dispatch = await GetCurrentAsync(contentItemId);
        if (dispatch?.Status != DispatchStatus.Scheduled)
        {
            throw new NewsletterException("Only a scheduled newsletter can be cancelled.");
        }

        dispatch.Status = DispatchStatus.Draft;
        dispatch.ScheduledUtc = null;
        dispatch.AddLog(clock.UtcNow, user, "Schedule cancelled.");
        await session.SaveAsync(dispatch);
    }

    /// <summary>Starts every scheduled newsletter whose time has come. Safe to call from several nodes.</summary>
    public async Task<int> StartDueAsync(CancellationToken cancellationToken = default)
    {
        var (locker, locked) = await distributedLock.TryAcquireLockAsync(StartLockKey, TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(5));
        if (!locked)
        {
            return 0;
        }

        await using var _ = locker;

        var now = clock.UtcNow;
        var scheduled = nameof(DispatchStatus.Scheduled);
        var due = await session.Query<NewsletterDispatch, NewsletterDispatchIndex>(x => x.Status == scheduled && x.ScheduledUtc <= now).ListAsync();
        var started = 0;

        foreach (var dispatch in due)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // Mark it first, so a crash between the two steps can never send it twice.
            dispatch.Status = DispatchStatus.Sending;
            dispatch.StartedUtc = now;
            await session.SaveAsync(dispatch);
            await session.SaveChangesAsync();

            try
            {
                var (_, provider) = await GetProviderAsync();
                if (!SameProvider(dispatch, provider) || dispatch.CampaignId is null)
                {
                    throw new NewsletterException($"The newsletter was approved for {dispatch.Provider}, but the site now uses {provider.Name}. Approve it again.");
                }

                await provider.StartCampaignAsync(dispatch.CampaignId, cancellationToken);
                dispatch.AddLog(clock.UtcNow, null, "Sending started.");
                started++;
            }
            catch (Exception ex) when (ex is NewsletterException or NewsletterProviderException)
            {
                logger.LogError(ex, "Starting newsletter {ContentItemId} failed.", dispatch.ContentItemId);
                dispatch.Status = DispatchStatus.Failed;
                dispatch.LastError = ex.Message;
                dispatch.AddLog(clock.UtcNow, null, "Starting failed: " + ex.Message);
            }

            await session.SaveAsync(dispatch);
            await session.SaveChangesAsync();
        }

        return started;
    }

    /// <summary>Refreshes status and stats of newsletters sent in the last 30 days.</summary>
    public async Task<int> SyncStatsAsync(bool force = false, string? contentItemId = null, CancellationToken cancellationToken = default)
    {
        var provider = await providerFactory.TryCreateAsync();
        if (provider is null)
        {
            return 0;
        }

        var now = clock.UtcNow;
        var since = now - s_statsWindow;
        var sending = nameof(DispatchStatus.Sending);
        var sent = nameof(DispatchStatus.Sent);

        var dispatches = contentItemId is null
            ? await session.Query<NewsletterDispatch, NewsletterDispatchIndex>(x => x.Status == sending || (x.Status == sent && x.CreatedUtc >= since)).ListAsync()
            : await session.Query<NewsletterDispatch, NewsletterDispatchIndex>(x => x.ContentItemId == contentItemId && (x.Status == sending || x.Status == sent)).ListAsync();

        var updated = 0;
        foreach (var dispatch in dispatches)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (dispatch.CampaignId is null || !SameProvider(dispatch, provider) || (!force && dispatch.StatsUpdatedUtc > now - s_statsInterval))
            {
                continue;
            }

            try
            {
                var status = await provider.GetCampaignAsync(dispatch.CampaignId, cancellationToken);
                dispatch.Stats = status.Stats;
                dispatch.StatsUpdatedUtc = now;

                if (status.State == ProviderCampaignState.Finished && dispatch.Status == DispatchStatus.Sending)
                {
                    dispatch.Status = DispatchStatus.Sent;
                    dispatch.FinishedUtc = now;
                    dispatch.AddLog(now, null, "Sending finished.");
                }
                else if (status.State == ProviderCampaignState.Cancelled && dispatch.Status == DispatchStatus.Sending)
                {
                    dispatch.Status = DispatchStatus.Failed;
                    dispatch.LastError = $"The campaign was cancelled in {provider.Name}.";
                    dispatch.AddLog(now, null, dispatch.LastError);
                }

                await session.SaveAsync(dispatch);
                updated++;
            }
            catch (NewsletterProviderException ex)
            {
                logger.LogWarning(ex, "Refreshing stats of newsletter {ContentItemId} failed.", dispatch.ContentItemId);
            }
        }

        return updated;
    }

    private async Task<(NewsletterSettings Settings, INewsletterProvider Provider)> GetProviderAsync()
    {
        var settings = await providerFactory.GetSettingsAsync();
        var provider = providerFactory.Create(settings)
            ?? throw new NewsletterException("The newsletter provider is not configured. Set it up under Settings → Newsletter.");

        if (string.IsNullOrWhiteSpace(settings.FromEmail))
        {
            throw new NewsletterException("Set the sender address under Settings → Newsletter.");
        }

        return (settings, provider);
    }

    private static async Task<int[]> AnyListAsync(INewsletterProvider provider)
    {
        // Providers want a list on every campaign, even one only used for test sends.
        var lists = await provider.GetListsAsync();
        return lists.Count > 0 ? [lists[0].Id] : throw new NewsletterException($"Create a list in {provider.Name} first.");
    }

    private static CampaignContent ToCampaign(RenderedNewsletter rendered, NewsletterSettings settings, int[] lists) =>
        new(rendered.Name, rendered.Subject, rendered.Html, lists, settings.FromName ?? settings.FromEmail!, settings.FromEmail!);

    private static bool SameProvider(NewsletterDispatch? dispatch, INewsletterProvider provider) =>
        dispatch is not null && string.Equals(dispatch.Provider, provider.Name, StringComparison.Ordinal);

    private NewsletterDispatch NewDispatch(string contentItemId, INewsletterProvider provider) => new()
    {
        ContentItemId = contentItemId,
        Provider = provider.Name,
        Status = DispatchStatus.Draft,
        CreatedUtc = clock.UtcNow,
    };
}
