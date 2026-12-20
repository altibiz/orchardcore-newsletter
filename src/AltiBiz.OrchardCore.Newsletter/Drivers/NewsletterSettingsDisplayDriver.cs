using System.Globalization;
using AltiBiz.OrchardCore.Newsletter.Models;
using AltiBiz.OrchardCore.Newsletter.Services;
using AltiBiz.OrchardCore.Newsletter.ViewModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Localization;
using OrchardCore.DisplayManagement.Entities;
using OrchardCore.DisplayManagement.Handlers;
using OrchardCore.DisplayManagement.Views;
using OrchardCore.Mvc.ModelBinding;
using OrchardCore.Settings;

namespace AltiBiz.OrchardCore.Newsletter.Drivers;

public sealed class NewsletterSettingsDisplayDriver(
    IHttpContextAccessor httpContextAccessor,
    IAuthorizationService authorizationService,
    NewsletterProviderFactory providerFactory,
    IStringLocalizer<NewsletterSettingsDisplayDriver> localizer) : SiteDisplayDriver<NewsletterSettings>
{
    private readonly IStringLocalizer S = localizer;

    protected override string SettingsGroupId => NewsletterSettingsGroup.Id;

    public override async Task<IDisplayResult?> EditAsync(ISite site, NewsletterSettings settings, BuildEditorContext context)
    {
        if (!await IsAuthorizedAsync())
        {
            return null;
        }

        return Initialize<NewsletterSettingsViewModel>("NewsletterSettings_Edit", model =>
        {
            model.Provider = settings.Provider;
            model.FromName = settings.FromName;
            model.FromEmail = settings.FromEmail;
            model.TestRecipients = settings.TestRecipients;
            model.PublicListIds = string.Join(", ", settings.PublicListIds ?? []);
            model.LayoutTemplate = settings.LayoutTemplate;
            model.ListmonkUrl = settings.ListmonkUrl;
            model.ListmonkUsername = settings.ListmonkUsername;
            model.ListmonkTemplateId = settings.ListmonkTemplateId;
            model.HasListmonkToken = !string.IsNullOrEmpty(settings.ListmonkTokenProtected);
            model.HasBrevoApiKey = !string.IsNullOrEmpty(settings.BrevoApiKeyProtected);
            model.BrevoDoubleOptInTemplateId = settings.BrevoDoubleOptInTemplateId;
            model.BrevoDoubleOptInRedirectUrl = settings.BrevoDoubleOptInRedirectUrl;
        })
        .Location("Content:5")
        .OnGroup(SettingsGroupId);
    }

    public override async Task<IDisplayResult?> UpdateAsync(ISite site, NewsletterSettings settings, UpdateEditorContext context)
    {
        if (!await IsAuthorizedAsync())
        {
            return null;
        }

        var model = new NewsletterSettingsViewModel();
        await context.Updater.TryUpdateModelAsync(model, Prefix);

        if (model.Provider is not (null or "" or NewsletterSettings.Listmonk or NewsletterSettings.Brevo))
        {
            context.Updater.ModelState.AddModelError(Prefix, nameof(model.Provider), S["Unknown provider."]);
        }

        if (model.ListmonkUrl is { Length: > 0 } url && !Uri.TryCreate(url, UriKind.Absolute, out _))
        {
            context.Updater.ModelState.AddModelError(Prefix, nameof(model.ListmonkUrl), S["The listmonk URL must be absolute, e.g. https://news.example.com."]);
        }

        var publicLists = new List<int>();
        foreach (var token in (model.PublicListIds ?? "").Split([',', ' ', ';', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries))
        {
            if (int.TryParse(token, NumberStyles.None, CultureInfo.InvariantCulture, out var id))
            {
                publicLists.Add(id);
            }
            else
            {
                context.Updater.ModelState.AddModelError(Prefix, nameof(model.PublicListIds), S["'{0}' is not a list id.", token]);
            }
        }

        settings.Provider = string.IsNullOrWhiteSpace(model.Provider) ? null : model.Provider;
        settings.FromName = model.FromName?.Trim();
        settings.FromEmail = model.FromEmail?.Trim();
        settings.TestRecipients = model.TestRecipients?.Trim();
        settings.PublicListIds = publicLists.Distinct().ToArray();
        settings.LayoutTemplate = string.IsNullOrWhiteSpace(model.LayoutTemplate) ? null : model.LayoutTemplate;
        settings.ListmonkUrl = model.ListmonkUrl?.Trim();
        settings.ListmonkUsername = model.ListmonkUsername?.Trim();
        settings.ListmonkTemplateId = model.ListmonkTemplateId;
        settings.BrevoDoubleOptInTemplateId = model.BrevoDoubleOptInTemplateId;
        settings.BrevoDoubleOptInRedirectUrl = model.BrevoDoubleOptInRedirectUrl?.Trim();

        if (!string.IsNullOrWhiteSpace(model.ListmonkToken))
        {
            settings.ListmonkTokenProtected = providerFactory.Protect(model.ListmonkToken.Trim());
        }

        if (!string.IsNullOrWhiteSpace(model.BrevoApiKey))
        {
            settings.BrevoApiKeyProtected = providerFactory.Protect(model.BrevoApiKey.Trim());
        }

        return await EditAsync(site, settings, context);
    }

    private async Task<bool> IsAuthorizedAsync() =>
        httpContextAccessor.HttpContext?.User is { } user
        && await authorizationService.AuthorizeAsync(user, Permissions.ManageNewsletterSettings);
}
