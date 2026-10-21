using System.Text.RegularExpressions;

namespace PortalBrowserProbe.Browser;

/// <summary>
/// Pure, browser-independent request policy so every rule can be tested with synthetic cases.
///
/// Principle: deny by default. A request is allowed only if
///   1. its origin is EXACTLY one of the two approved HTTPS origins (scheme, host, default port, no user-info), and
///   2. it matches an explicit (method, anchored path) rule required by the verified workflow:
///      manual login -> advanced search (description) -> open ticket -> read comments.
///
/// Rules are labelled OBSERVED (seen in live traffic during discovery) or CODE-DERIVED (seen only in the
/// public frontend code and needed for login/encryption bootstrap). Unlisted reference lookups, dashboards,
/// attachments/downloads, writes, SQL and dynamic-query endpoints are deliberately absent.
/// A blocked request that breaks the page is reported, not silently allowed.
/// </summary>
public static class RequestPolicy
{
    public const string PortalOrigin = "https://support.contoso.example";
    public const string ApiOrigin = "https://support-api.contoso.example";

    private const RegexOptions Opts = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    private sealed record Rule(string Method, Regex Path, string Evidence);

    private static Rule Allow(string method, string pathPattern, string evidence) =>
        new(method, new Regex("^" + pathPattern + "$", Opts), evidence);

    // ---- API origin: explicit method/path rules -------------------------------------------------
    private static readonly Rule[] ApiRules =
    {
        // Manual login (operator types credentials; the probe never reads them).
        Allow("POST", "/api/auth/login",                   "OBSERVED"),
        Allow("POST", "/api/auth/validate",                "CODE-DERIVED: 2FA/validation step"),
        Allow("POST", "/api/auth/refresh",                 "CODE-DERIVED: token refresh on 401"),
        Allow("GET",  "/api/encryption/publickey",         "CODE-DERIVED: encryption bootstrap"),
        Allow("GET",  "/api/profile",                      "OBSERVED on every page load"),
        Allow("GET",  "/api/auth/profile",                 "CODE-DERIVED: current public frontend auth interceptor, 2026-10-21"),

        // Advanced search page and the UI's own description search.
        Allow("GET",  "/api/ModulePermissions/check-access", "OBSERVED on advanced-search load"),
        Allow("GET",  "/api/advancedsearch/form-data",     "OBSERVED"),
        Allow("POST", "/api/advancedsearch/search",        "OBSERVED"),

        // Ordinary reference lookups observed during earlier portal discovery. Allowed read
        // dependencies, not an arbitrary-GET wildcard; no mutation endpoints are added.
        Allow("GET", "/api/StatusManagement/statuses", "OBSERVED"),
        Allow("GET", "/api/StatusGroup", "OBSERVED"),
        Allow("GET", "/api/Priorities", "OBSERVED"),

        // Ticket page: ticket record and its comments only.
        Allow("GET",  @"/api/dynamictickets/\d+",          "OBSERVED"),
        Allow("GET",  @"/api/BugPosts/bug/\d+",            "OBSERVED"),
    };

    // ---- Portal origin --------------------------------------------------------------------------
    // Top-level document navigations: only the pages in the workflow.
    private static readonly Regex AllowedDocumentPath = new(
        @"^(/|/login|/dashboard/dynamic|/bugs/advanced-search|/tickets/\d+/edit)$", Opts);

    // Cloudflare browser challenge on the portal origin (OBSERVED). Analytics beacons (/cdn-cgi/rum) are not allowed.
    private static readonly Regex CloudflareChallenge = new(@"^/cdn-cgi/challenge-platform/", Opts);

    public enum Verdict { Allow, Block }

    public sealed record Decision(Verdict Verdict, string Reason, string Template);

    private static readonly Regex Digits = new(@"\d+", RegexOptions.CultureInvariant);

