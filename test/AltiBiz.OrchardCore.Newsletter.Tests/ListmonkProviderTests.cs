using System.Net;
using AltiBiz.OrchardCore.Newsletter.Providers;
using Xunit;

namespace AltiBiz.OrchardCore.Newsletter.Tests;

public sealed class ListmonkProviderTests
{
    private static readonly CampaignContent Content = new("March", "Hello", "<p>Hi</p>", [3, 5], "UGP", "news@example.com");

    private static ListmonkProvider Provider(FakeHttp http, int? templateId = 7) =>
        new(http.Client(), new ListmonkOptions("https://news.example.com/", "api", "secret", templateId));

    [Fact]
    public async Task Lists_are_read_with_counts_and_token_auth()
    {
        var http = new FakeHttp().On("GET /api/lists", """
            {"data":{"results":[{"id":2,"name":"Petition","subscriber_count":39000},{"id":1,"name":"Newsletter","subscriber_count":13000}]}}
            """);

        var lists = await Provider(http).GetListsAsync();

        Assert.Equal([new ProviderList(1, "Newsletter", 13000), new ProviderList(2, "Petition", 39000)], lists);
        Assert.Equal("token api:secret", http.Requests[0].Headers["Authorization"]);
    }

    [Fact]
    public async Task Creating_a_campaign_sends_html_lists_sender_and_template()
    {
        var http = new FakeHttp().On("POST /api/campaigns", """{"data":{"id":42}}""");

        var id = await Provider(http).SaveCampaignAsync(null, Content);

        Assert.Equal("42", id);
        var body = http.Single("POST /api/campaigns").Body!;
        Assert.Equal("Hello", (string?)body["subject"]);
        Assert.Equal("<p>Hi</p>", (string?)body["body"]);
        Assert.Equal("html", (string?)body["content_type"]);
        Assert.Equal("UGP <news@example.com>", (string?)body["from_email"]);
        Assert.Equal(7, (int?)body["template_id"]);
        Assert.Equal("[3,5]", body["lists"]!.ToJsonString());
    }

    [Fact]
    public async Task Updating_test_and_start_use_the_campaign_id()
    {
        var http = new FakeHttp()
            .On("PUT /api/campaigns/42", """{"data":{}}""")
            .On("POST /api/campaigns/42/test", """{"data":true}""")
            .On("PUT /api/campaigns/42/status", """{"data":{}}""");
        var provider = Provider(http, templateId: null);

        await provider.SaveCampaignAsync("42", Content);
        await provider.SendTestAsync("42", Content, ["a@example.com"]);
        await provider.StartCampaignAsync("42");

        Assert.Null(http.Single("PUT /api/campaigns/42").Body!["template_id"]);
        Assert.Equal("""["a@example.com"]""", http.Single("POST /api/campaigns/42/test").Body!["subscribers"]!.ToJsonString());
        Assert.Equal("running", (string?)http.Single("PUT /api/campaigns/42/status").Body!["status"]);
    }

    [Fact]
    public async Task Finished_campaign_reports_sent_and_summed_analytics()
    {
        var http = new FakeHttp()
            .On("GET /api/campaigns/42", """{"data":{"status":"finished","to_send":13000,"sent":12990,"created_at":"2026-12-01T10:00:00Z"}}""")
            .On("GET /api/campaigns/analytics/views", """{"data":[{"campaign_id":42,"count":4000},{"campaign_id":42,"count":1000}]}""")
            .On("GET /api/campaigns/analytics/clicks", """{"data":[{"campaign_id":42,"count":700}]}""")
            .On("GET /api/campaigns/analytics/bounces", """{"data":[]}""");

        var status = await Provider(http).GetCampaignAsync("42");

        Assert.Equal(ProviderCampaignState.Finished, status.State);
        Assert.Equal(13000, status.Stats.Recipients);
        Assert.Equal(12990, status.Stats.Sent);
        Assert.Equal(5000, status.Stats.Opens);
        Assert.Equal(700, status.Stats.Clicks);
        Assert.Equal(0, status.Stats.Bounces);
        Assert.Contains("from=2026-11-30", http.Single("GET /api/campaigns/analytics/views").PathAndQuery);
    }

