using AltiBiz.OrchardCore.Newsletter.Providers;
using Microsoft.Extensions.Caching.Memory;
using OrchardCore.Environment.Shell;

namespace AltiBiz.OrchardCore.Newsletter.Services;

/// <summary>The provider's lists, cached for a few minutes per tenant and provider.</summary>
public sealed class NewsletterListCache(IMemoryCache cache, ShellSettings shellSettings, NewsletterProviderFactory providerFactory)
{
    public async Task<(IReadOnlyList<ProviderList> Lists, string? Error)> GetAsync(bool refresh = false)
    {
        INewsletterProvider? provider;
        try
        {
            provider = await providerFactory.TryCreateAsync();
        }
        catch (Exception ex)
        {
            return ([], ex.Message);
        }

        if (provider is null)
        {
            return ([], "The newsletter provider is not configured. Set it up under Settings → Newsletter.");
        }

        var key = $"AltiBiz.Newsletter.Lists:{shellSettings.Name}:{provider.Name}";
        if (!refresh && cache.TryGetValue(key, out IReadOnlyList<ProviderList>? cached) && cached is not null)
        {
            return (cached, null);
        }

        try
        {
            var lists = await provider.GetListsAsync();
            cache.Set(key, lists, TimeSpan.FromMinutes(5));
            return (lists, null);
        }
        catch (NewsletterProviderException ex)
        {
            return ([], ex.Message);
        }
    }
}
