using System.Collections.Concurrent;
using Microsoft.Playwright;

namespace PortalBrowserProbe.Browser;

/// <summary>
/// Applies RequestPolicy to every request the browser context makes (deny by default).
/// Blocked requests are aborted and counted by "METHOD host/path-template" (digits replaced, no query values).
///
/// IMPORTANT: this is client-side defence in depth. It is NOT proof that the server enforces read-only
/// permissions, and it cannot see inside the portal's encrypted 'payload' parameters.
/// </summary>
internal sealed class ReadOnlyRequestGuard
{
    private readonly ConcurrentDictionary<string, int> _blocked = new(StringComparer.Ordinal);
    private int _allowedSearchPosts;

    /// <summary>Counts of aborted requests keyed by "reason: METHOD host/path-template".</summary>
    public IReadOnlyDictionary<string, int> BlockedRequests => _blocked;
    public int AllowedSearchPosts => _allowedSearchPosts;

    public Task AttachAsync(IBrowserContext context) => context.RouteAsync("**/*", HandleAsync);

    private async Task HandleAsync(IRoute route)
    {
        var request = route.Request;
        var decision = RequestPolicy.Evaluate(request.Method, request.Url, request.IsNavigationRequest && request.ResourceType == "document");

        if (decision.Verdict == RequestPolicy.Verdict.Allow)
        {
            if (decision.Template.Contains("/api/advancedsearch/search", StringComparison.OrdinalIgnoreCase))
                Interlocked.Increment(ref _allowedSearchPosts);
            await route.ContinueAsync();
            return;
        }

        _blocked.AddOrUpdate($"{decision.Reason}: {decision.Template}", 1, (_, n) => n + 1);
        await route.AbortAsync("blockedbyclient");
    }
}
