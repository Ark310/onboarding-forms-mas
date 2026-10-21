using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PortalBrowserProbe.Model;
using PortalBrowserProbe.Pipeline;
using PortalBrowserProbe.Portal;
using PortalBrowserProbe.Contracts;
namespace FormsHub.Coordinator;

/// <summary>
/// Live-only portal integration. It opens a dedicated browser and asks for manual login once, then
/// searches and reads up to the configured number of candidates automatically. Raw HTML remains in process memory.
/// Private model login is reused across calls; portal login is retained in a restricted dedicated Chrome profile.
/// </summary>
public sealed class PortalFallback(Settings settings) : IAsyncDisposable
{
    private PlaywrightPortalEvidenceReader? browser;
    /// <summary>Prepare portal access before chat/demo questions. A valid saved session skips login.</summary>
    public async Task StartAsync(CancellationToken ct)
    {
        if (browser is null) {
            Console.WriteLine("  [Portal] opening the dedicated portal browser...");
            try {
                browser = await PlaywrightPortalEvidenceReader.CreateAsync(() => {
                    Console.WriteLine("  [Portal] Log in and complete 2FA in Chrome. No Enter key needed; startup continues automatically.");
                    return Task.CompletedTask;
                }, rememberSession: true);
            } catch {
                throw new InvalidOperationException("PORTAL_BROWSER_START_FAILED: Chrome could not start with the dedicated profile. Close the previous POC Chrome window and retry. Installed Google Chrome is required.");
            }
        }
        PortalSessionResult session;
        try { session = await browser.EnsureSessionAsync(ct); }
        catch (OperationCanceledException) { throw; }
        catch { throw new InvalidOperationException("PORTAL_NOT_READY: browser readiness check failed; " + browser.StartupDiagnostic); }
        if (session.Status != PortalLookupStatus.Success)
            throw new InvalidOperationException($"PORTAL_NOT_READY: stage={session.FailedStep}; {browser.StartupDiagnostic}. The search form did not become ready. No ticket search or model review was started.");
        Console.WriteLine("  [Portal] READY — authenticated search form verified; session reused for subsequent questions.");
    }

