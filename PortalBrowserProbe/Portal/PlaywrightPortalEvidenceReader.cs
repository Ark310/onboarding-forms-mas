using System.Text.RegularExpressions;
using Microsoft.Playwright;
using PortalBrowserProbe.Browser;
using PortalBrowserProbe.Contracts;
using PortalBrowserProbe.Extraction;
using PortalBrowserProbe.Validation;

namespace PortalBrowserProbe.Portal;

/// <summary>
/// Browser-assisted implementation of IPortalEvidenceReader. Navigation is bounded to:
/// verified login/search readiness -> bounded searches -> approved ticket read pages.
/// It never clicks ticket controls (save, comment, resolve, merge, subscribe, flag, upload, ...);
/// the only click is the advanced-search "Search" button. Ticket pages are opened by direct
/// navigation (no hovering over result rows, which triggers comment previews).
/// Exceptions are mapped to content-free ProbeStep values; exception messages are never surfaced,
/// because Playwright messages can contain URLs or element text.
/// </summary>
public sealed class PlaywrightPortalEvidenceReader : IPortalEvidenceReader
{
    private static readonly Regex TicketHref = new(VerifiedSelectors.TicketEditHrefPattern, RegexOptions.CultureInvariant);
    private const float StepTimeoutMs = 30_000;

    private readonly BrowserSession _session;
    private readonly ReadOnlyRequestGuard _guard;
    private readonly Func<Task> _waitForOperatorLogin;

    private Guid _currentSearchId = Guid.Empty;
    private string? _currentSearchTerm; // held only to act as a canary for the output validator

    internal PlaywrightPortalEvidenceReader(BrowserSession session, ReadOnlyRequestGuard guard, Func<Task> waitForOperatorLogin)
    {
        _session = session;
        _guard = guard;
        _waitForOperatorLogin = waitForOperatorLogin;
    }

    /// <summary>Request counts for the run summary (path templates only).</summary>
    public IReadOnlyDictionary<string, int> BlockedRequests => _guard.BlockedRequests;
    public int AllowedSearchPosts => _guard.AllowedSearchPosts;

    /// <param name="waitForOperatorLogin">Announces manual login. The reader verifies readiness afterwards; the MAS callback does not block on console input.</param>
    public static async Task<PlaywrightPortalEvidenceReader> CreateAsync(Func<Task> waitForOperatorLogin, bool rememberSession = false)
    {
        var guard = new ReadOnlyRequestGuard();
        var session = await BrowserSession.LaunchAsync(headless: false, guard, rememberSession ? PortalProfile.DirectoryPath : null);
        return new PlaywrightPortalEvidenceReader(session, guard, waitForOperatorLogin);
    }

    private IPage Page => _session.Page;

    /// <summary>Safe diagnostic values only: no URLs, response bodies, credentials or portal text.</summary>
    public string StartupDiagnostic => $"http={_session.DocumentStatus?.ToString() ?? "NONE"}; network={_session.NetworkCode}; script_errors={_session.ScriptErrors}; failed_requests={_session.FailedRequests}; blocked=" +
        string.Join(",", _guard.BlockedRequests.GroupBy(x => x.Key.Split(':')[0]).Select(g => g.Key + "=" + g.Sum(x => x.Value)));

