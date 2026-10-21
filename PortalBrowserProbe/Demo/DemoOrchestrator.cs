using System.Text.Json;
using PortalBrowserProbe.Contracts.V12;
using PortalBrowserProbe.Model;
using PortalBrowserProbe.Pipeline;
using PortalBrowserProbe.Validation;

namespace PortalBrowserProbe.Demo;

/// <summary>
/// Drives the full pipeline with REAL Codex model stages over EXPLICITLY SYNTHETIC fixtures, and runs a
/// minimal real-model smoke test. Console output is counts/status only; the sanitized finding text goes
/// to a private, internal-labelled artifact outside the repo/ZIP.
/// </summary>
public static class DemoOrchestrator
{
    public static string FindingsDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FormsHubProbe", "findings");

    /// <summary>One invented item through the real PII Review + Ticket Checker, with full local validation.</summary>
    public static async Task<int> RealModelSmokeAsync(PrivateCodexRunner runner)
    {
        Console.WriteLine("Real-model smoke test: one INVENTED item through real Codex PII Review + Ticket Checker.");
        var (loggedIn, status) = await runner.DoctorAsync(CancellationToken.None);
        Console.WriteLine($"Codex login ({(runner.CurrentOptions.IsSharedHome ? "shared" : "private")} home): {(loggedIn ? "logged in" : "NOT logged in (" + status + ")")}");
        if (!loggedIn) { Console.WriteLine("Run the login command from `model-login` first."); return 1; }

        var pii = new CodexPiiReviewModel(runner);
        var checker = new CodexTicketCheckModel(runner);
        var pipeline = new EvidencePipeline(pii, checker);

        var items = new List<EvidencePipeline.TextItem>
        {
            new("SRC-01-01", "COMMENT", "<div>Root cause: mapping set at account level; resolved by re-applying at form level. Reporter Zelda Quillfeather.</div>")
        };
        var caseId = "CASE-" + Guid.NewGuid().ToString("N")[..16];
        var requestId = "REQ-" + Guid.NewGuid().ToString("N")[..16];

        var report = await pipeline.RunAsync(caseId, requestId, 1, "How was it resolved?", items,
            ModelPolicyGate.ForSyntheticFixtures(), CancellationToken.None);

        Console.WriteLine($"Items eligible: {report.ItemsEligible}, blocked post-review: {report.ItemsBlockedPostReview}, confidence: {report.CheckerConfidence ?? "n/a"}");
        Console.WriteLine($"Classifications: {string.Join(", ", report.Items.Where(i => i.Classification is not null).Select(i => i.Classification))}");
        var ok = report.ItemsEligible >= 1 && report.CustomerReleasable == false;
        Console.WriteLine(ok ? "SMOKE: real model round-trip + validation PASSED." : "SMOKE: did not produce an eligible validated item (see statuses above).");
        return ok ? 0 : 1;
    }

    /// <summary>Full end-to-end demo on synthetic fixtures with real models; writes a private finding artifact.</summary>
    public static async Task<int> RunDemoAsync(PrivateCodexRunner runner, string question)
    {
        var (loggedIn, status) = await runner.DoctorAsync(CancellationToken.None);
        Console.WriteLine($"Codex login ({(runner.CurrentOptions.IsSharedHome ? "shared" : "private")} home): {(loggedIn ? "logged in" : "NOT logged in (" + status + ")")}");
        if (!loggedIn) { Console.WriteLine("Run the login command from `model-login` first."); return 1; }

        Console.WriteLine("DEMO (SYNTHETIC fixtures, REAL models). This is NOT live portal data.");
        var pipeline = new EvidencePipeline(new CodexPiiReviewModel(runner), new CodexTicketCheckModel(runner));
        var caseId = "CASE-" + Guid.NewGuid().ToString("N")[..16];
        var requestId = "REQ-" + Guid.NewGuid().ToString("N")[..16];

        EvidencePipeline.PrivateFinding? captured = null;
        var report = await pipeline.RunAsync(caseId, requestId, ticketsInspected: 2, question, DemoFixtures.Items(),
            ModelPolicyGate.ForSyntheticFixtures(), CancellationToken.None, pf => captured = pf);

        var safe = JsonSerializer.Serialize(report, OutputValidator.JsonOptions);
        Console.WriteLine("\nBatch report (counts/status only):\n" + safe);

        if (captured is not null)
        {
            Directory.CreateDirectory(FindingsDir);
            var artifact = new
            {
                _label = "INTERNAL TESTER VIEW - SYNTHETIC DEMO - NOT customer-shareable; contains reviewed sanitized text.",
                customer_releasable = false,
                visibility = "UNKNOWN",
                cross_customer_reuse = "NOT_REVIEWED",
                captured.CaseId,
                captured.ApprovedQuestion,
                captured.InternalFinding,
                captured.Confidence,
                captured.Items
            };
            var path = Path.Combine(FindingsDir, $"finding-{DateTime.UtcNow:yyyyMMddTHHmmssZ}.json");
            await File.WriteAllTextAsync(path, JsonSerializer.Serialize(artifact, OutputValidator.JsonOptions));
            Console.WriteLine($"\nPrivate tester finding (internal, synthetic) written OUTSIDE the repo/ZIP:\n  {path}");
            Console.WriteLine("It is labelled internal and not customer-shareable. It is excluded from the source ZIP.");
        }
        else Console.WriteLine("\nNo eligible finding produced (all items blocked). Nothing written.");
        return 0;
    }
}