    public async Task<JsonNode> LookupAsync(JsonNode kbRequest,string caseId,string requestId,CancellationToken ct)
    {
        Console.WriteLine($"  [Portal] BEGIN {caseId} / {requestId}");
        var question=kbRequest["payload"]!["normalized_question"]!.GetValue<string>();
        var options=PrivateCodexRunner.DefaultOptions() with {NodePath=settings.NodePath,Model=settings.Model,TimeoutSeconds=settings.TimeoutSeconds};
        if(!string.IsNullOrWhiteSpace(settings.CodexJsPath))options=options with {CodexJsPath=settings.CodexJsPath};
        var runner=new PrivateCodexRunner(options);
        var login=await runner.DoctorAsync(ct);
        if(!login.LoggedIn)return Failure("Private review login unavailable. Run Start-Private-Login.cmd once; no credentials were copied.");
        Console.WriteLine($"  [Portal] searching and ranking live tickets (inspection cap {settings.PortalMaxTickets})...");
        var stageClock=System.Diagnostics.Stopwatch.StartNew();
        PlaywrightPortalEvidenceReader.RawBatch raw;
        try {
            // Also detects expired sessions during a long demo. Valid sessions need no interaction.
            await StartAsync(ct);
            var phrases=PortalSearchPlan.Build(question,settings.PortalMaxQueries);
            if(phrases.Count==0)return Failure("No usable product terms; clarify the product issue.");
            raw=await browser!.RetrievePlannedBatchAsync(phrases,settings.PortalMaxTickets,settings.PortalPagesPerQuery,
                text=>PortalSearchPlan.Score(question,text),settings.PortalMaxImages,ct);

        } catch(OperationCanceledException){throw;}
          catch { Console.WriteLine("  [Portal] retrieval unavailable; " + (browser?.StartupDiagnostic ?? "browser=unavailable")); return Failure("Portal retrieval failed. No ticket content was released."); }
        Console.WriteLine($"  [Timing] portal search/extraction: {stageClock.Elapsed.TotalSeconds:F1}s");stageClock.Restart();
        var limits=raw.RetrievalLimits.ToList();
        limits.Add($"Bounded multi-query description/comment search: up to {settings.PortalMaxQueries} phrases, {settings.PortalPagesPerQuery} pages per search, {settings.PortalMaxTickets} ranked tickets. Not exhaustive; image text is not searchable in portal text fields.");
        limits.Add("Internal owner POC only. External comment visibility and cross-customer reuse are unverified.");
        bool failedSearch=raw.SearchModesRun.Any(x=>x.Contains("NavigationFailure")||x.Contains("LoginRequired"));
        if(raw.Items.Count==0&&(raw.Images?.Count??0)==0&&(failedSearch||limits.Any(x=>x.Contains("incomplete",StringComparison.OrdinalIgnoreCase)||x.Contains("failed",StringComparison.OrdinalIgnoreCase))))
            return Failure("Retrieval failed or was incomplete; no claim of no match is made.");
        if(failedSearch)limits.Add("One search mode failed. Available completed results were used; this is a partial search.");
        Console.WriteLine($"  [Portal] inspected {raw.TicketsInspected} candidate tickets; {raw.Items.Count} text items; {raw.Images?.Count??0} images.");
        if(raw.Items.Count>0)Console.WriteLine("  [PiiReview] reviewing locally filtered live evidence...");
        var items=raw.Items.SelectMany(x=>EvidenceChunker.Prepare(x.SourceRef,x.Kind,x.RawHtml,limits)).ToList();
        var vision=new ScreenshotReview(runner);
        var imageGroups=(raw.Images??[]).GroupBy(x=>Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(x.Png))).ToArray();
        using var imageSlots=new SemaphoreSlim(2);
        var observations=await Task.WhenAll(imageGroups.Select(async group=> {
            await imageSlots.WaitAsync(ct);
            try {
                Console.WriteLine("  [PiiReview] reading private ticket image...");
                var first=group.First();var text=await vision.ReadAsync(caseId,first.SourceRef,first.Png,ct);
                return (Key:group.Key,Text:text);
            }finally{imageSlots.Release();}
        }));
        var imageCache=observations.ToDictionary(x=>x.Key,x=>x.Text);
        foreach(var img in raw.Images??[]) {
            var digest=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(img.Png));
            var observation=imageCache[digest];
            if(observation is not null)items.Add(new(img.SourceRef,"IMAGE_OBSERVATION",observation));
            else limits.Add("One image could not be safely read; image coverage is incomplete.");
            Array.Clear(img.Png);
        }
        Console.WriteLine($"  [Timing] image review: {stageClock.Elapsed.TotalSeconds:F1}s");stageClock.Restart();
        var bridge=new PortalEvidenceBridge(new CodexPiiReviewModel(runner),new ProgressTicketChecker(runner));
        var result=await bridge.ReviewAsync(question,caseId,requestId,raw.TicketsInspected,items,limits,ct,PrivateFindingStore.Save);
        Console.WriteLine($"  [Timing] text/privacy/relevance review: {stageClock.Elapsed.TotalSeconds:F1}s");
        return result;

        JsonNode Failure(string limitation) {
            var r=TicketFinding.Create(caseId,requestId,"RETRIEVAL_FAILURE",limitations:[limitation]);
            TicketFinding.Validate(r,caseId,requestId);return r;
        }
    }
    public static string SearchPhrase(string question)
    {
        return PortalSearchPlan.Build(question).FirstOrDefault() ?? "";
    }

    public async ValueTask DisposeAsync(){if(browser is not null)await browser.DisposeAsync();}
    private sealed class ProgressTicketChecker(PrivateCodexRunner runner) : ITicketCheckModel
    {
        public Task<(string? Json,string Error)> CheckAsync(PortalBrowserProbe.Contracts.V12.Envelope<PortalBrowserProbe.Contracts.V12.TicketCheckRequestPayload> request,ModelPolicyGate.Status gate,CancellationToken ct) {
            Console.WriteLine("  [TicketChecker] checking sanitized historical evidence...");
            return new CodexTicketCheckModel(runner).CheckAsync(request,gate,ct);
        }
    }
}
