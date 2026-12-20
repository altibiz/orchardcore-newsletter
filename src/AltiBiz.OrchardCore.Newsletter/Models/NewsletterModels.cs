using OrchardCore.ContentManagement;

namespace AltiBiz.OrchardCore.Newsletter.Models;

/// <summary>
/// The editorial part of a newsletter: what is sent and to whom. Anyone who can edit the content
/// item (including an AI client over MCP) can change it. Whether and when it is sent is not stored
/// here but in <see cref="NewsletterDispatch"/>, which only the module's admin actions change.
/// </summary>
public sealed class NewsletterPart : ContentPart
{
    public string? Subject { get; set; }

    /// <summary>The preview text most inboxes show after the subject.</summary>
    public string? Preheader { get; set; }

    /// <summary>The provider's list ids the newsletter goes to.</summary>
    public int[] ListIds { get; set; } = [];
}

public enum DispatchStatus
{
    /// <summary>A campaign exists at the provider (for test sends) but nothing is approved.</summary>
    Draft,

    /// <summary>Approved; starts at <see cref="NewsletterDispatch.ScheduledUtc"/>.</summary>
    Scheduled,

    /// <summary>Started at the provider; not yet finished.</summary>
    Sending,

    Sent,

    /// <summary>Starting or sending failed; see <see cref="NewsletterDispatch.LastError"/>. Can be approved again.</summary>
    Failed,
}

/// <summary>
/// The delivery record of one newsletter: its campaign at the provider, who approved it, when it
/// goes out and its stats. Stored as its own YesSql document, apart from the content item.
/// </summary>
public sealed class NewsletterDispatch
{
    public long Id { get; set; }

    public string ContentItemId { get; set; } = "";

    /// <summary>The content version that was pushed to the provider at approval.</summary>
    public string? ContentItemVersionId { get; set; }

    public string Provider { get; set; } = "";

    public string? CampaignId { get; set; }

    public DispatchStatus Status { get; set; }

    public string? Subject { get; set; }

    public int[] ListIds { get; set; } = [];

    public DateTime CreatedUtc { get; set; }

    public DateTime? ScheduledUtc { get; set; }

    public string? ApprovedBy { get; set; }

    public DateTime? ApprovedUtc { get; set; }

    public DateTime? StartedUtc { get; set; }

    public DateTime? FinishedUtc { get; set; }

    public NewsletterStats Stats { get; set; } = new();

    public DateTime? StatsUpdatedUtc { get; set; }

    public string? LastError { get; set; }

    public List<DispatchLogEntry> Log { get; set; } = [];

    public void AddLog(DateTime utc, string? user, string message) =>
        Log.Add(new DispatchLogEntry { Utc = utc, User = user, Message = message });
}

public sealed class DispatchLogEntry
{
    public DateTime Utc { get; set; }

    public string? User { get; set; }

    public string Message { get; set; } = "";
}

/// <summary>Campaign numbers as the provider reports them; null when the provider has no such figure.</summary>
public sealed class NewsletterStats
{
    public long? Recipients { get; set; }

    public long? Sent { get; set; }

    public long? Delivered { get; set; }

    public long? Opens { get; set; }

    public long? Clicks { get; set; }

    public long? Bounces { get; set; }

    public long? Unsubscribes { get; set; }

    public long? Complaints { get; set; }
}
