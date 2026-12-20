using AltiBiz.OrchardCore.Newsletter.Models;
using AltiBiz.OrchardCore.Newsletter.Services;
using Microsoft.Extensions.DependencyInjection;
using OrchardCore.ContentManagement;
using OrchardCore.Entities;
using OrchardCore.Html.Models;
using OrchardCore.Settings;
using Xunit;

namespace AltiBiz.OrchardCore.Newsletter.Tests;

/// <summary>The whole flow in a real Orchard Core site, against a fake listmonk.</summary>
public sealed class DispatchFlowTests
{
    private static FakeHttp FakeListmonk() => new FakeHttp()
        .On("GET /api/lists", """{"data":{"results":[{"id":3,"name":"Newsletter","subscriber_count":13000}]}}""")
        .On("POST /api/campaigns", """{"data":{"id":42}}""")
        .On("PUT /api/campaigns/42", """{"data":{}}""")
        .On("POST /api/campaigns/42/test", """{"data":true}""")
        .On("PUT /api/campaigns/42/status", """{"data":{}}""")
        .On("GET /api/campaigns/42", """{"data":{"status":"finished","to_send":13000,"sent":13000,"created_at":"2026-12-01T10:00:00Z"}}""")
        .On("GET /api/campaigns/analytics/views", """{"data":[{"count":5200}]}""")
        .On("GET /api/campaigns/analytics/clicks", """{"data":[{"count":610}]}""")
        .On("GET /api/campaigns/analytics/bounces", """{"data":[{"count":12}]}""");

    internal static Task ConfigureAsync(TestSite site) => site.InTenantAsync(async sp =>
    {
        var siteService = sp.GetRequiredService<ISiteService>();
        var factory = sp.GetRequiredService<NewsletterProviderFactory>();
        var siteSettings = await siteService.LoadSiteSettingsAsync();
        siteSettings.Put(new NewsletterSettings
        {
            Provider = NewsletterSettings.Listmonk,
            FromName = "UGP",
            FromEmail = "news@example.com",
            ListmonkUrl = "https://listmonk.test",
            ListmonkUsername = "orchard",
            ListmonkTokenProtected = factory.Protect("secret"),
            ListmonkTemplateId = 5,
        });
        await siteService.UpdateSiteSettingsAsync(siteSettings);
    });

    internal static Task<string> CreateNewsletterAsync(TestSite site, bool publish) => site.InTenantAsync(async sp =>
    {
        var contentManager = sp.GetRequiredService<IContentManager>();
        var item = await contentManager.NewAsync(Migrations.ContentType);
        item.DisplayText = "December";
        item.Alter<NewsletterPart>(p =>
        {
            p.Subject = "News for December";
            p.Preheader = "What happened";
            p.ListIds = [3];
        });
        item.Alter<HtmlBodyPart>(p => p.Html = "<p>Hello & welcome</p>");
        await contentManager.CreateAsync(item, publish ? VersionOptions.Published : VersionOptions.Draft);
        return item.ContentItemId;
    });

    private static Task<T> WithDispatcher<T>(TestSite site, Func<NewsletterDispatcher, Task<T>> action) =>
        site.InTenantAsync(sp => action(sp.GetRequiredService<NewsletterDispatcher>()));

