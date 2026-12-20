using AltiBiz.OrchardCore.Newsletter.Models;
using AltiBiz.OrchardCore.Newsletter.Providers;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace AltiBiz.OrchardCore.Newsletter.ViewModels;

// Not sealed: Orchard proxies shape models.
public class NewsletterPartEditViewModel
{
    public string? Subject { get; set; }

    public string? Preheader { get; set; }

    public int[] ListIds { get; set; } = [];

    [BindNever]
    public IReadOnlyList<ProviderList> AvailableLists { get; set; } = [];

    [BindNever]
    public string? ListsError { get; set; }

    [BindNever]
    public string? ContentItemId { get; set; }

    [BindNever]
    public NewsletterDispatch? Dispatch { get; set; }
}

// Not sealed: Orchard proxies shape models.
public class NewsletterPartSummaryViewModel
{
    public NewsletterDispatch? Dispatch { get; set; }
}

// Not sealed: Orchard proxies shape models.
public class NewsletterSettingsViewModel
{
    public string? Provider { get; set; }

    public string? FromName { get; set; }

    public string? FromEmail { get; set; }

    public string? TestRecipients { get; set; }

    public string? PublicListIds { get; set; }

    public string? LayoutTemplate { get; set; }

    public string? ListmonkUrl { get; set; }

    public string? ListmonkUsername { get; set; }

    /// <summary>Left empty to keep the stored token.</summary>
    public string? ListmonkToken { get; set; }

    public int? ListmonkTemplateId { get; set; }

    /// <summary>Left empty to keep the stored key.</summary>
    public string? BrevoApiKey { get; set; }

    public int? BrevoDoubleOptInTemplateId { get; set; }

    public string? BrevoDoubleOptInRedirectUrl { get; set; }

    [BindNever]
    public bool HasListmonkToken { get; set; }

    [BindNever]
    public bool HasBrevoApiKey { get; set; }

    [BindNever]
    public string DefaultLayout => NewsletterSettings.DefaultLayout;
}

public sealed class DashboardViewModel
{
    public IReadOnlyList<DashboardRow> Rows { get; set; } = [];

    public string? ProviderName { get; set; }
}

public sealed record DashboardRow(NewsletterDispatch Dispatch, string Title, DateTimeOffset? ScheduledLocal, DateTimeOffset? StartedLocal);

public sealed class ReviewViewModel
{
    public required string ContentItemId { get; init; }

    public required string Title { get; init; }

    public string? Subject { get; init; }

    public string? Html { get; init; }

    public string? RenderError { get; init; }

    public bool IsPublished { get; init; }

    /// <summary>The latest version differs from the published one that would be sent.</summary>
    public bool HasUnpublishedChanges { get; init; }

    /// <summary>The published version differs from the one approved.</summary>
    public bool ChangedSinceApproval { get; init; }

    public IReadOnlyList<ProviderList> Lists { get; init; } = [];

    public long? RecipientEstimate { get; init; }

    public NewsletterDispatch? Dispatch { get; init; }

    public string? ProviderName { get; init; }

    public string? TestRecipients { get; init; }

    public DateTimeOffset? ScheduledLocal { get; init; }

    public bool CanSend { get; init; }
}
