using PortalBrowserProbe.Contracts.V12;
using PortalBrowserProbe.Model;

namespace PortalBrowserProbe.Pipeline;

/// <summary>Per-item pipeline outcome, content-free except for the finally-approved sanitized text.</summary>
public enum ItemOutcome { RetrievedSuccessfully, RetrievalIncomplete, PrivacyBlocked, EligibleForReview }

public sealed record ItemReport(
    string SourceRef, string Kind, ItemOutcome Outcome, BlockReason Reason,
    string? Classification, string? AppliesTo, string VisibilityStatus);

public sealed record BatchReport(
    string CaseId,
    int TicketsInspected,
    int ItemsTotal,
    int ItemsBlockedLocally,
    int ItemsBlockedByPolicy,
    int ItemsBlockedPostReview,
    int ItemsEligible,
    string? InternalFinding,
    string? CheckerConfidence,
    bool CustomerReleasable,
    string ModelPolicy,
    IReadOnlyList<ItemReport> Items);

/// <summary>
/// Orchestrates: Stage A (local pre-filter) -> PII Review -> Stage C (approval gate + fidelity +
/// detectors) -> Ticket Checker -> Stage E (exact-quote validation; customer release stays blocked).
///
/// One input text = one source_ref. The pipeline never returns raw text; it returns a BatchReport of
/// statuses, counts, classifications and the Checker's internal finding (which is built only from
/// PII-approved, locally re-checked text). Visibility is always UNKNOWN (no verified DOM marker), so
/// CustomerReleasable is always false.
/// </summary>
public sealed class EvidencePipeline(IPiiReviewModel pii, ITicketCheckModel checker)
{
    public sealed record TextItem(string SourceRef, string Kind, string RawHtmlOrText);

    /// <summary>One eligible finding with its approved sanitized text. Written ONLY to a private,
    /// internal-labelled artifact by the caller; never placed in a BatchReport, console or log.</summary>
    public sealed record PrivateFindingItem(string SourceRef, string Kind, string Classification, string AppliesTo, string SanitizedText, string EvidenceQuote = "");
    public sealed record PrivateFinding(string CaseId, string ApprovedQuestion, string InternalFinding, string Confidence, IReadOnlyList<PrivateFindingItem> Items);