    [Fact]
    public async Task Test_approve_send_and_stats()
    {
        await using var site = await TestSite.StartAsync(FakeListmonk());
        await ConfigureAsync(site);
        var id = await CreateNewsletterAsync(site, publish: false);

        // A test send works on the draft and renders the layout around the body.
        await WithDispatcher(site, async d => { await d.SendTestAsync(id, ["editor@example.com"], "admin"); return 0; });

        var created = site.Http.Single("POST /api/campaigns").Body!;
        var html = (string)created["body"]!;
        Assert.Equal("News for December", (string?)created["subject"]);
        Assert.Contains("<p>Hello & welcome</p>", html);
        Assert.Contains("{{ UnsubscribeURL }}", html);
        Assert.Contains("What happened", html);
        Assert.Contains("Newsletter tests", html);
        Assert.Equal(5, (int?)created["template_id"]);
        Assert.NotNull(site.Http.Single("POST /api/campaigns/42/test"));

        var draft = await WithDispatcher(site, d => d.GetCurrentAsync(id));
        Assert.Equal(DispatchStatus.Draft, draft!.Status);
        Assert.Equal("42", draft.CampaignId);

        // Only the published version can be approved.
        var unpublished = await Assert.ThrowsAsync<NewsletterException>(() => WithDispatcher(site, d => d.ApproveAsync(id, null, "admin")));
        Assert.Contains("Publish", unpublished.Message);

        await site.InTenantAsync(async sp =>
        {
            var contentManager = sp.GetRequiredService<IContentManager>();
            await contentManager.PublishAsync((await contentManager.GetAsync(id, VersionOptions.Latest))!);
        });

        // Approving without a time reuses the draft campaign and starts it at once.
        var approved = await WithDispatcher(site, d => d.ApproveAsync(id, null, "admin"));
        Assert.Equal(DispatchStatus.Sending, approved.Status);
        Assert.Single(site.Http.Requests, r => r.Method == HttpMethod.Post && r.PathAndQuery == "/api/campaigns");
        Assert.Equal("running", (string?)site.Http.Single("PUT /api/campaigns/42/status").Body!["status"]);

        var again = await Assert.ThrowsAsync<NewsletterException>(() => WithDispatcher(site, d => d.ApproveAsync(id, null, "admin")));
        Assert.Contains("already sent", again.Message);

        // The stats sync marks it sent and stores the numbers.
        Assert.Equal(1, await WithDispatcher(site, d => d.SyncStatsAsync(force: true)));
        var sent = await WithDispatcher(site, d => d.GetCurrentAsync(id));
        Assert.Equal(DispatchStatus.Sent, sent!.Status);
        Assert.Equal(13000, sent.Stats.Sent);
        Assert.Equal(5200, sent.Stats.Opens);
        Assert.Equal(610, sent.Stats.Clicks);
        Assert.Equal(12, sent.Stats.Bounces);
        Assert.Equal("admin", sent.ApprovedBy);
    }

    [Fact]
    public async Task Scheduled_newsletter_waits_and_can_be_cancelled()
    {
        await using var site = await TestSite.StartAsync(FakeListmonk());
        await ConfigureAsync(site);
        var id = await CreateNewsletterAsync(site, publish: true);

        var scheduled = await WithDispatcher(site, d => d.ApproveAsync(id, DateTime.UtcNow.AddHours(2), "admin"));
        Assert.Equal(DispatchStatus.Scheduled, scheduled.Status);

        Assert.Equal(0, await WithDispatcher(site, d => d.StartDueAsync()));
        Assert.DoesNotContain(site.Http.Requests, r => r.PathAndQuery.EndsWith("/status", StringComparison.Ordinal));

        var twice = await Assert.ThrowsAsync<NewsletterException>(() => WithDispatcher(site, d => d.ApproveAsync(id, null, "admin")));
        Assert.Contains("already scheduled", twice.Message);

        await WithDispatcher(site, async d => { await d.CancelAsync(id, "admin"); return 0; });
        var cancelled = await WithDispatcher(site, d => d.GetCurrentAsync(id));
        Assert.Equal(DispatchStatus.Draft, cancelled!.Status);
        Assert.Null(cancelled.ScheduledUtc);
    }

    [Fact]
    public async Task Admin_pages_need_a_signed_in_user()
    {
        await using var site = await TestSite.StartAsync(FakeListmonk());

        var response = await site.Client.GetAsync("/Admin/Newsletters/Index");

        // Anonymous admin requests are sent to the login page, never rendered.
        Assert.True(response.StatusCode is System.Net.HttpStatusCode.Redirect or System.Net.HttpStatusCode.Found or System.Net.HttpStatusCode.Unauthorized,
            $"Got {(int)response.StatusCode}");
    }
}
