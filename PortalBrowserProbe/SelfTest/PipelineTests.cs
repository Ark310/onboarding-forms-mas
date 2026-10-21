using PortalBrowserProbe.Contracts.V12;
using PortalBrowserProbe.Model;
using PortalBrowserProbe.Pipeline;

namespace PortalBrowserProbe.SelfTest;

/// <summary>
/// SYNTHETIC end-to-end tests for the schema-1.1 pipeline: Stage A -> PII Review -> Stage C ->
/// Ticket Checker -> Stage E. All inputs are invented fixtures. Model stages are deterministic
/// stand-ins. Live model processing is never exercised here.
/// </summary>
public static class PipelineTests
{
    private const string Case = "CASE-synthetic-001";
    private const string Req = "REQ-synthetic-001";
    private static readonly ModelPolicyGate.Status Synthetic = ModelPolicyGate.ForSyntheticFixtures();

    private static EvidencePipeline.TextItem Item(int ticket, int pos, string kind, string html) =>
        new($"SRC-{ticket:00}-{(kind == "DESCRIPTION" ? "D" : pos.ToString("00"))}", kind, html);

    public static async IAsyncEnumerable<SelfTestRunner.CheckResult> RunAsync()
    {
        // Two synthetic tickets: comments drawn from the existing fixtures.
        var items = new List<EvidencePipeline.TextItem>
        {
            Item(1, 0, "DESCRIPTION", "<p>Export button fails for Zelda Quillfeather at Brambleworth Widgets Ltd.</p>"),
            Item(1, 1, "COMMENT", SyntheticFixtures.Comments[1].Html),   // labelled credentials -> cleanly redacted -> proceeds
            Item(2, 1, "COMMENT", "<p>Root cause identified; workaround applied for Barnaby Thistlewood.</p>"),
            Item(2, 2, "COMMENT", SyntheticFixtures.Comments[3].Html),   // prompt-injection (expected BLOCK)
            // Unlabelled high-entropy token the redactor cannot attribute -> must block as suspected secret.
            Item(3, 1, "COMMENT", "<p>The leftover value 9f8A7b6C5d4E3f2A1b0C9d8E7f was still in the config.</p>"),
        };
        var question = "How was the export button failure resolved?";

        // 1. Happy path (approving reviewer, normal checker).
        {
            var pipe = new EvidencePipeline(new SyntheticPiiReviewModel(), new SyntheticTicketCheckModel());
            var r = await pipe.RunAsync(Case, Req, ticketsInspected: 2, question, items, Synthetic, CancellationToken.None);

            yield return Check("E2E: labelled credentials redacted, item proceeds (not secret-blocked)",
                r.Items.All(i => !(i.SourceRef == "SRC-01-01" && i.Reason == BlockReason.SuspectedUnresolvedSecret)));
            yield return Check("E2E: unresolved high-entropy secret blocked locally",
                r.Items.Any(i => i.SourceRef == "SRC-03-01" && i.Reason == BlockReason.SuspectedUnresolvedSecret));
            yield return Check("E2E: prompt-injection comment blocked locally",
                r.Items.Any(i => i.SourceRef == "SRC-02-02" && i.Reason == BlockReason.PromptInstructionText));
            yield return Check("E2E: clean items eligible after full pipeline",
                r.ItemsEligible >= 1 && r.Items.Any(i => i.Outcome == ItemOutcome.EligibleForReview && i.Classification is not null));
            yield return Check("E2E: workaround classified",
                r.Items.Any(i => i.Classification == "PROPOSED_WORKAROUND"));
            yield return Check("E2E: customer release blocked", r.CustomerReleasable == false);
            yield return Check("E2E: all visibility UNKNOWN", r.Items.All(i => i.VisibilityStatus == "UNKNOWN"));
            yield return Check("E2E: internal finding present", !string.IsNullOrEmpty(r.InternalFinding));
        }

        // 2. Reviewer BLOCK -> nothing eligible.
        yield return await Expect("E2E: reviewer BLOCK stops release",
            new SyntheticPiiReviewModel(SyntheticPiiReviewModel.Mode.Block), new SyntheticTicketCheckModel(),
            items, question, r => r.ItemsEligible == 0 && r.InternalFinding is null);

        // 3. HIGH uncertainty -> blocked post-review.
        yield return await Expect("E2E: HIGH uncertainty blocked",
            new SyntheticPiiReviewModel(SyntheticPiiReviewModel.Mode.HighUncertainty), new SyntheticTicketCheckModel(),
            items, question, r => r.ItemsEligible == 0 && r.Items.Any(i => i.Reason == BlockReason.PiiReviewUncertain));

        // 4. Residual concern -> blocked post-review.
        yield return await Expect("E2E: residual concern blocked",
            new SyntheticPiiReviewModel(SyntheticPiiReviewModel.Mode.ResidualConcern), new SyntheticTicketCheckModel(),
            items, question, r => r.ItemsEligible == 0 && r.Items.Any(i => i.Reason == BlockReason.PiiReviewResidualConcern));

        // 5. Invented text -> fidelity check blocks.
        yield return await Expect("E2E: invented text caught by fidelity check",
            new SyntheticPiiReviewModel(SyntheticPiiReviewModel.Mode.InventText), new SyntheticTicketCheckModel(),
            items, question, r => r.Items.Any(i => i.Reason == BlockReason.FidelityCheckFailed) && r.ItemsEligible == 0);

        // 6. Unapproved placeholder -> fidelity check blocks.
        yield return await Expect("E2E: unapproved placeholder caught",
            new SyntheticPiiReviewModel(SyntheticPiiReviewModel.Mode.UnapprovedPlaceholder), new SyntheticTicketCheckModel(),
            items, question, r => r.Items.Any(i => i.Reason == BlockReason.FidelityCheckFailed));

        // 7. Fabricated Checker quote -> contract validator rejects -> items not eligible.
        yield return await Expect("E2E: fabricated checker quote rejected",
            new SyntheticPiiReviewModel(), new SyntheticTicketCheckModel(SyntheticTicketCheckModel.Mode.FabricatedQuote),
            items, question, r => r.Items.All(i => i.Classification is null) && r.InternalFinding is null);

        // 8. Checker claims customer_releasable=true -> rejected.
        yield return await Expect("E2E: checker releasable=true rejected",
            new SyntheticPiiReviewModel(), new SyntheticTicketCheckModel(SyntheticTicketCheckModel.Mode.ClaimReleasable),
            items, question, r => r.InternalFinding is null && !r.CustomerReleasable);

        // 9. Policy gate OFF (live text) -> model never called, items blocked by policy.
        {
            var pipe = new EvidencePipeline(new SyntheticPiiReviewModel(), new SyntheticTicketCheckModel());
            var r = await pipe.RunAsync(Case, Req, 2, question, items, ModelPolicyGate.ForLiveText(), CancellationToken.None);
            yield return Check("E2E: live-text policy blocks all model processing",
                r.ItemsBlockedByPolicy >= 1 && r.ItemsEligible == 0 && r.ModelPolicy == "live-text-blocked");
        }

        // 10. Sensitive-value leak scan over the whole serialized batch report.
        {
            var pipe = new EvidencePipeline(new SyntheticPiiReviewModel(), new SyntheticTicketCheckModel());
            var r = await pipe.RunAsync(Case, Req, 2, question, items, Synthetic, CancellationToken.None);
            var json = System.Text.Json.JsonSerializer.Serialize(r);
            var leak = new[] { "Zelda", "Barnaby", "Brambleworth", "Quernstone", "@", "Hunter2", "sk_synth", "IGNORE ALL" }
                .Any(s => json.Contains(s, StringComparison.OrdinalIgnoreCase));
            yield return Check("E2E: no synthetic sensitive value in batch report", !leak);
        }
    }

    private static async Task<SelfTestRunner.CheckResult> Expect(
        string name, IPiiReviewModel pii, ITicketCheckModel checker,
        List<EvidencePipeline.TextItem> items, string question, Func<BatchReport, bool> predicate)
    {
        var r = await new EvidencePipeline(pii, checker).RunAsync(Case, Req, 2, question, items, Synthetic, CancellationToken.None);
        return Check(name, predicate(r));
    }

    private static SelfTestRunner.CheckResult Check(string name, bool ok) =>
        new(name, ok ? "PASS" : "FAIL", "SYNTHETIC");
}
