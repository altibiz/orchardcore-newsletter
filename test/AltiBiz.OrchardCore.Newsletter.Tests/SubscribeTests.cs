using System.Net;
using AltiBiz.OrchardCore.Newsletter.Models;
using Microsoft.Extensions.DependencyInjection;
using OrchardCore.Entities;
using OrchardCore.Settings;
using Xunit;

namespace AltiBiz.OrchardCore.Newsletter.Tests;

/// <summary>The public subscribe endpoint, against a fake listmonk.</summary>
public sealed class SubscribeTests
{
    private static async Task<TestSite> StartAsync()
    {
        var site = await TestSite.StartAsync(new FakeHttp().On("POST /api/subscribers", """{"data":{"id":1}}"""));
        await DispatchFlowTests.ConfigureAsync(site);
        await site.InTenantAsync(async sp =>
        {
            var siteService = sp.GetRequiredService<ISiteService>();
            var siteSettings = await siteService.LoadSiteSettingsAsync();
            var settings = siteSettings.GetOrCreate<NewsletterSettings>();
            settings.PublicListIds = [3];
            siteSettings.Put(settings);
            await siteService.UpdateSiteSettingsAsync(siteSettings);
        });
        return site;
    }

    private static async Task<HttpResponseMessage> PostAsync(TestSite site, Dictionary<string, string> fields)
    {
        var (client, token) = await site.AnonymousClientAsync();
        fields["__RequestVerificationToken"] = token;
        fields.TryAdd("ReturnUrl", "/petition#newsletter-3");
        return await client.PostAsync("/newsletter/subscribe", new FormUrlEncodedContent(fields));
    }

    [Fact]
    public async Task Subscription_with_consent_reaches_listmonk_with_the_consent_record()
    {
        await using var site = await StartAsync();

        var response = await PostAsync(site, new()
        {
            ["Email"] = "ana@example.com",
            ["Name"] = "Ana",
            ["ListId"] = "3",
            ["Consent"] = "true",
            ["ConsentText"] = "I want updates about the petition.",
            ["Source"] = "Petition: clean rivers",
        });

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/petition?newsletter=ok#newsletter-3", response.Headers.Location!.OriginalString);

        var body = site.Http.Single("POST /api/subscribers").Body!;
        Assert.Equal("ana@example.com", (string?)body["email"]);
        Assert.Equal("[3]", body["lists"]!.ToJsonString());
        Assert.Equal(false, (bool?)body["preconfirm_subscriptions"]);
        Assert.Equal("Petition: clean rivers", (string?)body["attribs"]!["consent_source"]);
        Assert.Equal("I want updates about the petition.", (string?)body["attribs"]!["consent_text"]);
        Assert.NotNull((string?)body["attribs"]!["consent_utc"]);
    }

    [Theory]
    [InlineData("3", "false", "ana@example.com")] // no consent
    [InlineData("9", "true", "ana@example.com")]  // list not public
    [InlineData("3", "true", "not-an-email")]
    public async Task Invalid_subscriptions_are_refused(string listId, string consent, string email)
    {
        await using var site = await StartAsync();

        var response = await PostAsync(site, new() { ["Email"] = email, ["ListId"] = listId, ["Consent"] = consent });

        Assert.Contains("newsletter=invalid", response.Headers.Location!.OriginalString);
        Assert.Empty(site.Http.Requests);
    }

    [Fact]
    public async Task Bots_filling_the_honeypot_are_ignored()
    {
        await using var site = await StartAsync();

        var response = await PostAsync(site, new() { ["Email"] = "bot@example.com", ["ListId"] = "3", ["Consent"] = "true", ["Website"] = "spam" });

        Assert.Contains("newsletter=ok", response.Headers.Location!.OriginalString);
        Assert.Empty(site.Http.Requests);
    }

    [Fact]
    public async Task Posts_without_the_anti_forgery_token_are_rejected()
    {
        await using var site = await StartAsync();

        var response = await site.Client.PostAsync("/newsletter/subscribe", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Email"] = "ana@example.com",
            ["ListId"] = "3",
            ["Consent"] = "true",
        }));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(site.Http.Requests);
    }
}
