using AltiBiz.OrchardCore.Newsletter.Controllers;
using AltiBiz.OrchardCore.Newsletter.Providers;
using Xunit;

namespace AltiBiz.OrchardCore.Newsletter.Tests;

public sealed class BrevoProviderTests
{
    private static readonly CampaignContent Content = new("March", "Hello", "<p>Hi</p>", [3], "UGP", "news@example.com");

    private static BrevoProvider Provider(FakeHttp http, int? doiTemplate = null) =>
        new(http.Client(), new BrevoOptions("key-1", doiTemplate, "https://example.com/thanks", "https://api.brevo.test/v3/"));

    [Fact]
    public async Task Lists_are_paged_and_use_the_api_key_header()
    {
        var firstPage = string.Join(",", Enumerable.Range(1, 50).Select(i => $$"""{"id":{{i}},"name":"L{{i:00}}","uniqueSubscribers":{{i}}}"""));
        var http = new FakeHttp()
            .On("GET /v3/contacts/lists?limit=50&offset=0", $$"""{"count":51,"lists":[{{firstPage}}]}""")
            .On("GET /v3/contacts/lists?limit=50&offset=50", """{"count":51,"lists":[{"id":51,"name":"L51","totalSubscribers":51}]}""");

        var lists = await Provider(http).GetListsAsync();

        Assert.Equal(51, lists.Count);
        Assert.Equal(51, lists.Single(l => l.Id == 51).SubscriberCount);
        Assert.All(http.Requests, r => Assert.Equal("key-1", r.Headers["api-key"]));
    }

    [Fact]
    public async Task Campaign_is_created_then_tested_then_sent_now()
    {
        var http = new FakeHttp()
            .On("POST /v3/emailCampaigns", """{"id":77}""")
            .On("POST /v3/emailCampaigns/77/sendTest", "")
            .On("POST /v3/emailCampaigns/77/sendNow", "");
        var provider = Provider(http);

        var id = await provider.SaveCampaignAsync(null, Content);
        await provider.SendTestAsync(id, Content, ["a@example.com"]);
        await provider.StartCampaignAsync(id);

        Assert.Equal("77", id);
        var body = http.Single("POST /v3/emailCampaigns").Body!;
        Assert.Equal("<p>Hi</p>", (string?)body["htmlContent"]);
        Assert.Equal("news@example.com", (string?)body["sender"]!["email"]);
        Assert.Equal("[3]", body["recipients"]!["listIds"]!.ToJsonString());
        Assert.Equal("""["a@example.com"]""", http.Single("POST /v3/emailCampaigns/77/sendTest").Body!["emailTo"]!.ToJsonString());
        Assert.Null(http.Single("POST /v3/emailCampaigns/77/sendNow").Body);
    }

    [Fact]
    public async Task Global_stats_are_mapped()
    {
        var http = new FakeHttp().On("GET /v3/emailCampaigns/77", """
            {"status":"sent","statistics":{"globalStats":{"sent":13000,"delivered":12900,"uniqueViews":5100,"uniqueClicks":800,
              "hardBounces":60,"softBounces":40,"unsubscriptions":25,"complaints":3}}}
            """);

        var status = await Provider(http).GetCampaignAsync("77");

        Assert.Equal(ProviderCampaignState.Finished, status.State);
        Assert.Equal(12900, status.Stats.Delivered);
        Assert.Equal(5100, status.Stats.Opens);
        Assert.Equal(800, status.Stats.Clicks);
        Assert.Equal(100, status.Stats.Bounces);
        Assert.Equal(25, status.Stats.Unsubscribes);
        Assert.Equal(3, status.Stats.Complaints);
    }

    [Fact]
    public async Task Per_list_stats_are_summed_when_global_stats_are_empty()
    {
        var http = new FakeHttp().On("GET /v3/emailCampaigns/77", """
            {"status":"in_process","statistics":{"globalStats":{},"campaignStats":[
              {"listId":1,"sent":100,"delivered":98,"uniqueViews":40},{"listId":2,"sent":50,"delivered":50,"uniqueViews":10}]}}
            """);

        var status = await Provider(http).GetCampaignAsync("77");

        Assert.Equal(ProviderCampaignState.Running, status.State);
        Assert.Equal(150, status.Stats.Sent);
        Assert.Equal(148, status.Stats.Delivered);
        Assert.Equal(50, status.Stats.Opens);
    }

    [Fact]
    public async Task Subscriber_without_double_opt_in_template_is_upserted_directly()
    {
        var http = new FakeHttp().On("POST /v3/contacts", """{"id":1}""");

        await Provider(http).UpsertSubscriberAsync(new SubscriberRequest { Email = "ana@example.com", Name = "Ana", ListIds = [3], DoubleOptIn = true });

        var body = http.Single("POST /v3/contacts").Body!;
        Assert.Equal(true, (bool?)body["updateEnabled"]);
        Assert.Equal("Ana", (string?)body["attributes"]!["FIRSTNAME"]);
    }

    [Fact]
    public async Task Subscriber_with_double_opt_in_template_gets_a_confirmation_email()
    {
        var http = new FakeHttp().On("POST /v3/contacts/doubleOptinConfirmation", "");

        await Provider(http, doiTemplate: 12).UpsertSubscriberAsync(new SubscriberRequest { Email = "ana@example.com", ListIds = [3], DoubleOptIn = true });

        var body = http.Single("POST /v3/contacts/doubleOptinConfirmation").Body!;
        Assert.Equal(12, (int?)body["templateId"]);
        Assert.Equal("[3]", body["includeListIds"]!.ToJsonString());
        Assert.Equal("https://example.com/thanks", (string?)body["redirectionUrl"]);
    }

    [Theory]
    [InlineData("/petition", "/petition?newsletter=ok")]
    [InlineData("/petition?x=1", "/petition?x=1&newsletter=ok")]
    [InlineData("/petition#newsletter-3", "/petition?newsletter=ok#newsletter-3")]
    public void Subscribe_result_is_added_before_the_fragment(string url, string expected) =>
        Assert.Equal(expected, NewsletterSubscribeController.WithResult(url, "ok"));
}
