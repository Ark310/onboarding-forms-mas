using Microsoft.Playwright;

namespace PortalBrowserProbe.Browser;

/// <summary>
/// Owns the Playwright objects. Deliberately minimal:
///  - Uses the machine's installed Google Chrome (Channel = "chrome"); no browser download.
///  - Non-persistent context: Playwright creates a temporary profile and deletes it on close, so no
///    cookies, tokens or storage survive the run. The operator logs in again next time.
///  - No tracing, video, HAR, screenshots or downloads are enabled anywhere in the probe.
/// </summary>
internal sealed class BrowserSession : IAsyncDisposable
{
    private IPlaywright? _playwright;
    private IBrowser? _browser;

    public IBrowserContext Context { get; private set; } = null!;
    public IPage Page { get; private set; } = null!;

    public static async Task<BrowserSession> LaunchAsync(bool headless, ReadOnlyRequestGuard? guard)
    {
        var session = new BrowserSession();
        session._playwright = await Playwright.CreateAsync();
        session._browser = await session._playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
        {
            Channel = "chrome",
            Headless = headless
        });

        session.Context = await session._browser.NewContextAsync(new BrowserNewContextOptions
        {
            AcceptDownloads = false,                   // no attachment downloads
            ServiceWorkers = ServiceWorkerPolicy.Block // keep every request visible to the guard
            // RecordVideoDir / RecordHarPath intentionally NOT set.
        });

        if (guard is not null) await guard.AttachAsync(session.Context);
        session.Page = await session.Context.NewPageAsync();
        return session;
    }

    public async ValueTask DisposeAsync()
    {
        // Closing the context discards the temporary profile (cookies, storage, cache).
        if (Context is not null) await Context.CloseAsync();
        if (_browser is not null) await _browser.CloseAsync();
        _playwright?.Dispose();
    }
}