    public async Task<BatchReport> RunAsync(
        string caseId, string requestId, int ticketsInspected,
        string rawQuestion, IReadOnlyList<TextItem> ticketItems,
        ModelPolicyGate.Status gate, CancellationToken ct,
        Action<PrivateFinding>? privateSink = null)
    {
        // ---- Stage A: pre-filter the question and every ticket item -----------------------------
        var question = LocalPrefilter.Run("SRC-Q", "QUESTION", rawQuestion);
        var prefiltered = ticketItems.Select(t => LocalPrefilter.Run(t.SourceRef, t.Kind, t.RawHtmlOrText)).ToList();

        var reports = new List<ItemReport>();
        var reviewInputs = new List<PiiReviewItem>();
        var reviewInputByRef = new Dictionary<string, string>(StringComparer.Ordinal);

        // The question must itself pass pre-filter and PII review before reaching Ticket Checker.
        if (question.Status != PrefilterStatus.Ready)
            return Blocked(caseId, ticketsInspected, prefiltered, question, gate, "question-blocked-locally");
        reviewInputs.Add(new PiiReviewItem(question.SourceRef, question.Kind, question.Text));
        reviewInputByRef[question.SourceRef] = question.Text;

        foreach (var p in prefiltered)
        {
            if (p.Status == PrefilterStatus.Ready)
            {
                reviewInputs.Add(new PiiReviewItem(p.SourceRef, p.Kind, p.Text));
                reviewInputByRef[p.SourceRef] = p.Text;
            }
            else
            {
                reports.Add(new ItemReport(p.SourceRef, p.Kind,
                    p.Status == PrefilterStatus.Empty ? ItemOutcome.RetrievalIncomplete : ItemOutcome.PrivacyBlocked,
                    p.Status == PrefilterStatus.Empty ? BlockReason.RetrievalIncomplete : p.Reason, null, null, "UNKNOWN"));
            }
        }

        // ---- PII Review -------------------------------------------------------------------------
        var caseOk = IsId(caseId) && IsId(requestId);
        if (!caseOk) return Fail(caseId, ticketsInspected, reports, gate, BlockReason.ContractInvalid);

        var reviewReq = new Envelope<PiiReviewRequestPayload>(V12.SchemaVersion, V12.PiiReviewRequest, caseId, requestId,
            V12.Pipeline, "0.1.0", V12.PiiReviewer, new PiiReviewRequestPayload(reviewInputs));

        var (reviewJson, reviewErr) = await pii.ReviewAsync(reviewReq, gate, ct);
        if (reviewJson is null)
        {
            // Policy-blocked or model failure: everything that reached review is blocked, not released.
            var reason = reviewErr == "policy-blocked" ? BlockReason.ModelStageDisabledForLiveText : BlockReason.ModelCallFailed;
            foreach (var r in reviewInputs.Where(r => r.SourceRef != "SRC-Q"))
                reports.Add(new ItemReport(r.SourceRef, r.Kind, ItemOutcome.PrivacyBlocked, reason, null, null, "UNKNOWN"));
            return Summarize(caseId, ticketsInspected, reports, null, null, gate);
        }

        var expect = new ContractValidatorV12.Expectation(V12.PiiReviewResult, V12.PiiReviewer, V12.Pipeline, caseId, requestId);
        var (reviewMsg, vErr) = ContractValidatorV12.ParsePiiReviewResult(reviewJson, expect, reviewInputByRef.Keys.ToHashSet());
        if (reviewMsg is null)
        {
            foreach (var r in reviewInputs.Where(r => r.SourceRef != "SRC-Q"))
                reports.Add(new ItemReport(r.SourceRef, r.Kind, ItemOutcome.PrivacyBlocked, BlockReason.ContractInvalid, null, null, "UNKNOWN"));
            return Summarize(caseId, ticketsInspected, reports, null, null, gate);
        }

        // ---- Stage C: approval gate on each reviewed item ---------------------------------------
        var approved = new List<CheckItem>();
        var approvedTextByRef = new Dictionary<string, string>(StringComparer.Ordinal);
        string? approvedQuestion = null;

        foreach (var d in reviewMsg.Payload.Items)
        {
            var gateReason = OutputChecks.ApprovalGate(d, reviewInputByRef[d.SourceRef]);
            if (d.SourceRef == "SRC-Q")
            {
                if (gateReason == BlockReason.None) approvedQuestion = d.SanitizedText;
                continue; // the question is not a reportable item
            }
            var kind = reviewInputs.First(r => r.SourceRef == d.SourceRef).Kind;
            if (gateReason == BlockReason.None)
            {
                approved.Add(new CheckItem(d.SourceRef, kind, d.SanitizedText));
                approvedTextByRef[d.SourceRef] = d.SanitizedText;
            }
            else
            {
                reports.Add(new ItemReport(d.SourceRef, kind, ItemOutcome.PrivacyBlocked, gateReason, null, null, "UNKNOWN"));
            }
        }

        if (approvedQuestion is null || approved.Count == 0) {
            if(approvedQuestion is null) {
                var qDecision=reviewMsg.Payload.Items.FirstOrDefault(x=>x.SourceRef=="SRC-Q");
                var reason=qDecision is null?BlockReason.ContractInvalid:OutputChecks.ApprovalGate(qDecision,reviewInputByRef["SRC-Q"]);
                reports.Add(new ItemReport("SRC-Q","QUESTION",ItemOutcome.PrivacyBlocked,reason,null,null,"UNKNOWN"));
            }
            return Summarize(caseId, ticketsInspected, reports, null, null, gate);
        }

        // ---- Ticket Checker ---------------------------------------------------------------------
        var checkReq = new Envelope<TicketCheckRequestPayload>(V12.SchemaVersion, V12.TicketCheckRequest, caseId, requestId,
            V12.Pipeline, "0.1.0", V12.TicketChecker, new TicketCheckRequestPayload(approvedQuestion, approved));

        var (checkJson, _) = await checker.CheckAsync(checkReq, gate, ct);
        if (checkJson is null)
        {
            foreach (var a in approved)
                reports.Add(new ItemReport(a.SourceRef, a.Kind, ItemOutcome.EligibleForReview, BlockReason.ModelCallFailed, null, null, "UNKNOWN"));
            return Summarize(caseId, ticketsInspected, reports, null, null, gate);
        }

        var checkExpect = new ContractValidatorV12.Expectation(V12.TicketCheckResult, V12.TicketChecker, V12.Pipeline, caseId, requestId);
        var (checkMsg, _) = ContractValidatorV12.ParseTicketCheckResult(checkJson, checkExpect, approvedTextByRef);
        if (checkMsg is null)
        {
            foreach (var a in approved)
                reports.Add(new ItemReport(a.SourceRef, a.Kind, ItemOutcome.EligibleForReview, BlockReason.ContractInvalid, null, null, "UNKNOWN"));
            return Summarize(caseId, ticketsInspected, reports, null, null, gate);
        }

        // Stage E: quotes already validated as exact substrings by the contract validator.
        var findingItems = new List<PrivateFindingItem>();
        foreach (var a in approved)
        {
            var cls = checkMsg.Payload.Items.FirstOrDefault(i => i.SourceRef == a.SourceRef);
            reports.Add(new ItemReport(a.SourceRef, a.Kind, ItemOutcome.EligibleForReview, BlockReason.None,
                cls?.Classification, cls?.AppliesTo, "UNKNOWN"));
            // Private sink carries the approved sanitized text for the internal tester view only.
            findingItems.Add(new PrivateFindingItem(a.SourceRef, a.Kind, cls?.Classification ?? "OTHER", cls?.AppliesTo ?? "UNKNOWN", a.Text, cls?.EvidenceQuote ?? ""));
        }

        // The private finding (with sanitized text) is handed to the caller's sink only, never to the report.
        privateSink?.Invoke(new PrivateFinding(caseId, approvedQuestion, checkMsg.Payload.InternalFinding, checkMsg.Payload.Confidence, findingItems));

        return Summarize(caseId, ticketsInspected, reports, checkMsg.Payload.InternalFinding, checkMsg.Payload.Confidence, gate);
    }