    public async Task<PortalSessionResult> EnsureSessionAsync(CancellationToken cancellationToken)
    {
        // First try the actual work page: an existing valid session needs no login interruption.
        // DOMContentLoaded avoids waiting on analytics or other background requests to become idle.
        try {
            await Page.GotoAsync(VerifiedSelectors.PortalOrigin + VerifiedSelectors.AdvancedSearchPath,
                new() { Timeout = StepTimeoutMs, WaitUntil = WaitUntilState.DOMContentLoaded });
            await Page.BringToFrontAsync();
        } catch (Exception) { return new(PortalLookupStatus.NavigationFailure, ProbeStep.OpenAdvancedSearch); }

        var deadline = DateTime.UtcNow.AddMinutes(10);
        var renderDeadline = DateTime.UtcNow.AddSeconds(30);
        bool announced = false;
        while (DateTime.UtcNow < deadline) {
            cancellationToken.ThrowIfCancellationRequested();
            if (Page.IsClosed) return new(PortalLookupStatus.NavigationFailure, ProbeStep.SessionCheck);
            if (IsLoginPage()) {
                // Check only structure/visibility, never read entered credentials. A blank /login
                // document is a rendering failure, not a reason to wait ten minutes for the user.
                bool loginVisible = await Page.Locator(".login-card").IsVisibleAsync();
                if (loginVisible) {
                    if (!announced) { await _waitForOperatorLogin(); announced = true; }
                    renderDeadline = DateTime.UtcNow.AddSeconds(30);
                } else if (DateTime.UtcNow > renderDeadline) return new(PortalLookupStatus.NavigationFailure, ProbeStep.LoginPage);
            } else {
                if (await SearchFormReadyAsync()) return new(PortalLookupStatus.Success, ProbeStep.None);
                // The login may land on a dashboard. Navigate to the approved search page once
                // the login route has gone away; no dashboard/ticket action is clicked.
                if (new Uri(Page.Url).AbsolutePath != VerifiedSelectors.AdvancedSearchPath) {
                    try { await Page.GotoAsync(VerifiedSelectors.PortalOrigin + VerifiedSelectors.AdvancedSearchPath,
                        new() {Timeout = StepTimeoutMs, WaitUntil = WaitUntilState.DOMContentLoaded}); }
                    catch (Exception) { return new(PortalLookupStatus.NavigationFailure, ProbeStep.OpenAdvancedSearch); }
                }
                if (DateTime.UtcNow > renderDeadline) return new(PortalLookupStatus.NavigationFailure, ProbeStep.OpenAdvancedSearch);
            }
            await Task.Delay(500, cancellationToken);
        }
        return new(PortalLookupStatus.LoginRequired, ProbeStep.SessionCheck);
    }

    private async Task<bool> SearchFormReadyAsync()
    {
        if (!Uri.TryCreate(Page.Url, UriKind.Absolute, out var url) || url.AbsolutePath != VerifiedSelectors.AdvancedSearchPath) return false;
        try { return await Page.Locator(VerifiedSelectors.DescriptionContainsInput).IsVisibleAsync(); }
        catch { return false; }
    }

    public async Task<PortalSearchResult> SearchAsync(PortalSearchRequest request, CancellationToken cancellationToken)
    {
        _currentSearchId = Guid.NewGuid();
        _currentSearchTerm = request.SearchTerm;

        if (await OpenAdvancedSearchAsync() is { } failure)
            return new(failure.Status, _currentSearchId, 0, failure.Step);

        var inputSelector = request.Field == SearchField.Comments
            ? VerifiedSelectors.CommentsContainInput
            : VerifiedSelectors.DescriptionContainsInput;

        try
        {
            var input = Page.Locator(inputSelector);
            if (await input.CountAsync() != 1) return new(PortalLookupStatus.NavigationFailure, _currentSearchId, 0, ProbeStep.FillSearchTerm);
            await input.FillAsync(request.SearchTerm, new() { Timeout = StepTimeoutMs });
        }
        catch (Exception) { return new(PortalLookupStatus.NavigationFailure, _currentSearchId, 0, ProbeStep.FillSearchTerm); }

        try
        {
            var button = Page.Locator("button").Filter(new() { HasTextRegex = new Regex(VerifiedSelectors.SearchButtonTextPattern) });
            if (await button.CountAsync() < 1) return new(PortalLookupStatus.NavigationFailure, _currentSearchId, 0, ProbeStep.SubmitSearch);

            // Wait for the UI's own search POST to complete; the probe never constructs the request itself.
            var response = await Page.RunAndWaitForResponseAsync(
                () => button.First.ClickAsync(new() { Timeout = StepTimeoutMs }),
                r => r.Request.Method == "POST" && r.Url.Contains("/api/advancedsearch/search", StringComparison.OrdinalIgnoreCase),
                new() { Timeout = StepTimeoutMs });
            if (!response.Ok) return new(PortalLookupStatus.NavigationFailure, _currentSearchId, 0, ProbeStep.SubmitSearch);
        }
        catch (Exception) { return new(PortalLookupStatus.NavigationFailure, _currentSearchId, 0, ProbeStep.SubmitSearch); }

        try
        {
            // Let Angular render the decrypted results; then count verified result rows.
            await Page.WaitForLoadStateAsync(LoadState.NetworkIdle, new() { Timeout = StepTimeoutMs });
            var rows = await Page.Locator(VerifiedSelectors.ResultRows).CountAsync();
            return new(rows == 0 ? PortalLookupStatus.NoMatch : PortalLookupStatus.Success, _currentSearchId, rows, ProbeStep.None);
        }
        catch (Exception) { return new(PortalLookupStatus.NavigationFailure, _currentSearchId, 0, ProbeStep.ReadResultRows); }
    }