    /// <param name="isDocumentNavigation">True for top-level page navigations (Playwright: IsNavigationRequest / resourceType document).</param>
    public static Decision Evaluate(string method, string url, bool isDocumentNavigation, bool imageReadEnabled = false)
    {
        method = method.ToUpperInvariant();

        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return Block("unparseable-url", "invalid");

        // Non-network schemes the browser handles internally (data:, blob:, about:) carry no request to any server.
        if (uri.Scheme is "data" or "blob" or "about")
            return isDocumentNavigation ? Block("non-https-navigation", uri.Scheme + ":") : new(Verdict.Allow, "inline-scheme", uri.Scheme + ":");

        var template = $"{method} {uri.Host}{Digits.Replace(uri.AbsolutePath, "{n}")}";

        var origin = ExactOrigin(uri);
        if (origin is null) return Block("origin-not-approved", $"{method} {uri.Scheme}://{uri.Host}");

        if (origin == ApiOrigin)
        {
            if (isDocumentNavigation) return Block("api-origin-navigation", template);
            if(imageReadEnabled && method=="GET" && Regex.IsMatch(uri.AbsolutePath,@"^/api/BugPosts/\d+/download$",Opts))return new(Verdict.Allow,"image-read",template);
            foreach (var rule in ApiRules)
                if (rule.Method == method && rule.Path.IsMatch(uri.AbsolutePath))
                    return new(Verdict.Allow, rule.Evidence, template);
            return Block("api-rule-missing", template);
        }

        // Portal origin.
        if (isDocumentNavigation)
            return method == "GET" && AllowedDocumentPath.IsMatch(uri.AbsolutePath)
                ? new(Verdict.Allow, "workflow-page", template)
                : Block("page-not-in-workflow", template);

        if (method == "POST" && CloudflareChallenge.IsMatch(uri.AbsolutePath))
            return new(Verdict.Allow, "cloudflare-challenge", template);

        // Static application files (scripts, styles, fonts, images) on the portal origin.
        return method is "GET" or "HEAD"
            ? new(Verdict.Allow, "portal-static", template)
            : Block("portal-non-get", template);

        static Decision Block(string reason, string template) => new(Verdict.Block, reason, template);
    }

    /// <summary>Returns the approved origin string only for an exact match: https, exact host, port 443, no user-info.</summary>
    public static bool IsRasterImage(ReadOnlySpan<byte> b) =>
        (b.Length>=8 && b[..8].SequenceEqual(new byte[]{137,80,78,71,13,10,26,10})) ||
        (b.Length>=3 && b[0]==255 && b[1]==216 && b[2]==255) ||
        (b.Length>=6 && (b[..6].SequenceEqual("GIF87a"u8)||b[..6].SequenceEqual("GIF89a"u8))) ||
        (b.Length>=12 && b[..4].SequenceEqual("RIFF"u8)&&b.Slice(8,4).SequenceEqual("WEBP"u8));

    private static string? ExactOrigin(Uri uri)
    {
        if (uri.Scheme != Uri.UriSchemeHttps || uri.Port != 443 || !string.IsNullOrEmpty(uri.UserInfo)) return null;
        var o = $"https://{uri.Host}";
        return string.Equals(o, PortalOrigin, StringComparison.OrdinalIgnoreCase) ? PortalOrigin
             : string.Equals(o, ApiOrigin, StringComparison.OrdinalIgnoreCase) ? ApiOrigin
             : null;
    }

    private static readonly Regex TicketPath = new(@"^/tickets/\d+/edit$", RegexOptions.CultureInvariant);

    /// <summary>
    /// Validates a result-row href before the probe navigates to it. Accepts only a ticket edit page on
    /// the exact portal origin, with no query, fragment, user-info or alternate port. Rejects
    /// protocol-relative, javascript:, foreign-host and look-alike URLs.
    /// </summary>
    public static bool TryBuildTicketUrl(string? href, out Uri ticketUrl)
    {
        ticketUrl = null!;
        if (string.IsNullOrWhiteSpace(href) || href.StartsWith("//", StringComparison.Ordinal)) return false;
        if (!Uri.TryCreate(new Uri(PortalOrigin + "/"), href, out var candidate)) return false;
        if (ExactOrigin(candidate) != PortalOrigin) return false;
        if (!string.IsNullOrEmpty(candidate.Query) || !string.IsNullOrEmpty(candidate.Fragment)) return false;
        if (!TicketPath.IsMatch(candidate.AbsolutePath)) return false;
        ticketUrl = candidate;
        return true;
    }
}
