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
    public bool ImageReadEnabled {get;set;}

    /// <summary>Counts of aborted requests keyed by "reason: METHOD host/path-template".</summary>
    public IReadOnlyDictionary<string, int> BlockedRequests => _blocked;
    public int AllowedSearchPosts => _allowedSearchPosts;

    public Task AttachAsync(IBrowserContext context) => context.RouteAsync("**/*", HandleAsync);

    private async Task HandleAsync(IRoute route)
    {
        var request = route.Request;
        var decision = RequestPolicy.Evaluate(request.Method, request.Url, request.IsNavigationRequest && request.ResourceType == "document", ImageReadEnabled);

        if (decision.Verdict == RequestPolicy.Verdict.Allow)
        {
            if(decision.Reason=="image-read") {
                try {
                    var response=await route.FetchAsync(new(){MaxRedirects=0,Timeout=15000});
                    var type=response.Headers.GetValueOrDefault("content-type","").Split(';')[0].ToLowerInvariant();
                    var length=response.Headers.GetValueOrDefault("content-length","");
                    if(!response.Ok || (long.TryParse(length,out var size)&&size>8_000_000)) {await route.AbortAsync();return;}
                    var body=await response.BodyAsync();
                    if(body.Length>8_000_000||!RequestPolicy.IsRasterImage(body)){await route.AbortAsync();return;}
                    await route.FulfillAsync(new(){Response=response,BodyBytes=body});return;
                }catch{await route.AbortAsync();return;}
            }
            if (decision.Template.Contains("/api/advancedsearch/search", StringComparison.OrdinalIgnoreCase))
                Interlocked.Increment(ref _allowedSearchPosts);
            await route.ContinueAsync();
            return;
        }

        _blocked.AddOrUpdate($"{decision.Reason}: {decision.Template}", 1, (_, n) => n + 1);
        await route.AbortAsync("blockedbyclient");
    }
}
