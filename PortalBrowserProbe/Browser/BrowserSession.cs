using Microsoft.Playwright;
namespace PortalBrowserProbe.Browser;

/// <summary>Owns Chrome and the request guard. The MAS uses a dedicated persistent profile;
/// legacy probes keep their temporary profiles. Downloads, service workers and recording stay off.</summary>
internal sealed class BrowserSession : IAsyncDisposable
{
    private IPlaywright? _playwright;
    private IBrowser? _browser;
    public IBrowserContext Context { get; private set; } = null!;
    public IPage Page { get; private set; } = null!;
    public int ScriptErrors { get; private set; }
    public int FailedRequests { get; private set; }
    public int? DocumentStatus { get; private set; }
    public string NetworkCode { get; private set; } = "NONE";

    public static async Task<BrowserSession> LaunchAsync(bool headless, ReadOnlyRequestGuard? guard, string? profileDirectory = null)
    {
        var session = new BrowserSession();
        try {
            session._playwright = await Playwright.CreateAsync();
            if (profileDirectory is not null) {
                PortalProfile.Restrict(profileDirectory);
                session.Context = await session._playwright.Chromium.LaunchPersistentContextAsync(profileDirectory, new() {
                    Channel = "chrome", Headless = headless, AcceptDownloads = false,
                    ServiceWorkers = ServiceWorkerPolicy.Block, Args = ["--disable-session-crashed-bubble"]
                });
            } else {
                session._browser = await session._playwright.Chromium.LaunchAsync(new() {Channel = "chrome", Headless = headless});
                session.Context = await session._browser.NewContextAsync(new() {AcceptDownloads = false, ServiceWorkers = ServiceWorkerPolicy.Block});
            }
            if (guard is not null) await guard.AttachAsync(session.Context);
            // Persistent Chrome opens a tab itself. Reuse it rather than leaving a blank foreground tab.
            session.Page = session.Context.Pages.FirstOrDefault() ?? await session.Context.NewPageAsync();
            foreach (var extra in session.Context.Pages.Where(p => p != session.Page).ToArray()) await extra.CloseAsync();
            session.Page.PageError += (_, _) => session.ScriptErrors++;
            session.Page.RequestFailed += (_, request) => {
                session.FailedRequests++;
                var match = System.Text.RegularExpressions.Regex.Match(request.Failure ?? "", @"ERR_[A-Z_]+");
                if (match.Success) session.NetworkCode = match.Value;
            };
            session.Page.Response += (_, response) => {
                if (response.Request.IsNavigationRequest && response.Request.ResourceType == "document") session.DocumentStatus = response.Status;
            };
            await session.Page.BringToFrontAsync();
            return session;
        } catch {
            await session.DisposeAsync();
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        try { if (Context is not null) await Context.CloseAsync(); }
        finally { try { if (_browser is not null) await _browser.CloseAsync(); } finally { _playwright?.Dispose(); } }
    }
}
