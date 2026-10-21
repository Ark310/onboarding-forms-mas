using System.Text.Json;
using PortalBrowserProbe.Contracts;
using PortalBrowserProbe.Demo;
using PortalBrowserProbe.Model;
using PortalBrowserProbe.Pipeline;
using PortalBrowserProbe.Portal;
using PortalBrowserProbe.SelfTest;
using PortalBrowserProbe.Validation;

// ---------------------------------------------------------------------------------------------
// PortalBrowserProbe entry point.
//
//   dotnet run -- selftest [--with-browser]   synthetic privacy + guard + end-to-end pipeline checks
//   dotnet run -- retention-test              one synthetic marker through the model; search Codex storage
//   dotnet run -- searchmodes --w1 X --w2 "X Y" --w3 "X Y Z"
//                                             live: operator login, then 1/2/3-word comment searches (counts only)
//   dotnet run -- batch --term <phrase> [--comment-phrase <phrase>]...
//                                             live: description search + up to 5 tickets through the full pipeline
//
// Live modes print ONLY statuses, counts, sanitized steps and the batch report (no ticket text,
// ids, urls, titles, search terms or exception messages). Model processing of live text is blocked
// by administrator policy; the batch therefore reports a policy block at the model stage.
// ---------------------------------------------------------------------------------------------

var outputDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "Output"));
var mode = args.FirstOrDefault()?.ToLowerInvariant();

switch (mode)
{
    case "selftest":
        return await SelfTestRunner.RunAsync(args.Contains("--with-browser"), outputDir);
    case "model-login":
        Console.WriteLine("One-time private Codex login. Run this exact command in your shell:\n");
        Console.WriteLine("  " + PrivateCodexRunner.LoginCommand());
        Console.WriteLine("\nThis logs a PRIVATE Codex home used only by this probe. It does not touch the shared login.");
        return 0;
    case "doctor":
        return await RunDoctorAsync(Runner(args));
    case "retention-test":
        return await RetentionMarkerTest.RunAsync(Runner(args));
    case "realmodeltest":
        return await DemoOrchestrator.RealModelSmokeAsync(Runner(args));
    case "demo":
        {
            var q = Opt(args, "--question");
            if (string.IsNullOrWhiteSpace(q)) q = DemoFixtures.Question;   // demo has a safe synthetic default
            return await DemoOrchestrator.RunDemoAsync(Runner(args), q!);
        }
    case "searchmodes":
        return await RunSearchModesAsync(args);
    case "batch":
        return await RunBatchAsync(args, outputDir);
    case "live":
        return await RunLiveSingleAsync(args, outputDir);
    default:
        Console.WriteLine("Usage: selftest [--with-browser] | model-login | doctor [--shared-home] | retention-test [--shared-home] | realmodeltest [--shared-home] | demo [--question <q>] [--shared-home] | searchmodes --w1 .. --w2 .. --w3 .. | batch --term <phrase> [--comment-phrase <phrase>]... | live [--field comments|description]");
        return 2;
}

// Select the private (default) or shared (disclosed) Codex login home for model-backed commands.
static PrivateCodexRunner Runner(string[] a) => new(a.Contains("--shared-home")
    ? PrivateCodexRunner.SharedHomeOptionsForDisclosedVerification()
    : PrivateCodexRunner.DefaultOptions());

static async Task<int> RunDoctorAsync(PrivateCodexRunner runner)
{
    var (loggedIn, status) = await runner.DoctorAsync(CancellationToken.None);
    Console.WriteLine($"Codex home: {runner.CurrentOptions.CodexHome} ({(runner.CurrentOptions.IsSharedHome ? "shared" : "private")})");
    Console.WriteLine($"Login status: {(loggedIn ? "Logged in using ChatGPT" : "NOT logged in (" + status + ")")}");
    if (!loggedIn) Console.WriteLine("Run: " + PrivateCodexRunner.LoginCommand());
    return loggedIn ? 0 : 1;
}

static string? Opt(string[] a, string name) => a.SkipWhile(x => x != name).Skip(1).FirstOrDefault();
static IEnumerable<string> OptAll(string[] a, string name)
{
    for (var i = 0; i < a.Length - 1; i++) if (a[i] == name) yield return a[i + 1];
}

