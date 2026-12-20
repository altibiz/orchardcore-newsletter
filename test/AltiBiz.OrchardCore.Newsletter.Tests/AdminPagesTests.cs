using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.TestHost;
using Xunit;

namespace AltiBiz.OrchardCore.Newsletter.Tests;

/// <summary>Signs in as the admin and renders every page of the module.</summary>
public sealed partial class AdminPagesTests
{
    [Fact]
    public async Task Admin_pages_render_for_the_admin()
    {
        await using var site = await TestSite.StartAsync(FakeListmonkLists());
        await DispatchFlowTests.ConfigureAsync(site);
        var id = await DispatchFlowTests.CreateNewsletterAsync(site, publish: true);
        var client = await site.SignInAsync();

        var dashboard = await GetOkAsync(client, "/Admin/Newsletters/Index", site.Logs);
        Assert.Contains("No newsletter was tested or sent yet", dashboard);

        var review = await GetOkAsync(client, $"/Admin/Newsletters/Review/{id}", site.Logs);
        Assert.Contains("News for December", review);
        Assert.Contains("srcdoc=", review);
        Assert.Contains("Newsletter", review); // the list name from listmonk
        Assert.Contains("13", review);         // its subscriber count

        var settings = await GetOkAsync(client, "/Admin/Settings/newsletter", site.Logs);
        Assert.Contains("https://listmonk.test", settings);
        Assert.Contains("(stored, leave empty to keep)", settings);
        Assert.DoesNotContain("secret", settings);

        var edit = await GetOkAsync(client, $"/Admin/Contents/ContentItems/{id}/Edit", site.Logs);
        Assert.Contains("Send to lists", edit);
        Assert.Contains($"/Admin/Newsletters/Review/{id}", edit);
        Assert.Contains("NewsletterPart.ListIds", edit);

        var list = await GetOkAsync(client, "/Admin/Contents/ContentItems/Newsletter", site.Logs);
        Assert.Contains("Not sent", list);
    }

    private static FakeHttp FakeListmonkLists() => new FakeHttp()
        .On("GET /api/lists", """{"data":{"results":[{"id":3,"name":"Newsletter","subscriber_count":13000}]}}""");

    private static async Task<string> GetOkAsync(HttpClient client, string url, LogSink logs)
    {
        var response = await client.GetAsync(url);
        var html = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{url} returned {(int)response.StatusCode}: {html[..Math.Min(html.Length, 2000)]}\n{string.Join("\n", logs.Messages)}");
        return html;
    }
}

public static partial class TestSiteSignIn
{
    /// <summary>Signs in through the login form and returns a client that keeps the cookies.</summary>
    public static async Task<HttpClient> SignInAsync(this TestSite site)
    {
        var (client, token) = await site.AnonymousClientAsync();
        var form = await client.GetStringAsync("/Login");

        var fields = new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            [FieldName(form, "UserName")] = "admin",
            [FieldName(form, "Password")] = "Newsletter-Tests-1",
        };

        var response = await client.PostAsync("/Login", new FormUrlEncodedContent(fields));
        Assert.True(response.StatusCode is HttpStatusCode.Redirect or HttpStatusCode.Found, $"Login returned {(int)response.StatusCode}");
        return client;
    }

    /// <summary>A cookie-keeping client and an anti-forgery token taken from the login page.</summary>
    public static async Task<(HttpClient Client, string Token)> AnonymousClientAsync(this TestSite site)
    {
        var client = new HttpClient(new CookieHandler(site.Server.CreateHandler())) { BaseAddress = new Uri("http://localhost") };
        var form = await client.GetStringAsync("/Login");
        return (client, Token().Match(form).Groups[1].Value);
    }

    private static string FieldName(string html, string suffix) =>
        Regex.Match(html, $"name=\"([A-Za-z.]*{suffix})\"").Groups[1].Value is { Length: > 0 } name
            ? name
            : throw new InvalidOperationException($"No {suffix} field on the login page.");

    [GeneratedRegex("name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"")]
    private static partial Regex Token();

    private sealed class CookieHandler(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        private readonly CookieContainer _cookies = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var header = _cookies.GetCookieHeader(request.RequestUri!);
            if (header.Length > 0)
            {
                request.Headers.Add("Cookie", header);
            }

            var response = await base.SendAsync(request, cancellationToken);
            if (response.Headers.TryGetValues("Set-Cookie", out var setCookies))
            {
                foreach (var cookie in setCookies)
                {
                    _cookies.SetCookies(request.RequestUri!, cookie);
                }
            }

            return response;
        }
    }
}