    public async Task<PortalEvidenceResult> ReadResultAsync(PortalResultHandle handle, CancellationToken cancellationToken)
    {
        PortalEvidenceResult Fail(PortalLookupStatus s, ProbeStep step) => new(OutputValidator.ProbeSchemaVersion, s, step, null);

        if (handle.SearchId != _currentSearchId || _currentSearchId == Guid.Empty)
            return Fail(PortalLookupStatus.IncompleteRetrieval, ProbeStep.ResolveResultLink);

        // Resolve the authorised row's ticket link. The href stays in this method and is never output.
        string href;
        try
        {
            var rows = Page.Locator(VerifiedSelectors.ResultRows);
            var count = await rows.CountAsync();
            if (handle.Position < 1 || handle.Position > count) return Fail(PortalLookupStatus.IncompleteRetrieval, ProbeStep.ResolveResultLink);

            var links = rows.Nth(handle.Position - 1).Locator(VerifiedSelectors.RowTicketLink);
            var urls = new List<Uri>();
            for (var i = 0; i < await links.CountAsync(); i++)
            {
                // Exact-origin validation: only https://support.contoso.example/tickets/{n}/edit is accepted.
                if (Browser.RequestPolicy.TryBuildTicketUrl(await links.Nth(i).GetAttributeAsync("href"), out var u)) urls.Add(u);
            }
            // Fail closed unless exactly one distinct, valid ticket URL exists in the row.
            if (urls.Select(u => u.AbsoluteUri).Distinct(StringComparer.Ordinal).Count() != 1) return Fail(PortalLookupStatus.NavigationFailure, ProbeStep.ResolveResultLink);
            href = urls[0].AbsoluteUri;
        }
        catch (Exception) { return Fail(PortalLookupStatus.NavigationFailure, ProbeStep.ResolveResultLink); }

        try
        {
            await Page.GotoAsync(href, new() { Timeout = StepTimeoutMs, WaitUntil = WaitUntilState.DOMContentLoaded });
            if (IsLoginPage()) return Fail(PortalLookupStatus.LoginRequired, ProbeStep.OpenTicket);
            if (!TicketHref.IsMatch(new Uri(Page.Url).AbsolutePath)) return Fail(PortalLookupStatus.NavigationFailure, ProbeStep.OpenTicket);
            await Page.Locator(VerifiedSelectors.TicketEditRoot).WaitForAsync(new() { Timeout = StepTimeoutMs });
        }
        catch (Exception) { return Fail(PortalLookupStatus.NavigationFailure, ProbeStep.OpenTicket); }

        try
        {
            // Comments load asynchronously: wait for the header, then until rendered == header count.
            await Page.Locator(VerifiedSelectors.CommentHeader).First.WaitForAsync(new() { Timeout = StepTimeoutMs });
            var deadline = DateTime.UtcNow.AddSeconds(15);
            while (DateTime.UtcNow < deadline)
            {
                var raw = await TicketPageExtractor.CaptureAsync(Page);
                var probe = EvidenceBuilder.Build(raw);
                if (probe.CommentCountConsistent) break;
                await Page.WaitForTimeoutAsync(1000);
            }
        }
        catch (Exception) { return Fail(PortalLookupStatus.NavigationFailure, ProbeStep.WaitForComments); }

        RawTicketCapture capture;
        try { capture = await TicketPageExtractor.CaptureAsync(Page); }
        catch (Exception) { return Fail(PortalLookupStatus.NavigationFailure, ProbeStep.ExtractTicket); }

        TicketEvidence evidence;
        try { evidence = EvidenceBuilder.Build(capture); }
        catch (Exception) { return Fail(PortalLookupStatus.PrivacyBlocked, ProbeStep.PrivacyFilter); }

        var status = evidence.CommentCountConsistent ? PortalLookupStatus.Success : PortalLookupStatus.IncompleteRetrieval;
        var candidate = new PortalEvidenceResult(OutputValidator.ProbeSchemaVersion, status, ProbeStep.None, evidence);

        var canaries = capture.AllRawStrings().Append(_currentSearchTerm ?? string.Empty).Append(href);
        return OutputValidator.Validate(candidate, canaries).Result;
    }

    // ---- Milestone: automatic batch retrieval (description search + optional verified comment search) ----