static Func<Task> LoginPrompt() => () =>
{
    Console.WriteLine();
    Console.WriteLine("A Chrome window is open on the portal login page. Log in yourself (including 2FA).");
    Console.WriteLine("The probe does not read the login form.");
    Console.Write("Press ENTER here once login is complete... ");
    Console.ReadLine();
    return Task.CompletedTask;
};

// ---- searchmodes: bounded live comment-search behaviour test (counts only) -------------------
static async Task<int> RunSearchModesAsync(string[] args)
{
    var cases = new (string Label, string? Phrase)[]
    {
        ("one-word comment search",   Opt(args, "--w1")),
        ("two-word comment search",   Opt(args, "--w2")),
        ("three-word comment search", Opt(args, "--w3")),
    };
    if (cases.All(c => c.Phrase is null)) { Console.WriteLine("Provide --w1/--w2/--w3 generic product terms (no customer names)."); return 2; }

    Console.WriteLine("searchmodes (live, bounded): comment search with 1/2/3 words. Counts only; no result text.");
    await using var reader = await PlaywrightPortalEvidenceReader.CreateAsync(LoginPrompt());
    var session = await reader.EnsureSessionAsync(CancellationToken.None);
    Console.WriteLine($"Session: {session.Status} (failedStep={session.FailedStep})");
    if (session.Status != PortalLookupStatus.Success) { PrintGuard(reader); return 1; }

    foreach (var (label, phrase) in cases)
    {
        if (phrase is null) { Console.WriteLine($"{label}: skipped (no term)"); continue; }
        var r = await reader.SearchModeProbeAsync(SearchField.Comments, phrase, CancellationToken.None);
        // Success here means the UI returned a 200 and rendered rows; it does NOT prove correct matching.
        Console.WriteLine($"{label}: status={r.Status}, rows={r.RenderedResultRows}, failedStep={r.FailedStep}");
    }
    Console.WriteLine("NOTE: a successful response and row count do not prove the search matched correctly.");
    PrintGuard(reader);
    return 0;
}

// ---- batch: automatic retrieval of up to five tickets through the full pipeline --------------
static async Task<int> RunBatchAsync(string[] args, string outputDir)
{
    var term = Opt(args, "--term");
    if (string.IsNullOrWhiteSpace(term)) { Console.WriteLine("Provide --term <description search phrase> (generic product terms, no customer names)."); return 2; }
    var commentPhrases = OptAll(args, "--comment-phrase").Where(p => !string.IsNullOrWhiteSpace(p)).ToList();

    // Question is required and validated BEFORE any browser launch. --question allows scripted input;
    // otherwise prompt (with one retry). A blank question never reaches the browser or the pipeline.
    var question = Opt(args, "--question")?.Trim() ?? "";
    if (question.Length == 0)
    {
        for (var attempt = 0; attempt < 2 && question.Length == 0; attempt++)
        {
            Console.Write("Enter the internal question for Ticket Checker (privacy-filtered, not printed): ");
            question = Console.ReadLine()?.Trim() ?? "";
        }
    }
    if (question.Length == 0) { Console.WriteLine("No question provided; nothing launched. (Use --question \"...\" for scripted runs.)"); return 2; }

    Console.WriteLine("batch (live, bounded): description search + up to 5 distinct tickets.");
    Console.WriteLine("Comment search runs only for the phrases you pass with --comment-phrase.");

    await using var reader = await PlaywrightPortalEvidenceReader.CreateAsync(LoginPrompt());
    var session = await reader.EnsureSessionAsync(CancellationToken.None);
    Console.WriteLine($"Session: {session.Status} (failedStep={session.FailedStep})");
    if (session.Status != PortalLookupStatus.Success) { PrintGuard(reader); return 1; }

    var raw = await reader.RetrieveDescriptionBatchAsync(term, commentPhrases, maxTickets: 5, CancellationToken.None);
    Console.WriteLine($"\nSearch modes run:");
    foreach (var m in raw.SearchModesRun) Console.WriteLine($"  {m}");
    Console.WriteLine($"Tickets inspected: {raw.TicketsInspected} (cap 5). Description selector verified: {raw.DescriptionSelectorVerified}");
    Console.WriteLine("Retrieval limits:");
    foreach (var l in raw.RetrievalLimits) Console.WriteLine($"  - {l}");

    // Full pipeline. Live text -> model stages are policy-blocked, so this reports a model-stage block.
    var pipeline = new EvidencePipeline(new CodexPiiReviewModel(new PrivateCodexRunner(PrivateCodexRunner.DefaultOptions())),
                                        new CodexTicketCheckModel(new PrivateCodexRunner(PrivateCodexRunner.DefaultOptions())));
    var items = raw.Items.Select(i => new EvidencePipeline.TextItem(i.SourceRef, i.Kind, i.RawHtml)).ToList();
    var caseId = "CASE-" + Guid.NewGuid().ToString("N")[..16];
    var requestId = "REQ-" + Guid.NewGuid().ToString("N")[..16];

    var report = await pipeline.RunAsync(caseId, requestId, raw.TicketsInspected, question, items,
        ModelPolicyGate.ForLiveText(), CancellationToken.None);

    var json = JsonSerializer.Serialize(report, OutputValidator.JsonOptions);
    Directory.CreateDirectory(outputDir);
    var file = Path.Combine(outputDir, $"batch-report-{DateTime.UtcNow:yyyyMMddTHHmmssZ}.json");
    File.WriteAllText(file, json);
    Console.WriteLine($"\nBatch report (counts/status only):\n{json}");
    Console.WriteLine($"\nModel policy: {report.ModelPolicy}. Reason: {ModelPolicyGate.BlockReasonText}");
    Console.WriteLine($"Written to Output\\{Path.GetFileName(file)}");
    PrintGuard(reader);
    return 0;
}

