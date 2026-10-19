using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace FormsHub.KbConnector.Core;

/// <summary>Fixed read-only ReadMe operations. No caller can choose a host, method, or credential.</summary>
public sealed class ReadMeClient(HttpClient http, ReadMeSettings settings)
{
    private bool Legacy => settings.ApiGeneration == "V1";
    private string Root => Legacy ? "https://dash.readme.com/api/v1" : "https://api.readme.com/v2";
    private static readonly Regex Slug = new("^[a-z0-9][a-z0-9_-]{0,199}$", RegexOptions.CultureInvariant);
    private static readonly Regex Version = new("^[A-Za-z0-9_.-]{1,100}$", RegexOptions.CultureInvariant);

    // Unknown API generations and path-like versions must never reach the network.
    private string? ConfigurationError() => string.IsNullOrWhiteSpace(settings.ApiKey) ? "NOT_CONFIGURED"
        : settings.ApiGeneration is not ("V1" or "V2") || !Version.IsMatch(settings.Version) || settings.Version.Contains("..") ? "INVALID_CONFIGURATION" : null;

    /// <summary>Read one public article; reject unsafe IDs, wrong projects, and missing visibility.</summary>
    public async Task<FetchResult> GetArticleAsync(string id, CancellationToken ct = default)
    {
        if (id is null || !Slug.IsMatch(id)) return new("ERROR", null, "INVALID_INPUT");
        if (ConfigurationError() is { } config) return new("ERROR", null, config);
        try
        {
            // Legacy keys are project-scoped, but verify the project before using their content.
            if (Legacy && settings.VerifyProject)
            {
                using var meta = await ReadAsync(HttpMethod.Get, Root, ct);
                if (Value(meta.RootElement, "subdomain") != "formshub") return new("ERROR", null, "PROJECT_MISMATCH");
            }
            var path = Legacy ? $"{Root}/docs/{id}" : $"{Root}/branches/{Uri.EscapeDataString(settings.Version)}/guides/{id}?expand_reusable_content=true";
            using var doc = await ReadAsync(HttpMethod.Get, path, ct);
            var data = Legacy ? doc.RootElement : doc.RootElement.GetProperty("data");
            if (!Legacy && settings.VerifyProject && Nested(data, "project", "subdomain") != "formshub") return new("ERROR", null, "PROJECT_MISMATCH");
            // Missing visibility is deliberately denied, rather than assumed public.
            bool publicPage = Legacy
                ? data.TryGetProperty("hidden", out var hidden) && hidden.ValueKind == JsonValueKind.False
                : Nested(data, "privacy", "view") == "public";
            if (!publicPage) return new("ERROR", null, "CONTENT_NOT_APPROVED");
            if (!Legacy && data.TryGetProperty("processing_status", out var processing) && processing.ValueKind != JsonValueKind.Null) return new("ERROR", null, "CONTENT_INCOMPLETE");
            if (Value(data, "type") == "link") return new("ERROR", null, "CONTENT_NOT_APPROVED");
            string? body = Legacy ? Value(data, "body") : Nested(data, "content", "body");
            if (string.IsNullOrWhiteSpace(body)) return new("ERROR", null, "CONTENT_INCOMPLETE");
            return new("OK", new(id, Value(data, "title") ?? id, body, $"https://docs.contoso.example/docs/{id}", DateTimeOffset.UtcNow, Value(data, Legacy ? "updatedAt" : "updated_at")), null);
        }
        catch (ReadMeFailure e) { return new("ERROR", null, e.Code); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return new("ERROR", null, "UPSTREAM_TIMEOUT"); }
        catch (HttpRequestException) { return new("ERROR", null, "UPSTREAM_UNAVAILABLE"); }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException) { return new("ERROR", null, "RESPONSE_MAPPING_FAILED"); }
    }

    /// <summary>Search up to five candidates and verify each candidate through the same article policy.</summary>
    public async Task<SearchResult> SearchAsync(string question, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(question) || question.Length > 2000) return new("ERROR", [], "INVALID_INPUT");
        if (ConfigurationError() is { } config) return new("ERROR", [], config);
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(TimeSpan.FromSeconds(45));
        try
        {
            var q = Uri.EscapeDataString(question);
            // This one legacy POST is a documented read/search operation, never a generic POST proxy.
            var path = Legacy ? $"{Root}/docs/search?search={q}" : $"{Root}/search?query={q}&section=guides&version={Uri.EscapeDataString(settings.Version)}&per_page=5";
            using var doc = await ReadAsync(Legacy ? HttpMethod.Post : HttpMethod.Get, path, budget.Token);
            JsonElement hits;
            if (doc.RootElement.ValueKind == JsonValueKind.Array) hits = doc.RootElement;
            else if (doc.RootElement.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array) hits = data;
            else throw new ReadMeFailure("RESPONSE_MAPPING_FAILED");
            var results = new List<Hit>();
            foreach (var item in hits.EnumerateArray().Take(5))
            {
                var id = Value(item, "slug");
                if (id is null || !Slug.IsMatch(id)) continue;
                // Search metadata alone is not an access check: read each candidate and enforce visibility.
                var fetched = await GetArticleAsync(id, budget.Token);
                if (fetched.ErrorCode is "CONTENT_NOT_APPROVED" or "PROJECT_MISMATCH" or "ARTICLE_NOT_FOUND") continue;
                if (fetched.Status != "OK") return new("ERROR", [], fetched.ErrorCode);
                var a = fetched.Article!;
                if (results.All(x => x.ArticleId != id)) results.Add(new(id, a.Title, a.CanonicalUrl));
            }
            return new(results.Count == 0 ? "EMPTY" : "OK", results, null);
        }
        catch (ReadMeFailure e) { return new("ERROR", [], e.Code); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return new("ERROR", [], "UPSTREAM_TIMEOUT"); }
        catch (HttpRequestException) { return new("ERROR", [], "UPSTREAM_UNAVAILABLE"); }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException) { return new("ERROR", [], "RESPONSE_MAPPING_FAILED"); }
    }

    private async Task<JsonDocument> ReadAsync(HttpMethod method, string url, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(method, url);
        req.Headers.Accept.Add(new("application/json"));
        req.Headers.Authorization = Legacy
            ? new("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(settings.ApiKey + ":")))
            : new("Bearer", settings.ApiKey);
        if (Legacy) req.Headers.Add("x-readme-version", settings.Version);
        using var response = await http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!response.IsSuccessStatusCode) throw new ReadMeFailure(response.StatusCode switch {
            HttpStatusCode.Unauthorized => "README_AUTH_FAILED", HttpStatusCode.Forbidden => "README_FORBIDDEN",
            HttpStatusCode.NotFound => "ARTICLE_NOT_FOUND", HttpStatusCode.TooManyRequests => "RATE_LIMITED", _ => "UPSTREAM_UNAVAILABLE" });
        // Bound response memory. Never return or log provider exception bodies or credentials.
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var bytes = new MemoryStream();
        var buffer = new byte[8192]; int count;
        while ((count = await stream.ReadAsync(buffer, ct)) > 0) {
            if (bytes.Length + count > 512 * 1024) throw new ReadMeFailure("CONTENT_INCOMPLETE");
            bytes.Write(buffer, 0, count);
        }
        return JsonDocument.Parse(bytes.ToArray());
    }
    private static string? Value(JsonElement e, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    private static string? Nested(JsonElement e, string parent, string name) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(parent, out var p) ? Value(p, name) : null;
    private sealed class ReadMeFailure(string code) : Exception { public string Code { get; } = code; }
}

/// <summary>API generation and version are server settings, never agent/tool arguments.</summary>
public sealed record ReadMeSettings(string ApiKey, string ApiGeneration = "V2", string Version = "stable", bool VerifyProject = true);
public sealed record Article(string ArticleId, string Title, string Text, string CanonicalUrl, DateTimeOffset RetrievedAt, string? UpdatedAt = null);
public sealed record Hit(string ArticleId, string Title, string CanonicalUrl);
public sealed record FetchResult(string Status, Article? Article, string? ErrorCode);
public sealed record SearchResult(string Status, IReadOnlyList<Hit> Results, string? ErrorCode);
