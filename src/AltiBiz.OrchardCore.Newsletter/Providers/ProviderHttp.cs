using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AltiBiz.OrchardCore.Newsletter.Providers;

/// <summary>Shared JSON-over-HTTP plumbing for the providers.</summary>
internal static class ProviderHttp
{
    private static readonly JsonSerializerOptions s_json = new(JsonSerializerDefaults.Web);

    public static async Task<JsonNode?> SendAsync(
        HttpClient http,
        HttpMethod method,
        Uri url,
        Action<HttpRequestMessage> authorize,
        object? body,
        string providerName,
        CancellationToken cancellationToken,
        params HttpStatusCode[] allowedErrors)
    {
        using var request = new HttpRequestMessage(method, url);
        authorize(request);
        request.Headers.Accept.ParseAdd("application/json");

        if (body is not null)
        {
            request.Content = new StringContent(JsonSerializer.Serialize(body, s_json), Encoding.UTF8, "application/json");
        }

        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(request, cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            throw new NewsletterProviderException($"{providerName} could not be reached: {ex.Message}", ex);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            // The request may still have reached the service: check it there before retrying a send.
            throw new NewsletterProviderException($"{providerName} did not answer in time ({method} {url.AbsolutePath}). Check the campaign there before trying again.", ex);
        }

        using (response)
        {
            var text = await response.Content.ReadAsStringAsync(cancellationToken);

            if (!response.IsSuccessStatusCode && !allowedErrors.Contains(response.StatusCode))
            {
                throw new NewsletterProviderException(
                    $"{providerName} returned {(int)response.StatusCode} {response.ReasonPhrase} for {method} {url.AbsolutePath}: {Truncate(text, 500)}");
            }

            if (!response.IsSuccessStatusCode)
            {
                return new JsonObject { ["__status"] = (int)response.StatusCode };
            }

            return string.IsNullOrWhiteSpace(text) ? null : JsonNode.Parse(text);
        }
    }

    public static bool IsStatus(JsonNode? node, HttpStatusCode status) =>
        node is JsonObject o && o.TryGetPropertyValue("__status", out var s) && s?.GetValue<int>() == (int)status;

    public static long? Long(JsonNode? node)
    {
        if (node is not JsonValue value)
        {
            return null;
        }

        if (value.TryGetValue<long>(out var l))
        {
            return l;
        }

        if (value.TryGetValue<double>(out var d))
        {
            return (long)d;
        }

        return value.TryGetValue<string>(out var s) && long.TryParse(s, out l) ? l : null;
    }

    public static string? Str(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out var s) ? s : node?.ToJsonString();

    private static string Truncate(string text, int max) => text.Length <= max ? text : text[..max] + "…";
}