// ---- live: original single-result path (kept) ------------------------------------------------
static async Task<int> RunLiveSingleAsync(string[] args, string outputDir)
{
    var field = Opt(args, "--field")?.ToLowerInvariant() == "comments" ? SearchField.Comments : SearchField.Description;
    await using var reader = await PlaywrightPortalEvidenceReader.CreateAsync(LoginPrompt());
    var session = await reader.EnsureSessionAsync(CancellationToken.None);
    Console.WriteLine($"Session: {session.Status} (failedStep={session.FailedStep})");
    if (session.Status != PortalLookupStatus.Success) { PrintGuard(reader); return 1; }

    var term = Opt(args, "--term")?.Trim();
    if (string.IsNullOrEmpty(term)) { Console.Write($"Enter ONE {field} search term (not printed): "); term = Console.ReadLine()?.Trim() ?? ""; }
    if (term.Length == 0) { Console.WriteLine("No term; stopping."); PrintGuard(reader); return 1; }

    var search = await reader.SearchAsync(new PortalSearchRequest(term, field), CancellationToken.None);
    Console.WriteLine($"Search: {search.Status}, rows={search.RenderedResultRows} (failedStep={search.FailedStep})");
    if (search.Status != PortalLookupStatus.Success) { PrintGuard(reader); return search.Status == PortalLookupStatus.NoMatch ? 0 : 1; }

    Console.Write($"Enter the ONE result position (1..{search.RenderedResultRows}) you authorise, or ENTER to stop: ");
    if (!int.TryParse(Console.ReadLine(), out var position)) { Console.WriteLine("None authorised."); PrintGuard(reader); return 0; }

    var evidence = await reader.ReadResultAsync(new PortalResultHandle(search.SearchId, position), CancellationToken.None);
    var json = JsonSerializer.Serialize(evidence, OutputValidator.JsonOptions);
    if (OutputValidator.OnlyAllowedStrings(json))
    {
        Directory.CreateDirectory(outputDir);
        var file = Path.Combine(outputDir, $"probe-result-{DateTime.UtcNow:yyyyMMddTHHmmssZ}.json");
        File.WriteAllText(file, json);
        Console.WriteLine($"\n{json}\nWritten to Output\\{Path.GetFileName(file)}");
    }
    else Console.WriteLine("Output failed allow-list validation; nothing written.");
    PrintGuard(reader);
    return evidence.Status == PortalLookupStatus.Success ? 0 : 1;
}

static void PrintGuard(PlaywrightPortalEvidenceReader reader)
{
    Console.WriteLine($"\nAllowed search POSTs: {reader.AllowedSearchPosts}");
    Console.WriteLine("Requests aborted by the read-only guard (reason: method host/path-template):");
    if (reader.BlockedRequests.Count == 0) Console.WriteLine("  (none)");
    foreach (var (key, count) in reader.BlockedRequests.OrderBy(k => k.Key)) Console.WriteLine($"  {count,3}x {key}");
    Console.WriteLine("Closing the browser (temporary profile discarded).");
}
