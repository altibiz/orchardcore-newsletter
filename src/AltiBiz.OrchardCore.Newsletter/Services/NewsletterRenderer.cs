using System.Text.Encodings.Web;
using AltiBiz.OrchardCore.Newsletter.Models;
using AltiBiz.OrchardCore.Newsletter.Providers;
using Fluid.Values;
using Microsoft.AspNetCore.Http;
using OrchardCore.ContentManagement;
using OrchardCore.Html.Models;
using OrchardCore.Liquid;
using OrchardCore.Settings;

namespace AltiBiz.OrchardCore.Newsletter.Services;

public sealed record RenderedNewsletter(string Name, string Subject, string Html, int[] ListIds);

/// <summary>Turns a Newsletter content item into the email HTML: its body inside the Liquid layout.</summary>
public sealed class NewsletterRenderer(
    ILiquidTemplateManager liquid,
    ISiteService siteService,
    IHttpContextAccessor httpContextAccessor,
    IServiceProvider services)
{
    public async Task<RenderedNewsletter> RenderAsync(ContentItem contentItem, NewsletterSettings settings, INewsletterProvider provider)
    {
        var part = contentItem.TryGet<NewsletterPart>(out var p) ? p : new NewsletterPart();
        var body = contentItem.TryGet<HtmlBodyPart>(out var htmlBody) ? htmlBody.Html ?? "" : "";
        var subject = string.IsNullOrWhiteSpace(part.Subject) ? contentItem.DisplayText ?? "" : part.Subject.Trim();
        var site = await siteService.GetSiteSettingsAsync();

        var layout = string.IsNullOrWhiteSpace(settings.LayoutTemplate) ? NewsletterSettings.DefaultLayout : settings.LayoutTemplate;
        var properties = new Dictionary<string, FluidValue>
        {
            ["subject"] = new StringValue(subject),
            ["preheader"] = new StringValue(part.Preheader ?? ""),
            ["body"] = new StringValue(body),
            ["unsubscribe_url"] = new StringValue(provider.UnsubscribePlaceholder),
            ["site_name"] = new StringValue(site.SiteName ?? ""),
        };

        // Orchard's Liquid rendering needs an HttpContext; outside a request (background task,
        // tests, other callers) give it a bare one for the duration of the render.
        var borrowed = httpContextAccessor.HttpContext is null;
        if (borrowed)
        {
            httpContextAccessor.HttpContext = new DefaultHttpContext { RequestServices = services };
        }

        string html;
        try
        {
            html = await liquid.RenderStringAsync(layout, HtmlEncoder.Default, contentItem, properties);
        }
        finally
        {
            if (borrowed)
            {
                httpContextAccessor.HttpContext = null;
            }
        }

        var name = string.IsNullOrWhiteSpace(contentItem.DisplayText) ? subject : contentItem.DisplayText;
        return new RenderedNewsletter(name, subject, html, part.ListIds ?? []);
    }
}