    [Fact]
    public async Task Draft_campaign_does_not_ask_for_analytics()
    {
        var http = new FakeHttp().On("GET /api/campaigns/42", """{"data":{"status":"draft","to_send":0,"sent":0}}""");

        var status = await Provider(http).GetCampaignAsync("42");

        Assert.Equal(ProviderCampaignState.Draft, status.State);
        Assert.Single(http.Requests);
    }

    [Fact]
    public async Task New_subscriber_is_created_with_consent_and_double_opt_in()
    {
        var http = new FakeHttp().On("POST /api/subscribers", """{"data":{"id":9}}""");

        await Provider(http).UpsertSubscriberAsync(new SubscriberRequest
        {
            Email = "ana@example.com",
            Name = "Ana",
            ListIds = [2],
            Attributes = new Dictionary<string, object?> { ["consent_source"] = "petition" },
            DoubleOptIn = true,
        });

        var body = http.Single("POST /api/subscribers").Body!;
        Assert.Equal(false, (bool?)body["preconfirm_subscriptions"]);
        Assert.Equal("petition", (string?)body["attribs"]!["consent_source"]);
        Assert.Single(http.Requests);
    }

    [Fact]
    public async Task Existing_subscriber_keeps_lists_and_attributes_and_gets_the_new_list()
    {
        var http = new FakeHttp()
            .On("POST /api/subscribers", """{"message":"E-mail already exists."}""", HttpStatusCode.Conflict)
            .On("GET /api/subscribers?", """
                {"data":{"results":[{"id":9,"email":"ana@example.com","name":"Ana","status":"enabled",
                  "attribs":{"city":"Zagreb"},"lists":[{"id":1,"subscription_status":"confirmed"}]}]}}
                """)
            .On("PUT /api/subscribers/9", """{"data":{}}""")
            .On("PUT /api/subscribers/lists", """{"data":true}""");

        await Provider(http).UpsertSubscriberAsync(new SubscriberRequest
        {
            Email = "Ana@Example.com",
            ListIds = [2],
            Attributes = new Dictionary<string, object?> { ["consent_source"] = "petition" },
            DoubleOptIn = false,
        });

        Assert.Contains(Uri.EscapeDataString("subscribers.email = 'ana@example.com'"), http.Single("GET /api/subscribers?").PathAndQuery);

        var update = http.Single("PUT /api/subscribers/9").Body!;
        Assert.Equal("[1,2]", update["lists"]!.ToJsonString());
        Assert.Equal("Zagreb", (string?)update["attribs"]!["city"]);
        Assert.Equal("petition", (string?)update["attribs"]!["consent_source"]);

        var add = http.Single("PUT /api/subscribers/lists").Body!;
        Assert.Equal("add", (string?)add["action"]);
        Assert.Equal("confirmed", (string?)add["status"]);
        Assert.Equal("[2]", add["target_list_ids"]!.ToJsonString());
    }

    [Fact]
    public async Task Api_errors_become_readable_provider_exceptions()
    {
        var http = new FakeHttp().On("POST /api/campaigns", """{"message":"invalid from_email"}""", HttpStatusCode.BadRequest);

        var ex = await Assert.ThrowsAsync<NewsletterProviderException>(() => Provider(http).SaveCampaignAsync(null, Content));

        Assert.Contains("400", ex.Message);
        Assert.Contains("invalid from_email", ex.Message);
    }

    [Fact]
    public async Task Non_numeric_campaign_ids_are_rejected_before_any_request()
    {
        var http = new FakeHttp();

        await Assert.ThrowsAsync<NewsletterProviderException>(() => Provider(http).StartCampaignAsync("../lists"));

        Assert.Empty(http.Requests);
    }
}
