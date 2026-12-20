using AltiBiz.OrchardCore.Newsletter.Providers;
using OrchardCore.Modules;

namespace AltiBiz.OrchardCore.Newsletter.Services;

/// <summary>Adds people to newsletter lists with a consent record. Other modules (e.g. a petition form) can call it.</summary>
public interface INewsletterSubscriptionService
{
    /// <summary>
    /// Subscribes <paramref name="email"/> to <paramref name="listIds"/>. The consent record
    /// (<paramref name="source"/>, <paramref name="consentText"/>, time) is stored as subscriber
    /// attributes: <c>consent_source</c>, <c>consent_text</c>, <c>consent_utc</c>.
    /// </summary>
    Task SubscribeAsync(
        string email,
        string? name,
        IReadOnlyList<int> listIds,
        string source,
        string consentText,
        bool doubleOptIn = true,
        IDictionary<string, object?>? extraAttributes = null,
        CancellationToken cancellationToken = default);
}

public sealed class NewsletterSubscriptionService(NewsletterProviderFactory providerFactory, IClock clock) : INewsletterSubscriptionService
{
    public async Task SubscribeAsync(
        string email,
        string? name,
        IReadOnlyList<int> listIds,
        string source,
        string consentText,
        bool doubleOptIn = true,
        IDictionary<string, object?>? extraAttributes = null,
        CancellationToken cancellationToken = default)
    {
        if (listIds.Count == 0)
        {
            throw new ArgumentException("At least one list is required.", nameof(listIds));
        }

        var provider = await providerFactory.CreateAsync();
        var attributes = new Dictionary<string, object?>(extraAttributes ?? new Dictionary<string, object?>())
        {
            ["consent_source"] = source,
            ["consent_text"] = consentText,
            ["consent_utc"] = clock.UtcNow.ToString("O"),
        };

        if (provider.Name == Models.NewsletterSettings.Brevo)
        {
            // Brevo attribute names are upper case and must exist in the account (Contacts → Settings → Attributes).
            attributes = attributes.ToDictionary(a => a.Key.ToUpperInvariant(), a => a.Value);
        }

        await provider.UpsertSubscriberAsync(
            new SubscriberRequest
            {
                Email = email.Trim(),
                Name = name?.Trim(),
                ListIds = listIds,
                Attributes = attributes,
                DoubleOptIn = doubleOptIn,
            },
            cancellationToken);
    }
}
