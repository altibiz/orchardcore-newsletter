using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace AltiBiz.OrchardCore.Newsletter.Tests;

public sealed record RecordedRequest(HttpMethod Method, string PathAndQuery, IReadOnlyDictionary<string, string> Headers, JsonNode? Body);

/// <summary>Answers requests from a route table ("METHOD /path?query" prefix → status + JSON) and records them.</summary>
public sealed class FakeHttp : HttpMessageHandler
{
    private readonly List<(string Route, HttpStatusCode Status, string Body)> _routes = [];

    public List<RecordedRequest> Requests { get; } = [];

    public FakeHttp On(string route, string json, HttpStatusCode status = HttpStatusCode.OK)
    {
        _routes.Add((route, status, json));
        return this;
    }

    public HttpClient Client() => new(this);

    /// <summary>The one request to exactly this path (or, when the route has a '?', starting with it).</summary>
    public RecordedRequest Single(string route)
    {
        var space = route.IndexOf(' ');
        var target = route[(space + 1)..];
        return Requests.Single(r => r.Method.Method == route[..space] && (target.Contains('?')
            ? r.PathAndQuery.StartsWith(target, StringComparison.Ordinal)
            : r.PathAndQuery.Split('?')[0] == target));
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = request.Content is null ? null : JsonNode.Parse(await request.Content.ReadAsStringAsync(cancellationToken));
        var headers = request.Headers.ToDictionary(h => h.Key, h => string.Join(",", h.Value), StringComparer.OrdinalIgnoreCase);
        var recorded = new RecordedRequest(request.Method, request.RequestUri!.PathAndQuery, headers, body);
        Requests.Add(recorded);

        // Most specific (longest) route first.
        var match = _routes.Where(r => Matches(recorded, r.Route)).OrderByDescending(r => r.Route.Length).FirstOrDefault();
        if (match.Route is null)
        {
            return new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent($"no route for {request.Method} {recorded.PathAndQuery}") };
        }

        return new HttpResponseMessage(match.Status) { Content = new StringContent(match.Body, Encoding.UTF8, "application/json") };
    }

    private static bool Matches(RecordedRequest request, string route)
    {
        var space = route.IndexOf(' ');
        return request.Method.Method == route[..space] && request.PathAndQuery.StartsWith(route[(space + 1)..], StringComparison.Ordinal);
    }
}