    private static bool IsId(string s) => System.Text.RegularExpressions.Regex.IsMatch(s, @"^[A-Za-z0-9\-]{8,64}$");

    private static BatchReport Blocked(string caseId, int tickets, List<PrefilteredItem> prefiltered, PrefilteredItem question, ModelPolicyGate.Status gate, string _)
    {
        var reports = prefiltered.Select(p => new ItemReport(p.SourceRef, p.Kind,
            p.Status == PrefilterStatus.Ready ? ItemOutcome.PrivacyBlocked : ItemOutcome.RetrievalIncomplete,
            p.Status == PrefilterStatus.Ready ? BlockReason.None : BlockReason.RetrievalIncomplete, null, null, "UNKNOWN")).ToList();
        return Summarize(caseId, tickets, reports, null, null, gate);
    }

    private static BatchReport Fail(string caseId, int tickets, List<ItemReport> reports, ModelPolicyGate.Status gate, BlockReason _)
        => Summarize(caseId, tickets, reports, null, null, gate);

    private static BatchReport Summarize(string caseId, int tickets, List<ItemReport> reports, string? finding, string? confidence, ModelPolicyGate.Status gate)
        => new(
            caseId, tickets, reports.Count,
            reports.Count(r => r.Outcome == ItemOutcome.PrivacyBlocked && r.Reason != BlockReason.ModelStageDisabledForLiveText && r.Reason != BlockReason.ContractInvalid && r.Reason != BlockReason.ModelCallFailed && r.Reason != BlockReason.PiiReviewBlocked && r.Reason != BlockReason.PiiReviewUncertain && r.Reason != BlockReason.PiiReviewResidualConcern && r.Reason != BlockReason.FidelityCheckFailed && r.Reason != BlockReason.PostCheckDetectorHit),
            reports.Count(r => r.Reason == BlockReason.ModelStageDisabledForLiveText),
            reports.Count(r => r.Reason is BlockReason.PiiReviewBlocked or BlockReason.PiiReviewUncertain or BlockReason.PiiReviewResidualConcern or BlockReason.FidelityCheckFailed or BlockReason.PostCheckDetectorHit),
            reports.Count(r => r.Outcome == ItemOutcome.EligibleForReview && r.Reason == BlockReason.None),
            finding, confidence, false,
            gate.LiveTextAllowed ? "live-text-allowed" : "live-text-blocked",
            reports.OrderBy(r => r.SourceRef, StringComparer.Ordinal).ToList());
}
