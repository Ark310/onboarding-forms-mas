using System.Text.Json;
using PortalBrowserProbe.Browser;
using PortalBrowserProbe.Contracts;
using PortalBrowserProbe.Extraction;
using PortalBrowserProbe.Privacy;
using PortalBrowserProbe.Validation;

namespace PortalBrowserProbe.SelfTest;

/// <summary>
/// Synthetic privacy and extraction checks. Prints only synthetic data.
/// Passing these checks shows the filter behaves as designed on these fixtures; it does NOT show that
/// real ticket text would be made safe ("no detector match" is not proof of safety).
/// </summary>
public static class SelfTestRunner
{
    public sealed record CheckResult(string Check, string Outcome, string Detail);

    public static async Task<int> RunAsync(bool withBrowser, string outputDir)
    {
        var results = new List<CheckResult>();

        // 1. Redaction (testing aid only; redacted text is never released).
        foreach (var category in Enum.GetValues<SensitiveCategory>())
        {
            var values = SyntheticFixtures.Comments.SelectMany((c, i) => c.Sensitive.Where(s => s.Category == category)
                .Select(s => (Index: i, s.Value))).ToList();
            if (values.Count == 0) continue;
            var leaked = values.Where(v => LocalPrivacyFilter.Redact(SyntheticFixtures.Comments[v.Index].Html)
                .Contains(v.Value, StringComparison.OrdinalIgnoreCase)).ToList();

            var expectedGap = category is SensitiveCategory.PersonName or SensitiveCategory.OrganizationName;
            var outcome = leaked.Count == 0 ? "PASS" : expectedGap ? "KNOWN GAP" : "FAIL";
            results.Add(new($"Redact removes {category}", outcome, $"{values.Count - leaked.Count}/{values.Count} removed"));
        }

        // 2. Detection counts are non-zero where categories exist.
        var allText = string.Join("\n", SyntheticFixtures.Comments.Select(c => LocalPrivacyFilter.StripHtml(c.Html).Text));
        var d = LocalPrivacyFilter.Detect(allText);
        results.Add(new("Detect emails", d.Emails >= 4 ? "PASS" : "FAIL", $"count={d.Emails}"));
        results.Add(new("Detect phones", d.Phones >= 2 ? "PASS" : "FAIL", $"count={d.Phones}"));
        results.Add(new("Detect URLs/tenant hosts", d.Urls >= 1 ? "PASS" : "FAIL", $"count={d.Urls}"));
        results.Add(new("Detect IP addresses", d.IpAddresses >= 1 ? "PASS" : "FAIL", $"count={d.IpAddresses}"));
        results.Add(new("Detect credential indicators", d.CredentialIndicators >= 3 ? "PASS" : "FAIL", $"count={d.CredentialIndicators}"));
        results.Add(new("Detect quoted email headers", d.QuotedEmailHeaders >= 3 ? "PASS" : "FAIL", $"count={d.QuotedEmailHeaders}"));
        results.Add(new("Detect signature markers", d.SignatureMarkers >= 1 ? "PASS" : "FAIL", $"count={d.SignatureMarkers}"));
        results.Add(new("Detect prompt instructions", d.PromptInstructionIndicators >= 2 ? "PASS" : "FAIL", $"count={d.PromptInstructionIndicators}"));

        // 3. Structured evidence from a synthetic capture contains NO sensitive value (including names).
        var capture = new RawTicketCapture
        {
            LabelTexts = new[] { "Organization", "Priority", "Escalated by Zelda Quillfeather" },
            CommentHtml = SyntheticFixtures.Comments.Select(c => c.Html).ToList(),
            CommentHeaderText = $"Comments ({SyntheticFixtures.Comments.Count})"
        };
        results.AddRange(CheckEvidence("Evidence (in-memory capture)", capture));

        // 4. Validator rejects free text smuggled into an allowed-looking field.
        var tampered = new PortalEvidenceResult(OutputValidator.ProbeSchemaVersion, PortalLookupStatus.Success, ProbeStep.None,
            EvidenceBuilder.Build(capture) with { VerifiedLabelsPresent = new[] { "Zelda Quillfeather" } });
        var (validated, _) = OutputValidator.Validate(tampered, Array.Empty<string>());
        results.Add(new("Validator blocks non-allow-listed string", validated.Status == PortalLookupStatus.PrivacyBlocked ? "PASS" : "FAIL",
            $"status={validated.Status}"));

        // 5. Validator canary: search term in a value is blocked.
        var (canaryCheck, _) = OutputValidator.Validate(tampered with { Evidence = EvidenceBuilder.Build(capture) with { VerifiedLabelsPresent = new[] { "Status" } } },
            new[] { "Status" });
        results.Add(new("Validator allows allow-listed label equal to canary", canaryCheck.Status == PortalLookupStatus.Success ? "PASS" : "FAIL",
            $"status={canaryCheck.Status}"));

        // 6. Request guard and ticket-URL origin validation (pure policy, synthetic cases).
        results.AddRange(GuardPolicyTests.Run());

        // 6b. Schema-1.1 end-to-end pipeline (SYNTHETIC fixtures, deterministic model stand-ins).
        await foreach (var r in PipelineTests.RunAsync()) results.Add(r);

        // 7. Optional: real Playwright + installed Chrome against a synthetic page (no portal contact).
        if (withBrowser)
        {
            try
            {
                await using var session = await BrowserSession.LaunchAsync(headless: true, guard: null);
                await session.Page.SetContentAsync(SyntheticFixtures.TicketPageHtml());
                var domCapture = await TicketPageExtractor.CaptureAsync(session.Page);
                results.Add(new("Chrome launch via Playwright (Channel=chrome)", "PASS", "synthetic page only"));
                results.AddRange(CheckEvidence("Evidence (Playwright DOM extraction)", domCapture));
            }
            catch (Exception ex)
            {
                // Synthetic run: the exception type is safe to print; the message is still withheld for consistency.
                results.Add(new("Chrome launch via Playwright (Channel=chrome)", "FAIL", ex.GetType().Name));
            }
        }

        Directory.CreateDirectory(outputDir);
        var json = JsonSerializer.Serialize(results, OutputValidator.JsonOptions);
        await File.WriteAllTextAsync(Path.Combine(outputDir, "selftest-results.json"), json);

        foreach (var r in results) Console.WriteLine($"{r.Outcome,-10} {r.Check} ({r.Detail})");
        var failed = results.Count(r => r.Outcome == "FAIL");
        Console.WriteLine($"\n{results.Count} checks, {failed} FAIL, {results.Count(r => r.Outcome == "KNOWN GAP")} KNOWN GAP.");
        return failed == 0 ? 0 : 1;
    }

