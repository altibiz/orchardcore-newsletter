using AltiBiz.OrchardCore.Newsletter.Models;

namespace AltiBiz.OrchardCore.Newsletter.Providers;

/// <summary>
/// A newsletter service (listmonk, Brevo). Orchard renders the email; the provider stores the
/// subscribers, sends, handles unsubscribes and bounces and counts opens and clicks.
/// </summary>
public interface INewsletterProvider
{
    string Name { get; }

    /// <summary>The placeholder the provider replaces with each recipient's unsubscribe link.</summary>
    string UnsubscribePlaceholder { get; }

    Task<IReadOnlyList<ProviderList>> GetListsAsync(CancellationToken cancellationToken = default);

    /// <summary>Creates a draft campaign, or updates it when <paramref name="campaignId"/> is set. Returns its id.</summary>
    Task<string> SaveCampaignAsync(string? campaignId, CampaignContent content, CancellationToken cancellationToken = default);

    /// <summary>Sends the saved campaign to the given addresses only.</summary>
    Task SendTestAsync(string campaignId, CampaignContent content, IReadOnlyList<string> emails, CancellationToken cancellationToken = default);

    /// <summary>Starts sending the campaign to its lists now.</summary>
    Task StartCampaignAsync(string campaignId, CancellationToken cancellationToken = default);

    Task<CampaignStatus> GetCampaignAsync(string campaignId, CancellationToken cancellationToken = default);

    /// <summary>Creates the subscriber or adds them to the lists, keeping their other lists.</summary>
    Task UpsertSubscriberAsync(SubscriberRequest request, CancellationToken cancellationToken = default);
}

public sealed record ProviderList(int Id, string Name, long? SubscriberCount);

public sealed record CampaignContent(
    string Name,
    string Subject,
    string Html,
    IReadOnlyList<int> ListIds,
    string FromName,
    string FromEmail);

public enum ProviderCampaignState
{
    Draft,
    Scheduled,
    Running,
    Paused,
    Finished,
    Cancelled,
    Unknown,
}

public sealed record CampaignStatus(ProviderCampaignState State, NewsletterStats Stats);

public sealed class SubscriberRequest
{
    public required string Email { get; init; }

    public string? Name { get; init; }

    public required IReadOnlyList<int> ListIds { get; init; }

    /// <summary>Extra fields such as the consent record. Brevo only keeps attributes that exist in the account.</summary>
    public IDictionary<string, object?> Attributes { get; init; } = new Dictionary<string, object?>();

    /// <summary>When true the subscriber has to confirm by email before receiving newsletters.</summary>
    public bool DoubleOptIn { get; init; }
}

/// <summary>A provider call that failed; the message is safe to show to admins.</summary>
public sealed class NewsletterProviderException(string message, Exception? inner = null) : Exception(message, inner);