    /// <summary>Raw, in-memory batch. Text is never serialised, logged or returned to the model/console.</summary>
    public sealed record RawBatchItem(string SourceRef, string Kind, string RawHtml);
    public sealed record RawBatch(
        int TicketsInspected, IReadOnlyList<RawBatchItem> Items,
        IReadOnlyList<string> SearchModesRun, IReadOnlyList<string> RetrievalLimits,
        bool DescriptionSelectorVerified);

    /// <summary>
    /// Runs description search (and each provided comment-search phrase), collects distinct ticket URLs
    /// in first-result-page order, opens at most <paramref name="maxTickets"/> of them, and captures each
    /// ticket's comments (and description, only if its selector verifies). Returns raw HTML in memory.
    /// Reports retrieval limits honestly; never claims an exhaustive search.
    /// </summary>
    public async Task<RawBatch> RetrieveDescriptionBatchAsync(
        string descriptionTerm, IReadOnlyList<string> commentSearchPhrases, int maxTickets, CancellationToken ct)
    {
        var limits = new List<string>();
        var modesRun = new List<string>();
        var orderedUrls = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        async Task CollectAsync(SearchField field, string phrase, string modeLabel)
        {
            var result = await SearchAsync(new PortalSearchRequest(phrase, field), ct);
            modesRun.Add($"{modeLabel}: {result.Status}, rows={result.RenderedResultRows}");
            if (result.Status != PortalLookupStatus.Success) return;
            if (result.RenderedResultRows >= 25) limits.Add($"{modeLabel}: result page capped at {result.RenderedResultRows}; more may exist (not an exhaustive search).");
            foreach (var u in await CollectRowTicketUrlsAsync())
                if (seen.Add(u) && orderedUrls.Count < 1000) orderedUrls.Add(u);
        }

        await CollectAsync(SearchField.Description, descriptionTerm, "description-search");
        foreach (var phrase in commentSearchPhrases)
        {
            var words = phrase.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
            await CollectAsync(SearchField.Comments, phrase, $"comment-search-{words}word");
        }

        if (orderedUrls.Count > maxTickets)
            limits.Add($"Candidate tickets found exceed the {maxTickets}-ticket cap; only the first {maxTickets} distinct tickets (in result order) were inspected.");
        var toOpen = orderedUrls.Take(maxTickets).ToList();

        var items = new List<RawBatchItem>();
        var descriptionVerifiedAny = false;
        var ticketIndex = 0;
        foreach (var url in toOpen)
        {
            ct.ThrowIfCancellationRequested();
            ticketIndex++;
            var opened = await OpenTicketByUrlAsync(url);
            if (!opened) { limits.Add($"Ticket #{ticketIndex}: open/navigation failed; skipped."); continue; }

            // Description: only if a selector verifies on this page; otherwise reported, comments continue.
            var desc = await TryCaptureDescriptionAsync();
            if (desc is not null) descriptionVerifiedAny = true;

            RawTicketCapture cap;
            try { await WaitCommentsConsistentAsync(ct); cap = await TicketPageExtractor.CaptureAsync(Page); }
            catch (Exception) { limits.Add($"Ticket #{ticketIndex}: comment capture failed; skipped."); continue; }

            if (!EvidenceBuilder.Build(cap).CommentCountConsistent) {
                limits.Add($"Ticket #{ticketIndex}: incomplete comment retrieval; the entire ticket was excluded.");
                continue;
            }
            if(desc is not null)items.Add(new($"SRC-{ticketIndex:00}-D", "DESCRIPTION", desc));
            for (var i = 0; i < cap.CommentHtml.Count; i++)
                items.Add(new($"SRC-{ticketIndex:00}-{i + 1:00}", "COMMENT", cap.CommentHtml[i]));
        }

        if (!descriptionVerifiedAny)
            limits.Add("Description selector could not be verified on the inspected tickets; descriptions were NOT extracted (comments only). No whole-page scraping was used.");

        return new RawBatch(toOpen.Count, items, modesRun, limits, descriptionVerifiedAny);
    }

    /// <summary>Probe-only: runs one search and returns status + rendered row count (no text).</summary>
    public Task<PortalSearchResult> SearchModeProbeAsync(SearchField field, string phrase, CancellationToken ct)
        => SearchAsync(new PortalSearchRequest(phrase, field), ct);