    private static IEnumerable<CheckResult> CheckEvidence(string name, RawTicketCapture capture)
    {
        var evidence = EvidenceBuilder.Build(capture);
        var candidate = new PortalEvidenceResult(OutputValidator.ProbeSchemaVersion, PortalLookupStatus.Success, ProbeStep.None, evidence);
        var (result, json) = OutputValidator.Validate(candidate, capture.AllRawStrings());

        yield return new($"{name}: validator accepts", result.Status == PortalLookupStatus.Success ? "PASS" : "FAIL", $"status={result.Status}");

        var leaks = SyntheticFixtures.Comments.SelectMany(c => c.Sensitive)
            .Where(s => s.Category != SensitiveCategory.HtmlMarkup)
            .Count(s => json.Contains(s.Value, StringComparison.OrdinalIgnoreCase));
        leaks += json.Contains("Zelda", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        yield return new($"{name}: no sensitive value in output (incl. names)", leaks == 0 ? "PASS" : "FAIL", $"leaks={leaks}");

        yield return new($"{name}: non-allow-listed label dropped",
            evidence.VerifiedLabelsPresent.All(l => !l.Contains("Escalated", StringComparison.Ordinal)) ? "PASS" : "FAIL",
            $"labels={evidence.VerifiedLabelsPresent.Count}");
        yield return new($"{name}: comment count consistent",
            evidence.CommentCountConsistent && evidence.CommentsRendered == SyntheticFixtures.Comments.Count ? "PASS" : "FAIL",
            $"rendered={evidence.CommentsRendered}, header={evidence.CommentHeaderCount}");
        yield return new($"{name}: free text blocked, visibility unknown, not CS-releasable",
            evidence.Privacy is { FreeText: FreeTextRelease.Blocked, Visibility: VisibilityStatus.Unknown, ReleasableToCustomerSupport: false } ? "PASS" : "FAIL",
            "privacy decision fixed");
    }
}
