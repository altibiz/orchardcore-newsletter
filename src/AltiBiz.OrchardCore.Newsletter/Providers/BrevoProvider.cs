using System.Globalization;
using System.Text.Json.Nodes;
using AltiBiz.OrchardCore.Newsletter.Models;

namespace AltiBiz.OrchardCore.Newsletter.Providers;

public sealed record BrevoOptions(string ApiKey, int? DoubleOptInTemplateId, string? DoubleOptInRedirectUrl, string BaseUrl = "https://api.brevo.com/v3/");

/// <summary>Brevo API v3, authenticated with an <c>api-key</c> header.</summary>
public sealed class BrevoProvider(HttpClient http, BrevoOptions options) : INewsletterProvider
{
    private readonly Uri _base = new(options.BaseUrl.TrimEnd('/') + "/");

    public string Name => NewsletterSettings.Brevo;

    public string UnsubscribePlaceholder => "{{ unsubscribe }}";

    public async Task<IReadOnlyList<ProviderList>> GetListsAsync(CancellationToken cancellationToken = default)
    {
        const int pageSize = 50;
        var lists = new List<ProviderList>();

        for (var offset = 0; ; offset += pageSize)
        {
            var json = await SendAsync(HttpMethod.Get, $"contacts/lists?limit={pageSize}&offset={offset}", null, cancellationToken);
            var page = json?["lists"] as JsonArray ?? [];

            lists.AddRange(page.Where(l => l is not null).Select(l => new ProviderList(
                (int)(ProviderHttp.Long(l!["id"]) ?? 0),
                ProviderHttp.Str(l["name"]) ?? "",
                ProviderHttp.Long(l["uniqueSubscribers"]) ?? ProviderHttp.Long(l["totalSubscribers"]))));

            var count = ProviderHttp.Long(json?["count"]) ?? 0;
            if (page.Count < pageSize || offset + pageSize >= count)
            {
                break;
            }
        }

        return lists.OrderBy(l => l.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public async Task<string> SaveCampaignAsync(string? campaignId, CampaignContent content, CancellationToken cancellationToken = default)
    {
        var body = new
        {
            name = content.Name,
            subject = content.Subject,
            sender = new { name = content.FromName, email = content.FromEmail },
            htmlContent = content.Html,
            recipients = new { listIds = content.ListIds.ToArray() },
        };

        if (campaignId is null)
        {
            var created = await SendAsync(HttpMethod.Post, "emailCampaigns", body, cancellationToken);
            return ProviderHttp.Long(created?["id"])?.ToString(CultureInfo.InvariantCulture)
                ?? throw new NewsletterProviderException("Brevo did not return the new campaign's id.");
        }

        await SendAsync(HttpMethod.Put, $"emailCampaigns/{Id(campaignId)}", body, cancellationToken);
        return campaignId;
    }

    public Task SendTestAsync(string campaignId, CampaignContent content, IReadOnlyList<string> emails, CancellationToken cancellationToken = default) =>
        SendAsync(HttpMethod.Post, $"emailCampaigns/{Id(campaignId)}/sendTest", new { emailTo = emails.ToArray() }, cancellationToken);

    public Task StartCampaignAsync(string campaignId, CancellationToken cancellationToken = default) =>
        SendAsync(HttpMethod.Post, $"emailCampaigns/{Id(campaignId)}/sendNow", null, cancellationToken);

    public async Task<CampaignStatus> GetCampaignAsync(string campaignId, CancellationToken cancellationToken = default)
    {
        var json = await SendAsync(HttpMethod.Get, $"emailCampaigns/{Id(campaignId)}?statistics=globalStats", null, cancellationToken);

        var state = ProviderHttp.Str(json?["status"]) switch
        {
            "draft" => ProviderCampaignState.Draft,
            "queued" => ProviderCampaignState.Scheduled,
            "in_process" => ProviderCampaignState.Running,
            "suspended" => ProviderCampaignState.Paused,
            "sent" or "archive" => ProviderCampaignState.Finished,
            _ => ProviderCampaignState.Unknown,
        };

        // globalStats is one object; campaignStats is one object per list. Older accounts fill
        // one or the other, so sum the per-list numbers when the global ones are missing.
        var global = json?["statistics"]?["globalStats"] as JsonObject;
        var perList = (json?["statistics"]?["campaignStats"] as JsonArray ?? []).OfType<JsonObject>().ToList();

        long? Stat(string name)
        {
            var value = ProviderHttp.Long(global?[name]);
            if (value is > 0 || perList.Count == 0)
            {
                return value;
            }

            return perList.Sum(s => ProviderHttp.Long(s[name]) ?? 0);
        }

        var stats = new NewsletterStats
        {
            Sent = Stat("sent"),
            Delivered = Stat("delivered"),
            Opens = Stat("uniqueViews"),
            Clicks = Stat("uniqueClicks"),
            Bounces = (Stat("hardBounces") ?? 0) + (Stat("softBounces") ?? 0),
            Unsubscribes = Stat("unsubscriptions"),
            Complaints = Stat("complaints"),
        };
        stats.Recipients = stats.Sent;

        return new CampaignStatus(state, stats);
    }

    public Task UpsertSubscriberAsync(SubscriberRequest request, CancellationToken cancellationToken = default)
    {
        var attributes = new Dictionary<string, object?>(request.Attributes);
        if (!string.IsNullOrWhiteSpace(request.Name) && !attributes.ContainsKey("FIRSTNAME"))
        {
            attributes["FIRSTNAME"] = request.Name;
        }

        if (request.DoubleOptIn && options.DoubleOptInTemplateId is { } templateId)
        {
            return SendAsync(
                HttpMethod.Post,
                "contacts/doubleOptinConfirmation",
                new
                {
                    email = request.Email,
                    attributes,
                    includeListIds = request.ListIds.ToArray(),
                    templateId,
                    redirectionUrl = options.DoubleOptInRedirectUrl,
                },
                cancellationToken);
        }

        return SendAsync(
            HttpMethod.Post,
            "contacts",
            new
            {
                email = request.Email,
                attributes,
                listIds = request.ListIds.ToArray(),
                updateEnabled = true,
            },
            cancellationToken);
    }

    private Task<JsonNode?> SendAsync(HttpMethod method, string path, object? body, CancellationToken cancellationToken) =>
        ProviderHttp.SendAsync(
            http,
            method,
            new Uri(_base, path),
            r => r.Headers.TryAddWithoutValidation("api-key", options.ApiKey),
            body,
            "Brevo",
            cancellationToken);

    private static string Id(string campaignId) =>
        long.TryParse(campaignId, NumberStyles.None, CultureInfo.InvariantCulture, out _)
            ? campaignId
            : throw new NewsletterProviderException($"'{campaignId}' is not a Brevo campaign id.");
}
