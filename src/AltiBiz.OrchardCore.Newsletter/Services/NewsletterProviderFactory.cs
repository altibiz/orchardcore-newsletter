using AltiBiz.OrchardCore.Newsletter.Models;
using AltiBiz.OrchardCore.Newsletter.Providers;
using Microsoft.AspNetCore.DataProtection;
using OrchardCore.Settings;

namespace AltiBiz.OrchardCore.Newsletter.Services;

/// <summary>Reads the site settings and builds the configured provider.</summary>
public sealed class NewsletterProviderFactory(
    ISiteService siteService,
    IHttpClientFactory httpClientFactory,
    IDataProtectionProvider dataProtectionProvider)
{
    public const string HttpClientName = "AltiBiz.OrchardCore.Newsletter";
    private const string ProtectorPurpose = "AltiBiz.OrchardCore.Newsletter.Settings";

    public async Task<NewsletterSettings> GetSettingsAsync() =>
        (await siteService.GetSiteSettingsAsync()).GetOrCreate<NewsletterSettings>();

    public string Protect(string secret) => dataProtectionProvider.CreateProtector(ProtectorPurpose).Protect(secret);

    /// <summary>The provider, or null when the settings are incomplete.</summary>
    public async Task<INewsletterProvider?> TryCreateAsync()
    {
        var settings = await GetSettingsAsync();
        return Create(settings);
    }

    public async Task<INewsletterProvider> CreateAsync() =>
        await TryCreateAsync()
        ?? throw new NewsletterProviderException("The newsletter provider is not configured. Set it up under Settings → Newsletter.");

    public INewsletterProvider? Create(NewsletterSettings settings)
    {
        var http = httpClientFactory.CreateClient(HttpClientName);

        switch (settings.Provider)
        {
            case NewsletterSettings.Listmonk:
                var token = Unprotect(settings.ListmonkTokenProtected);
                if (string.IsNullOrWhiteSpace(settings.ListmonkUrl) || string.IsNullOrWhiteSpace(settings.ListmonkUsername) || token is null)
                {
                    return null;
                }

                return new ListmonkProvider(http, new ListmonkOptions(settings.ListmonkUrl, settings.ListmonkUsername, token, settings.ListmonkTemplateId));

            case NewsletterSettings.Brevo:
                var apiKey = Unprotect(settings.BrevoApiKeyProtected);
                return apiKey is null
                    ? null
                    : new BrevoProvider(http, new BrevoOptions(apiKey, settings.BrevoDoubleOptInTemplateId, settings.BrevoDoubleOptInRedirectUrl));

            default:
                return null;
        }
    }

    private string? Unprotect(string? protectedValue)
    {
        if (string.IsNullOrEmpty(protectedValue))
        {
            return null;
        }

        try
        {
            return dataProtectionProvider.CreateProtector(ProtectorPurpose).Unprotect(protectedValue);
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            // Keys changed (e.g. a new machine without shared data protection keys): re-enter the secret.
            return null;
        }
    }
}
