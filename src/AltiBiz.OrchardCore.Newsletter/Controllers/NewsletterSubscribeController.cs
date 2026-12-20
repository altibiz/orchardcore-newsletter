using System.ComponentModel.DataAnnotations;
using AltiBiz.OrchardCore.Newsletter.Providers;
using AltiBiz.OrchardCore.Newsletter.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace AltiBiz.OrchardCore.Newsletter.Controllers;

/// <summary>
/// Public subscribe endpoint used by the <c>NewsletterSubscribeForm</c> shape. Only lists named
/// in the settings' public lists are accepted. Redirects back with <c>?newsletter=ok|invalid|error</c>.
/// </summary>
public sealed class NewsletterSubscribeController(
    INewsletterSubscriptionService subscriptionService,
    NewsletterProviderFactory providerFactory,
    ILogger<NewsletterSubscribeController> logger) : Controller
{
    [HttpPost("newsletter/subscribe")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Subscribe(SubscribeForm form)
    {
        var settings = await providerFactory.GetSettingsAsync();
        var returnUrl = Url.IsLocalUrl(form.ReturnUrl) ? form.ReturnUrl! : "~/";

        // Bots fill the hidden "website" field; pretend it worked.
        if (!string.IsNullOrEmpty(form.Website))
        {
            return Redirect(WithResult(returnUrl, "ok"));
        }

        if (!ModelState.IsValid || !form.Consent || !(settings.PublicListIds ?? []).Contains(form.ListId))
        {
            return Redirect(WithResult(returnUrl, "invalid"));
        }

        try
        {
            await subscriptionService.SubscribeAsync(
                form.Email!,
                form.Name,
                [form.ListId],
                source: string.IsNullOrWhiteSpace(form.Source) ? returnUrl : form.Source,
                consentText: form.ConsentText ?? "",
                doubleOptIn: true,
                cancellationToken: HttpContext.RequestAborted);
        }
        catch (NewsletterProviderException ex)
        {
            logger.LogError(ex, "Newsletter subscription failed.");
            return Redirect(WithResult(returnUrl, "error"));
        }

        return Redirect(WithResult(returnUrl, "ok"));
    }

    /// <summary>Adds <c>newsletter=result</c> to the query, keeping a #fragment at the end.</summary>
    internal static string WithResult(string url, string result)
    {
        var hash = url.IndexOf('#');
        var (path, fragment) = hash < 0 ? (url, "") : (url[..hash], url[hash..]);
        return path + (path.Contains('?') ? "&" : "?") + "newsletter=" + result + fragment;
    }
}

public sealed class SubscribeForm
{
    [Required, EmailAddress, StringLength(254)]
    public string? Email { get; set; }

    [StringLength(200)]
    public string? Name { get; set; }

    public int ListId { get; set; }

    public bool Consent { get; set; }

    /// <summary>The consent wording shown next to the checkbox, stored with the subscriber.</summary>
    [StringLength(1000)]
    public string? ConsentText { get; set; }

    [StringLength(500)]
    public string? Source { get; set; }

    public string? ReturnUrl { get; set; }

    /// <summary>Honeypot; must stay empty.</summary>
    public string? Website { get; set; }
}
