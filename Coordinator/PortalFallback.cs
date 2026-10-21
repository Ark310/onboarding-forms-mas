using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using PortalBrowserProbe.Model;
using PortalBrowserProbe.Pipeline;
using PortalBrowserProbe.Portal;
using PortalBrowserProbe.Contracts;
namespace FormsHub.Coordinator;

/// <summary>
/// Live-only portal integration. It opens a dedicated browser and asks for manual login once, then
/// searches and reads up to five candidates automatically. Raw HTML remains in process memory.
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
        var question=kbRequest["payload"]!["normalized_question"]!.GetValue<string>();
        var options=PrivateCodexRunner.DefaultOptions() with {NodePath=settings.NodePath,Model=settings.Model,TimeoutSeconds=settings.TimeoutSeconds};
        if(!string.IsNullOrWhiteSpace(settings.CodexJsPath))options=options with {CodexJsPath=settings.CodexJsPath};
        var runner=new PrivateCodexRunner(options);
        var login=await runner.DoctorAsync(ct);
        if(!login.LoggedIn)return Failure("Private review login unavailable. Run Start-Private-Login.cmd once; no credentials were copied.");
        Console.WriteLine("  [Portal] searching live tickets (at most five)...");
        PlaywrightPortalEvidenceReader.RawBatch raw;
        try {
            // Also detects expired sessions during a long demo. Valid sessions need no interaction.
            await StartAsync(ct);
            var phrase=SearchPhrase(question);
            if(string.IsNullOrWhiteSpace(phrase))return Failure("No usable search terms were present; clarify the product issue.");
            // Owner reports 1–3-word comment searches work. Both searches use the same explicit
            // normalized product phrase, bounded to two words. Neither is an exhaustive semantic search.
            raw=await browser!.RetrieveDescriptionBatchAsync(phrase,[phrase],5,ct);
        } catch(OperationCanceledException){throw;}
          catch { Console.WriteLine("  [Portal] retrieval unavailable; " + (browser?.StartupDiagnostic ?? "browser=unavailable")); return Failure("Portal retrieval failed. No ticket content was released."); }
        var limits=raw.RetrievalLimits.ToList();
        limits.Add("Live description and short comment search; first result pages only; at most five distinct tickets. Results are not exhaustive.");
        limits.Add("Internal owner POC only. External comment visibility and cross-customer reuse are unverified.");
        bool failedSearch=raw.SearchModesRun.Any(x=>x.Contains("NavigationFailure")||x.Contains("LoginRequired"));
        if(raw.Items.Count==0&&(failedSearch||limits.Any(x=>x.Contains("incomplete",StringComparison.OrdinalIgnoreCase)||x.Contains("failed",StringComparison.OrdinalIgnoreCase))))
            return Failure("Retrieval failed or was incomplete; no claim of no match is made.");
        if(failedSearch)limits.Add("One search mode failed. Available completed results were used; this is a partial search.");
        Console.WriteLine($"  [Portal] inspected {raw.TicketsInspected} candidate tickets; {raw.Items.Count} text items.");
        Console.WriteLine("  [PiiReview] reviewing locally filtered live evidence...");
        var items=raw.Items.Select(x=>new EvidencePipeline.TextItem(x.SourceRef,x.Kind,x.RawHtml)).ToList();
        var bridge=new PortalEvidenceBridge(new CodexPiiReviewModel(runner),new ProgressTicketChecker(runner));
        return await bridge.ReviewAsync(question,caseId,requestId,raw.TicketsInspected,items,limits,ct,PrivateFindingStore.Save);

        JsonNode Failure(string limitation) {
            var r=TicketFinding.Create(caseId,requestId,"RETRIEVAL_FAILURE",limitations:[limitation]);
            TicketFinding.Validate(r,caseId,requestId);return r;
        }
    }
    public static string SearchPhrase(string question)
    {
        // Literal, bounded search plan. Original question still reaches PII Review and TicketChecker
        // intact (after filtering); choosing two search terms never truncates the agent's question.
        var q=question.ToLowerInvariant();
        var terms=new[]{"mapping","export","team","permission","notification","login","template","form"}
            .Where(x=>Regex.IsMatch(q,@"\b"+x+@"s?\b")).Take(2).ToArray();
        return terms.Length>0?string.Join(" ",terms):string.Join(" ",Regex.Matches(q,@"[a-z]{4,}").Select(x=>x.Value).Distinct().Take(2));
    }
    public async ValueTask DisposeAsync(){if(browser is not null)await browser.DisposeAsync();}
    private sealed class ProgressTicketChecker(PrivateCodexRunner runner) : ITicketCheckModel
    {
        public Task<(string? Json,string Error)> CheckAsync(PortalBrowserProbe.Contracts.V11.Envelope<PortalBrowserProbe.Contracts.V11.TicketCheckRequestPayload> request,ModelPolicyGate.Status gate,CancellationToken ct) {
            Console.WriteLine("  [TicketChecker] checking sanitized historical evidence...");
            return new CodexTicketCheckModel(runner).CheckAsync(request,gate,ct);
        }
    }
}