    private async Task<IReadOnlyList<string>> CollectRowTicketUrlsAsync()
    {
        var urls = new List<string>();
        var rows = Page.Locator(VerifiedSelectors.ResultRows);
        var count = await rows.CountAsync();
        for (var p = 0; p < count; p++)
        {
            var links = rows.Nth(p).Locator(VerifiedSelectors.RowTicketLink);
            var rowUrls = new List<string>();
            for (var i = 0; i < await links.CountAsync(); i++)
                if (Browser.RequestPolicy.TryBuildTicketUrl(await links.Nth(i).GetAttributeAsync("href"), out var u)) rowUrls.Add(u.AbsoluteUri);
            // Only accept a row that resolves to exactly one distinct valid ticket URL (fail closed).
            var distinct = rowUrls.Distinct(StringComparer.Ordinal).ToList();
            if (distinct.Count == 1) urls.Add(distinct[0]);
        }
        return urls;
    }

    private async Task<bool> OpenTicketByUrlAsync(string url)
    {
        try
        {
            if (!Browser.RequestPolicy.TryBuildTicketUrl(url, out var ticketUrl)) return false;
            await Page.GotoAsync(ticketUrl.AbsoluteUri, new() { Timeout = StepTimeoutMs });
            if (IsLoginPage() || !TicketHref.IsMatch(new Uri(Page.Url).AbsolutePath)) return false;
            await Page.Locator(VerifiedSelectors.TicketEditRoot).WaitForAsync(new() { Timeout = StepTimeoutMs });
            return true;
        }
        catch (Exception) { return false; }
    }

    private async Task WaitCommentsConsistentAsync(CancellationToken ct)
    {
        await Page.Locator(VerifiedSelectors.CommentHeader).First.WaitForAsync(new() { Timeout = StepTimeoutMs });
        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (DateTime.UtcNow < deadline)
        {
            if (EvidenceBuilder.Build(await TicketPageExtractor.CaptureAsync(Page)).CommentCountConsistent) return;
            await Page.WaitForTimeoutAsync(1000);
            ct.ThrowIfCancellationRequested();
        }
    }

    /// <summary>
    /// Attempts to verify a description selector on the current ticket page, structurally. Returns the
    /// description HTML only if exactly one candidate matches, yields non-empty text, and is NOT inside a
    /// comment block. Otherwise returns null (caller reports the limitation; no whole-page fallback).
    /// </summary>
    private async Task<string?> TryCaptureDescriptionAsync()
    {
        foreach (var selector in VerifiedSelectors.DescriptionCandidateSelectors)
        {
            try
            {
                var loc = Page.Locator(selector);
                if (await loc.CountAsync() != 1) continue;
                var insideComment = await loc.EvaluateAsync<bool>("el => !!el.closest('.comment-html-content, .section-header-comments')");
                if (insideComment) continue;
                var text = (await loc.InnerTextAsync()).Trim();
                if (text.Length == 0) continue;
                var tag=await loc.EvaluateAsync<string>("el => el.tagName.toLowerCase()");
                return tag is "textarea" or "input" ? await loc.InputValueAsync() : await loc.EvaluateAsync<string>("el => el.innerHTML");
            }
            catch (Exception) { /* try next candidate */ }
        }
        return null;
    }

    private async Task<(PortalLookupStatus Status, ProbeStep Step)?> OpenAdvancedSearchAsync()
    {
        try
        {
            await Page.GotoAsync(VerifiedSelectors.PortalOrigin + VerifiedSelectors.AdvancedSearchPath, new() { Timeout = StepTimeoutMs, WaitUntil = WaitUntilState.DOMContentLoaded });
            if (IsLoginPage()) return (PortalLookupStatus.LoginRequired, ProbeStep.SessionCheck);
            await Page.Locator(VerifiedSelectors.DescriptionContainsInput).WaitForAsync(new() { Timeout = StepTimeoutMs });
        }
        catch (Exception) { return (PortalLookupStatus.NavigationFailure, ProbeStep.OpenAdvancedSearch); }

        if (IsLoginPage()) return (PortalLookupStatus.LoginRequired, ProbeStep.SessionCheck);
        if (!new Uri(Page.Url).AbsolutePath.Equals(VerifiedSelectors.AdvancedSearchPath, StringComparison.OrdinalIgnoreCase))
            return (PortalLookupStatus.NavigationFailure, ProbeStep.OpenAdvancedSearch);
        return null;
    }

    private bool IsLoginPage() =>
        new Uri(Page.Url).AbsolutePath.StartsWith(VerifiedSelectors.LoginPath, StringComparison.OrdinalIgnoreCase);

    public ValueTask DisposeAsync() => _session.DisposeAsync();
}
