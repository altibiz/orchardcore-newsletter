using System.ComponentModel;
using System.Text.Json.Serialization;
using AltiBiz.OrchardCore.Newsletter.Models;
using AltiBiz.OrchardCore.Newsletter.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using ModelContextProtocol;
using ModelContextProtocol.Server;
using OrchardCore.ContentManagement;
using OrchardCore.ContentManagement.Records;
using OrchardCore.Contents;
using OrchardCore.Html.Models;
using OrchardCore.Title.Models;
using OrchardCore.Security.Permissions;
using System.Security.Claims;
using ISession = YesSql.ISession;
using YesSql;

namespace AltiBiz.OrchardCore.Newsletter.Mcp;

/// <summary>
/// The newsletter tools offered over MCP. They only read and write Newsletter content items:
/// none of them sends anything. Each call checks <see cref="McpPermissions.UseNewsletterMcp"/> and
/// the content permissions of the Newsletter type for the caller.
/// </summary>
[McpServerToolType]
public sealed class NewsletterMcpTools(
    IHttpContextAccessor httpContextAccessor,
    IAuthorizationService authorizationService,
    IContentManager contentManager,
    ISession session,
    NewsletterDispatcher dispatcher,
    NewsletterListCache listCache)
{
    private const int MaxHtmlLength = 500_000;

    [McpServerTool(Name = "list_newsletter_lists", ReadOnly = true, Idempotent = true)]
    [Description("Lists the subscriber lists of the newsletter service (id, name, subscriber count). Use the ids in save_newsletter.")]
    public async Task<IReadOnlyList<ListInfo>> ListNewsletterListsAsync()
    {
        await EnsureAsync(McpPermissions.UseNewsletterMcp);
        var (lists, error) = await listCache.GetAsync();
        if (error is not null)
        {
            throw new McpException(error);
        }

        return lists.Select(l => new ListInfo(l.Id, l.Name, l.SubscriberCount)).ToList();
    }

    [McpServerTool(Name = "list_newsletters", ReadOnly = true, Idempotent = true)]
    [Description("Lists the most recently changed newsletters: id, title, subject, whether published, and send status.")]
    public async Task<IReadOnlyList<NewsletterSummary>> ListNewslettersAsync(
        [Description("How many to return, 1-50.")] int count = 20)
    {
        await EnsureAsync(McpPermissions.UseNewsletterMcp);
        await EnsureAsync(CommonPermissions.ListContent, await contentManager.NewAsync(Migrations.ContentType));

        var items = await session.Query<ContentItem, ContentItemIndex>(x => x.ContentType == Migrations.ContentType && x.Latest)
            .OrderByDescending(x => x.ModifiedUtc)
            .Take(Math.Clamp(count, 1, 50))
            .ListAsync();

        var result = new List<NewsletterSummary>();
        foreach (var item in items)
        {
            if (!await AuthorizeAsync(CommonPermissions.ViewContent, item))
            {
                continue;
            }

            var dispatch = await dispatcher.GetCurrentAsync(item.ContentItemId);
            result.Add(new NewsletterSummary(
                item.ContentItemId,
                item.DisplayText,
                (item.TryGet<NewsletterPart>(out var np) ? np.Subject : null),
                item.Published,
                item.ModifiedUtc,
                dispatch?.Status.ToString()));
        }

        return result;
    }

    [McpServerTool(Name = "get_newsletter", ReadOnly = true, Idempotent = true)]
    [Description("Gets the latest version of a newsletter, including its HTML body.")]
    public async Task<NewsletterDetails> GetNewsletterAsync(
        [Description("The newsletter's content item id.")] string id)
    {
        await EnsureAsync(McpPermissions.UseNewsletterMcp);
        var item = await GetNewsletterItemAsync(id);
        await EnsureAsync(CommonPermissions.ViewContent, item);

        var published = item.Published ? item : await contentManager.GetAsync(id, VersionOptions.Published);
        var dispatch = await dispatcher.GetCurrentAsync(id);
        return ToDetails(item, published is not null, dispatch);
    }

    [McpServerTool(Name = "save_newsletter", Destructive = false)]
    [Description(
        "Creates a newsletter, or updates one when id is given, as a draft. With publish=true the version is also published. " +
        "Publishing does not send it: sending is approved by a person in Orchard's admin (Newsletters > Review & send). " +
        "Omitted fields keep their current value. The body is HTML for the email; the site's email layout wraps it.")]
    public async Task<NewsletterDetails> SaveNewsletterAsync(
        [Description("The id of the newsletter to update; leave empty to create one.")] string? id = null,
        [Description("Internal title, shown in the admin.")] string? title = null,
        [Description("The email subject.")] string? subject = null,
        [Description("Preview text most inboxes show after the subject.")] string? preheader = null,
        [Description("Ids of the subscriber lists it goes to; see list_newsletter_lists.")] int[]? listIds = null,
        [Description("The email body as HTML.")] string? html = null,
        [Description("Also publish this version. It is still not sent.")] bool publish = false)
    {
        await EnsureAsync(McpPermissions.UseNewsletterMcp);

        ContentItem item;
        if (string.IsNullOrWhiteSpace(id))
        {
            item = await contentManager.NewAsync(Migrations.ContentType);
            await EnsureAsync(CommonPermissions.EditContent, item);
            if (string.IsNullOrWhiteSpace(title))
            {
                throw new McpException("A title is required for a new newsletter.");
            }
        }
        else
        {
            item = await contentManager.GetAsync(id, VersionOptions.DraftRequired)
                ?? throw new McpException($"No newsletter with id '{id}'.");
            if (item.ContentType != Migrations.ContentType)
            {
                throw new McpException($"Content item '{id}' is not a newsletter.");
            }

            await EnsureAsync(CommonPermissions.EditContent, item);
        }

        if (publish)
        {
            await EnsureAsync(CommonPermissions.PublishContent, item);
        }

        if (html is { Length: > MaxHtmlLength })
        {
            throw new McpException($"The HTML body is longer than {MaxHtmlLength} characters.");
        }

        if (listIds is not null)
        {
            var (lists, error) = await listCache.GetAsync();
            if (error is not null)
            {
                throw new McpException(error);
            }

            var unknown = listIds.Where(l => lists.All(x => x.Id != l)).ToList();
            if (unknown.Count > 0)
            {
                throw new McpException($"Unknown list id(s): {string.Join(", ", unknown)}. See list_newsletter_lists.");
            }
        }

        if (title is not null)
        {
            item.Alter<TitlePart>(p => p.Title = title);
            item.DisplayText = title;
        }

        item.Alter<NewsletterPart>(p =>
        {
            p.Subject = subject ?? p.Subject;
            p.Preheader = preheader ?? p.Preheader;
            p.ListIds = listIds?.Distinct().ToArray() ?? p.ListIds;
        });

        if (html is not null)
        {
            item.Alter<HtmlBodyPart>(p => p.Html = html);
        }

        var isNew = string.IsNullOrWhiteSpace(id);
        if (isNew)
        {
            item.Owner = User.Identity?.Name ?? item.Owner;
            item.Author = User.Identity?.Name ?? item.Author;
            await contentManager.CreateAsync(item, VersionOptions.Draft);
        }
        else
        {
            await contentManager.UpdateAsync(item);
        }

        var validation = await contentManager.ValidateAsync(item);
        if (!validation.Succeeded)
        {
            await session.CancelAsync();
            throw new McpException("The newsletter is not valid: " + string.Join(" ", validation.Errors.Select(e => e.ErrorMessage)));
        }

        if (publish)
        {
            await contentManager.PublishAsync(item);
        }
        else if (!isNew)
        {
            await contentManager.SaveDraftAsync(item);
        }

        var hasPublished = publish || await contentManager.GetAsync(item.ContentItemId, VersionOptions.Published) is not null;
        return ToDetails(item, hasPublished, await dispatcher.GetCurrentAsync(item.ContentItemId));
    }

    private ClaimsPrincipal User =>
        httpContextAccessor.HttpContext?.User ?? throw new McpException("No request.");

    private Task<bool> AuthorizeAsync(Permission permission, object? resource = null) =>
        authorizationService.AuthorizeAsync(User, permission, resource);

    private async Task EnsureAsync(Permission permission, object? resource = null)
    {
        if (!await AuthorizeAsync(permission, resource))
        {
            throw new McpException($"Not allowed: {permission.Name}.");
        }
    }

    private async Task<ContentItem> GetNewsletterItemAsync(string id)
    {
        var item = await contentManager.GetAsync(id, VersionOptions.Latest);
        return item is { ContentType: Migrations.ContentType }
            ? item
            : throw new McpException($"No newsletter with id '{id}'.");
    }

    private NewsletterDetails ToDetails(ContentItem item, bool hasPublishedVersion, NewsletterDispatch? dispatch)
    {
        var part = item.TryGet<NewsletterPart>(out var p) ? p : null;
        var request = httpContextAccessor.HttpContext?.Request;
        var baseUrl = request is null ? "" : $"{request.Scheme}://{request.Host}{request.PathBase}";
        return new NewsletterDetails(
            item.ContentItemId,
            item.DisplayText,
            part?.Subject,
            part?.Preheader,
            part?.ListIds ?? [],
            item.TryGet<HtmlBodyPart>(out var body) ? body.Html : null,
            IsLatestPublished: item.Published,
            HasPublishedVersion: hasPublishedVersion,
            dispatch?.Status.ToString(),
            EditUrl: $"{baseUrl}/Admin/Contents/ContentItems/{item.ContentItemId}/Edit",
            ReviewUrl: $"{baseUrl}/Admin/Newsletters/Review/{item.ContentItemId}");
    }

    public sealed record ListInfo(int Id, string Name, long? SubscriberCount);

    public sealed record NewsletterSummary(
        string Id,
        string? Title,
        string? Subject,
        bool Published,
        DateTime? ModifiedUtc,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? SendStatus);

    public sealed record NewsletterDetails(
        string Id,
        string? Title,
        string? Subject,
        string? Preheader,
        int[] ListIds,
        string? Html,
        bool IsLatestPublished,
        bool HasPublishedVersion,
        string? SendStatus,
        string EditUrl,
        string ReviewUrl);
}
