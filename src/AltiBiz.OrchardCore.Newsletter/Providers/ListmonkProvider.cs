using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using AltiBiz.OrchardCore.Newsletter.Models;

namespace AltiBiz.OrchardCore.Newsletter.Providers;

public sealed record ListmonkOptions(string BaseUrl, string Username, string Token, int? TemplateId);

/// <summary>
/// listmonk (v4+) REST API. Authenticates as an API user (Admin → Users → API user) with
/// <c>Authorization: token username:token</c>.
/// </summary>
public sealed class ListmonkProvider(HttpClient http, ListmonkOptions options, TimeProvider? time = null) : INewsletterProvider
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly Uri _base = new(options.BaseUrl.TrimEnd('/') + "/");

    public string Name => NewsletterSettings.Listmonk;

    public string UnsubscribePlaceholder => "{{ UnsubscribeURL }}";

    public async Task<IReadOnlyList<ProviderList>> GetListsAsync(CancellationToken cancellationToken = default)
    {
        var json = await SendAsync(HttpMethod.Get, "api/lists?per_page=all&minimal=false", null, cancellationToken);
        var results = json?["data"]?["results"] as JsonArray ?? [];

        return results
            .Where(r => r is not null)
            .Select(r => new ProviderList(
                (int)(ProviderHttp.Long(r!["id"]) ?? 0),
                ProviderHttp.Str(r["name"]) ?? "",
                ProviderHttp.Long(r["subscriber_count"])))
            .OrderBy(l => l.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
    }

    public async Task<string> SaveCampaignAsync(string? campaignId, CampaignContent content, CancellationToken cancellationToken = default)
    {
        var body = CampaignBody(content);

        if (campaignId is null)
        {
            var created = await SendAsync(HttpMethod.Post, "api/campaigns", body, cancellationToken);
            return ProviderHttp.Long(created?["data"]?["id"])?.ToString(CultureInfo.InvariantCulture)
                ?? throw new NewsletterProviderException("listmonk did not return the new campaign's id.");
        }

        await SendAsync(HttpMethod.Put, $"api/campaigns/{Id(campaignId)}", body, cancellationToken);
        return campaignId;
    }

    public async Task SendTestAsync(string campaignId, CampaignContent content, IReadOnlyList<string> emails, CancellationToken cancellationToken = default)
    {
        // listmonk only test-sends to addresses that already exist as subscribers.
        var body = CampaignBody(content);
        body["subscribers"] = emails.ToArray();
        await SendAsync(HttpMethod.Post, $"api/campaigns/{Id(campaignId)}/test", body, cancellationToken);
    }

    public Task StartCampaignAsync(string campaignId, CancellationToken cancellationToken = default) =>
        SendAsync(HttpMethod.Put, $"api/campaigns/{Id(campaignId)}/status", new { status = "running" }, cancellationToken);

    public async Task<CampaignStatus> GetCampaignAsync(string campaignId, CancellationToken cancellationToken = default)
    {
        var id = Id(campaignId);
        var data = (await SendAsync(HttpMethod.Get, $"api/campaigns/{id}", null, cancellationToken))?["data"];

        var state = ProviderHttp.Str(data?["status"]) switch
        {
            "draft" => ProviderCampaignState.Draft,
            "scheduled" => ProviderCampaignState.Scheduled,
            "running" => ProviderCampaignState.Running,
            "paused" => ProviderCampaignState.Paused,
            "finished" => ProviderCampaignState.Finished,
            "cancelled" => ProviderCampaignState.Cancelled,
            _ => ProviderCampaignState.Unknown,
        };

        var stats = new NewsletterStats
        {
            Recipients = ProviderHttp.Long(data?["to_send"]),
            Sent = ProviderHttp.Long(data?["sent"]),
        };

        if (state is ProviderCampaignState.Running or ProviderCampaignState.Paused or ProviderCampaignState.Finished)
        {
            // Analytics are counted per day; ask for the whole life of the campaign.
            var from = DateTime.TryParse(ProviderHttp.Str(data?["created_at"]), CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out var created)
                ? created.AddDays(-1)
                : _time.GetUtcNow().UtcDateTime.AddYears(-1);
            var to = _time.GetUtcNow().UtcDateTime.AddDays(1);

            stats.Opens = await CountAsync("views", id, from, to, cancellationToken);
            stats.Clicks = await CountAsync("clicks", id, from, to, cancellationToken);
            stats.Bounces = await CountAsync("bounces", id, from, to, cancellationToken);
        }

        return new CampaignStatus(state, stats);
    }

    public async Task UpsertSubscriberAsync(SubscriberRequest request, CancellationToken cancellationToken = default)
    {
        var lists = request.ListIds.Distinct().ToArray();
        var created = await SendAsync(
            HttpMethod.Post,
            "api/subscribers",
            new
            {
                email = request.Email,
                name = string.IsNullOrWhiteSpace(request.Name) ? request.Email : request.Name,
                status = "enabled",
                lists,
                attribs = request.Attributes,
                preconfirm_subscriptions = !request.DoubleOptIn,
            },
            cancellationToken,
            HttpStatusCode.Conflict);

        if (!ProviderHttp.IsStatus(created, HttpStatusCode.Conflict))
        {
            return;
        }

        // Already a subscriber: merge the attributes and add the lists, keeping the others.
        var query = Uri.EscapeDataString($"subscribers.email = '{request.Email.Trim().ToLowerInvariant().Replace("'", "''")}'");
        var found = await SendAsync(HttpMethod.Get, $"api/subscribers?per_page=1&query={query}", null, cancellationToken);
        var existing = (found?["data"]?["results"] as JsonArray)?.FirstOrDefault()
            ?? throw new NewsletterProviderException("listmonk reported the subscriber exists but did not find it.");

        var subscriberId = ProviderHttp.Long(existing["id"])!.Value;
        var attribs = existing["attribs"] as JsonObject ?? [];
        foreach (var (key, value) in request.Attributes)
        {
            attribs[key] = value is null ? null : JsonValue.Create(value.ToString());
        }

        var currentLists = (existing["lists"] as JsonArray ?? [])
            .Select(l => (int)(ProviderHttp.Long(l?["id"]) ?? 0))
            .Where(id => id != 0);

        await SendAsync(
            HttpMethod.Put,
            $"api/subscribers/{subscriberId}",
            new
            {
                email = ProviderHttp.Str(existing["email"]),
                name = string.IsNullOrWhiteSpace(request.Name) ? ProviderHttp.Str(existing["name"]) : request.Name,
                status = ProviderHttp.Str(existing["status"]),
                lists = currentLists.Union(lists).ToArray(),
                attribs,
                preconfirm_subscriptions = !request.DoubleOptIn,
            },
            cancellationToken);

        // A fresh subscription counts as fresh consent, also for lists they once left.
        await SendAsync(
            HttpMethod.Put,
            "api/subscribers/lists",
            new
            {
                ids = new[] { subscriberId },
                action = "add",
                target_list_ids = lists,
                status = request.DoubleOptIn ? "unconfirmed" : "confirmed",
            },
            cancellationToken);
    }

    private Dictionary<string, object?> CampaignBody(CampaignContent content)
    {
        var body = new Dictionary<string, object?>
        {
            ["name"] = content.Name,
            ["subject"] = content.Subject,
            ["lists"] = content.ListIds.ToArray(),
            ["from_email"] = $"{content.FromName} <{content.FromEmail}>",
            ["content_type"] = "html",
            ["body"] = content.Html,
            ["type"] = "regular",
            ["messenger"] = "email",
        };

        if (options.TemplateId is { } templateId)
        {
            body["template_id"] = templateId;
        }

        return body;
    }

    private async Task<long?> CountAsync(string type, string id, DateTime from, DateTime to, CancellationToken cancellationToken)
    {
        var json = await SendAsync(
            HttpMethod.Get,
            $"api/campaigns/analytics/{type}?id={id}&from={from:yyyy-MM-dd}&to={to:yyyy-MM-dd}",
            null,
            cancellationToken);

        return json?["data"] is JsonArray rows ? rows.Sum(r => ProviderHttp.Long(r?["count"]) ?? 0) : null;
    }

    private Task<JsonNode?> SendAsync(HttpMethod method, string path, object? body, CancellationToken cancellationToken, params HttpStatusCode[] allowedErrors) =>
        ProviderHttp.SendAsync(
            http,
            method,
            new Uri(_base, path),
            r => r.Headers.TryAddWithoutValidation("Authorization", $"token {options.Username}:{options.Token}"),
            body,
            "listmonk",
            cancellationToken,
            allowedErrors);

    private static string Id(string campaignId) =>
        long.TryParse(campaignId, NumberStyles.None, CultureInfo.InvariantCulture, out _)
            ? campaignId
            : throw new NewsletterProviderException($"'{campaignId}' is not a listmonk campaign id.");
}
