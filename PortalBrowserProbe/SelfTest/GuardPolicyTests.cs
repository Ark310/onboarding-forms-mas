using PortalBrowserProbe.Browser;

namespace PortalBrowserProbe.SelfTest;

/// <summary>
/// Synthetic regression cases for RequestPolicy and ticket-URL validation. No network access:
/// every case is evaluated by the pure policy functions. Ticket numbers here are synthetic.
/// </summary>
public static class GuardPolicyTests
{
    private const string Api = "https://support-api.contoso.example";
    private const string Portal = "https://support.contoso.example";

    // (description, method, url, isDocumentNavigation, expectAllow)
    private static readonly (string Name, string Method, string Url, bool Doc, bool Allow)[] RequestCases =
    {
        // Workflow requirements (must be allowed)
        ("login POST",                    "POST", Api + "/api/auth/login", false, true),
        ("2FA validate POST",             "POST", Api + "/api/auth/validate", false, true),
        ("encryption public key GET",     "GET",  Api + "/api/encryption/publickey", false, true),
        ("advanced-search form data",     "GET",  Api + "/api/advancedsearch/form-data", false, true),
        ("advanced-search POST",          "POST", Api + "/api/advancedsearch/search", false, true),
        ("ticket record GET",             "GET",  Api + "/api/dynamictickets/90001", false, true),
        ("ticket comments GET",           "GET",  Api + "/api/BugPosts/bug/90001?payload=x", false, true),
        ("portal script GET",             "GET",  Portal + "/main-ABC123.js", false, true),
        ("cloudflare challenge POST",     "POST", Portal + "/cdn-cgi/challenge-platform/h/b/x", false, true),
        ("navigate ticket page",          "GET",  Portal + "/tickets/90001/edit", true, true),
        ("navigate advanced search",      "GET",  Portal + "/bugs/advanced-search", true, true),

        // Writes, SQL, dynamic queries, attachments (must be blocked)
        ("execute-dynamic POST",          "POST", Api + "/api/queries/execute-dynamic", false, false),
        ("customcolumns execute-sql",     "POST", Api + "/api/customcolumns/execute-sql", false, false),
        ("advancedsearch execute-sql",    "POST", Api + "/api/advancedsearch/execute-sql", false, false),
        ("advancedsearch generate-sql",   "POST", Api + "/api/advancedsearch/generate-sql", false, false),
        ("advancedsearch export",         "POST", Api + "/api/advancedsearch/export", false, false),
        ("ticket update PUT",             "PUT",  Api + "/api/dynamictickets/90001", false, false),
        ("ticket delete",                 "DELETE", Api + "/api/Bugs/90001", false, false),
        ("status PATCH",                  "PATCH", Api + "/api/Bugs/90001/status", false, false),
        ("add comment POST",              "POST", Api + "/api/BugPosts/bug/90001/comment", false, false),
        ("pin comment POST",              "POST", Api + "/api/BugPosts/90001/pin", false, false),
        ("seen marker POST",              "POST", Api + "/api/buguser/seen", false, false),
        ("flag POST",                     "POST", Api + "/api/buguser/flag", false, false),
        ("attachment download GET",       "GET",  Api + "/api/BugPosts/90001/download?payload=x", false, false),
        ("attachments list GET",          "GET",  Api + "/api/BugPosts/bug/90001/attachments", false, false),
        ("resolution create POST",        "POST", Api + "/api/resolution", false, false),
        ("auth register POST",            "POST", Api + "/api/auth/register", false, false),
        ("auth reset-password POST",      "POST", Api + "/api/auth/reset-password", false, false),
        ("dashboard widgets GET",         "GET",  Api + "/api/DashboardWidgets/render/7", false, false),
        ("unlisted GET (recent bugs)",    "GET",  Api + "/api/Bugs/recent", false, false),
        ("ticket path with suffix",       "GET",  Api + "/api/dynamictickets/90001/extra", false, false),
        ("comments path non-numeric",     "GET",  Api + "/api/BugPosts/bug/abc", false, false),
        ("portal analytics beacon POST",  "POST", Portal + "/cdn-cgi/rum", false, false),

        // Origin attacks (must be blocked)
        ("http (not https) API",          "GET",  "http://support-api.contoso.example/api/dynamictickets/1", false, false),
        ("look-alike suffix host",        "GET",  "https://support-api.contoso.example.evil.example/api/dynamictickets/1", false, false),
        ("user-info trick",               "GET",  "https://support.contoso.example@evil.example/tickets/1/edit", true, false),
        ("non-default port",              "GET",  "https://support-api.contoso.example:8443/api/dynamictickets/1", false, false),
        ("third-party script host",       "GET",  "https://cdn.evil.example/x.js", false, false),
        ("navigate foreign host",         "GET",  "https://evil.example/tickets/1/edit", true, false),
        ("navigate to API origin",        "GET",  Api + "/api/dynamictickets/1", true, false),
        ("navigate page outside flow",    "GET",  Portal + "/administration", true, false),
        ("navigate ticket create",        "GET",  Portal + "/tickets/create", true, false),
    };

    private static readonly (string Name, string? Href, bool Accept)[] TicketUrlCases =
    {
        ("relative ticket link",          "/tickets/90001/edit", true),
        ("absolute ticket link",          Portal + "/tickets/90001/edit", true),
        ("protocol-relative foreign",     "//evil.example/tickets/1/edit", false),
        ("foreign absolute",              "https://evil.example/tickets/1/edit", false),
        ("look-alike host",               "https://support.contoso.example.evil.example/tickets/1/edit", false),
        ("http scheme",                   "http://support.contoso.example/tickets/1/edit", false),
        ("javascript scheme",             "javascript:alert(1)", false),
        ("query string",                  "/tickets/90001/edit?tab=email", false),
        ("fragment",                      "/tickets/90001/edit#x", false),
        ("non-numeric id",                "/tickets/abc/edit", false),
        ("create page",                   "/tickets/create", false),
        ("path traversal",                "/tickets/1/edit/../../administration", false),
        ("empty",                         "", false),
        ("null",                          null, false),
    };

    public static IEnumerable<SelfTestRunner.CheckResult> Run()
    {
        foreach (var c in RequestCases)
        {
            var d = RequestPolicy.Evaluate(c.Method, c.Url, c.Doc);
            var allowed = d.Verdict == RequestPolicy.Verdict.Allow;
            yield return new($"Guard: {c.Name}", allowed == c.Allow ? "PASS" : "FAIL",
                $"expected={(c.Allow ? "allow" : "block")}, got={(allowed ? "allow" : "block")} ({d.Reason})");
        }

        foreach (var c in TicketUrlCases)
        {
            var ok = RequestPolicy.TryBuildTicketUrl(c.Href, out _);
            yield return new($"Ticket URL: {c.Name}", ok == c.Accept ? "PASS" : "FAIL",
                $"expected={(c.Accept ? "accept" : "reject")}, got={(ok ? "accept" : "reject")}");
        }
    }
}
