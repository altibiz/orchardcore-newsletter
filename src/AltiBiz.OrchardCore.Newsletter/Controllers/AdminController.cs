using System.Globalization;
using AltiBiz.OrchardCore.Newsletter.Models;
using AltiBiz.OrchardCore.Newsletter.Providers;
using AltiBiz.OrchardCore.Newsletter.Services;
using AltiBiz.OrchardCore.Newsletter.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Localization;
using OrchardCore.Admin;
using OrchardCore.ContentManagement;
using OrchardCore.DisplayManagement.Notify;
using OrchardCore.Modules;

namespace AltiBiz.OrchardCore.Newsletter.Controllers;

[Admin("Newsletters/{action}/{contentItemId?}", "Newsletters{action}")]
public sealed class AdminController(
    IAuthorizationService authorizationService,
    IContentManager contentManager,
    NewsletterDispatcher dispatcher,
    NewsletterProviderFactory providerFactory,
    NewsletterRenderer renderer,
    NewsletterListCache listCache,
    ILocalClock localClock,
    INotifier notifier,
    IHtmlLocalizer<AdminController> localizer) : Controller
{
    private readonly IHtmlLocalizer H = localizer;

    public async Task<IActionResult> Index()
    {
        if (!await authorizationService.AuthorizeAsync(User, Permissions.SendNewsletterTests))
        {
            return Forbid();
        }

        var rows = new List<DashboardRow>();
        foreach (var dispatch in await dispatcher.GetRecentAsync(50))
        {
            var item = await contentManager.GetAsync(dispatch.ContentItemId, VersionOptions.Latest);
            rows.Add(new DashboardRow(
                dispatch,
                item?.DisplayText ?? dispatch.Subject ?? dispatch.ContentItemId,
                await ToLocalAsync(dispatch.ScheduledUtc),
                await ToLocalAsync(dispatch.StartedUtc)));
        }

        var settings = await providerFactory.GetSettingsAsync();
        return View(new DashboardViewModel { Rows = rows, ProviderName = settings.Provider });
    }

    public async Task<IActionResult> Review(string contentItemId)
    {
        if (!await authorizationService.AuthorizeAsync(User, Permissions.SendNewsletterTests))
        {
            return Forbid();
        }

        var latest = await contentManager.GetAsync(contentItemId, VersionOptions.Latest);
        if (latest is null)
        {
            return NotFound();
        }

        var published = await contentManager.GetAsync(contentItemId, VersionOptions.Published);
        var settings = await providerFactory.GetSettingsAsync();
        var dispatch = await dispatcher.GetCurrentAsync(contentItemId);
        var (lists, listsError) = await listCache.GetAsync();

        string? html = null;
        string? renderError = listsError;
        try
        {
            var provider = providerFactory.Create(settings)
                ?? throw new NewsletterProviderException("The newsletter provider is not configured. Set it up under Settings → Newsletter.");
            html = (await renderer.RenderAsync(published ?? latest, settings, provider)).Html;
        }
        catch (Exception ex) when (ex is NewsletterProviderException or Fluid.ParseException)
        {
            renderError = ex.Message;
        }

        var listIds = (published ?? latest).TryGet<NewsletterPart>(out var part) ? part.ListIds ?? [] : [];
        var chosen = lists.Where(l => listIds.Contains(l.Id)).ToList();

        return View(new ReviewViewModel
        {
            ContentItemId = contentItemId,
            Title = latest.DisplayText ?? contentItemId,
            Subject = part?.Subject,
            Html = html,
            RenderError = renderError,
            IsPublished = published is not null,
            HasUnpublishedChanges = published is not null && latest.ContentItemVersionId != published.ContentItemVersionId,
            ChangedSinceApproval = dispatch is { Status: DispatchStatus.Scheduled } && published?.ContentItemVersionId != dispatch.ContentItemVersionId,
            Lists = chosen,
            // Lists overlap, so the sum is an upper bound; the provider counts each address once.
            RecipientEstimate = chosen.Count > 0 ? chosen.Sum(l => l.SubscriberCount ?? 0) : null,
            Dispatch = dispatch,
            ProviderName = settings.Provider,
            TestRecipients = settings.TestRecipients,
            ScheduledLocal = await ToLocalAsync(dispatch?.ScheduledUtc),
            CanSend = await authorizationService.AuthorizeAsync(User, Permissions.SendNewsletters),
        });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SendTest(string contentItemId, string? emails)
    {
        if (!await authorizationService.AuthorizeAsync(User, Permissions.SendNewsletterTests))
        {
            return Forbid();
        }

        var addresses = (emails ?? "")
            .Split([',', ';', ' ', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries)
            .Where(e => e.Contains('@'))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(20)
            .ToList();

        await RunAsync(
            () => dispatcher.SendTestAsync(contentItemId, addresses, User.Identity?.Name),
            H["Test sent to {0}.", string.Join(", ", addresses)]);

        return RedirectToAction(nameof(Review), new { contentItemId });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Approve(string contentItemId, string? sendAt, bool confirm)
    {
        if (!await authorizationService.AuthorizeAsync(User, Permissions.SendNewsletters))
        {
            return Forbid();
        }

        if (!confirm)
        {
            await notifier.ErrorAsync(H["Tick the confirmation box to send the newsletter."]);
            return RedirectToAction(nameof(Review), new { contentItemId });
        }

        DateTime? scheduledUtc = null;
        if (!string.IsNullOrWhiteSpace(sendAt))
        {
            if (!DateTime.TryParse(sendAt, CultureInfo.InvariantCulture, DateTimeStyles.None, out var local))
            {
                await notifier.ErrorAsync(H["'{0}' is not a valid date and time.", sendAt]);
                return RedirectToAction(nameof(Review), new { contentItemId });
            }

            scheduledUtc = await localClock.ConvertToUtcAsync(DateTime.SpecifyKind(local, DateTimeKind.Unspecified));
        }

        await RunAsync(
            () => dispatcher.ApproveAsync(contentItemId, scheduledUtc, User.Identity?.Name),
            scheduledUtc is null ? H["The newsletter is being sent."] : H["The newsletter is scheduled for {0}.", sendAt!]);

        return RedirectToAction(nameof(Review), new { contentItemId });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Cancel(string contentItemId)
    {
        if (!await authorizationService.AuthorizeAsync(User, Permissions.SendNewsletters))
        {
            return Forbid();
        }

        await RunAsync(() => dispatcher.CancelAsync(contentItemId, User.Identity?.Name), H["The schedule was cancelled."]);
        return RedirectToAction(nameof(Review), new { contentItemId });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RefreshStats(string? contentItemId)
    {
        if (!await authorizationService.AuthorizeAsync(User, Permissions.SendNewsletterTests))
        {
            return Forbid();
        }

        await RunAsync(() => dispatcher.SyncStatsAsync(force: true, contentItemId), H["Stats refreshed."]);
        await listCache.GetAsync(refresh: true);

        return contentItemId is null
            ? RedirectToAction(nameof(Index))
            : RedirectToAction(nameof(Review), new { contentItemId });
    }

    private async Task RunAsync(Func<Task> action, LocalizedHtmlString success)
    {
        try
        {
            await action();
            await notifier.SuccessAsync(success);
        }
        catch (Exception ex) when (ex is NewsletterException or NewsletterProviderException)
        {
            await notifier.ErrorAsync(H["{0}", ex.Message]);
        }
    }

    private async Task<DateTimeOffset?> ToLocalAsync(DateTime? utc) =>
        utc is { } value ? await localClock.ConvertToLocalAsync(new DateTimeOffset(DateTime.SpecifyKind(value, DateTimeKind.Utc))) : null;
}
