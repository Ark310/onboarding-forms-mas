using System.Text.Json;
using System.Text.RegularExpressions;
using PortalBrowserProbe.Contracts.V12;
using PortalBrowserProbe.Model;

namespace PortalBrowserProbe.SelfTest;

/// <summary>
/// Deterministic stand-ins for the two model stages, used ONLY by synthetic end-to-end tests.
/// They emit schema-valid JSON. The PII reviewer replaces a fixed set of synthetic names/orgs with
/// approved placeholders (changing nothing else, so the fidelity check passes) and can be configured
/// to BLOCK, raise uncertainty, raise residual concerns, or misbehave (invent text / bad quote) so the
/// local output checks can be proven to catch those cases.
/// </summary>
public sealed class SyntheticPiiReviewModel : IPiiReviewModel
{
    public enum Mode { Approve, Block, HighUncertainty, ResidualConcern, InventText, UnapprovedPlaceholder }
    private readonly Mode _mode;
    public SyntheticPiiReviewModel(Mode mode = Mode.Approve) => _mode = mode;

    // Fixed synthetic identities the reviewer "recognises" and replaces.
    private static readonly (Regex Rx, string Ph, string Cat)[] Known =
    {
        (new Regex(@"Zelda Quillfeather", RegexOptions.IgnoreCase), "[PERSON]", "PERSON_NAME"),
        (new Regex(@"Barnaby Thistlewood", RegexOptions.IgnoreCase), "[PERSON]", "PERSON_NAME"),
        (new Regex(@"Brambleworth Widgets Ltd\.?", RegexOptions.IgnoreCase), "[ORG]", "ORG_NAME"),
        (new Regex(@"Quernstone Analytics Inc\.?", RegexOptions.IgnoreCase), "[ORG]", "ORG_NAME"),
    };

    public Task<(string? Json, string Error)> ReviewAsync(Envelope<PiiReviewRequestPayload> request, ModelPolicyGate.Status gate, CancellationToken ct)
    {
        if (!gate.LiveTextAllowed) return Task.FromResult<(string?, string)>((null, "policy-blocked"));

        var items = new List<object>();
        foreach (var it in request.Payload.Items)
        {
            var cats = new List<string>();
            var text = it.Text;
            foreach (var (rx, ph, cat) in Known)
                if (rx.IsMatch(text)) { text = rx.Replace(text, ph); if (!cats.Contains(cat)) cats.Add(cat); }

            string decision = "APPROVE", uncertainty = "LOW";
            var residual = new List<string>();
            switch (_mode)
            {
                case Mode.Block: decision = "BLOCK"; text = ""; break;
                case Mode.HighUncertainty: uncertainty = "HIGH"; break;
                case Mode.ResidualConcern: residual.Add("CUSTOMER_CONTEXT"); break;
                case Mode.InventText: text += " EXTRA-INVENTED-SENTENCE."; break;
                case Mode.UnapprovedPlaceholder: text = text + " [MADE_UP]"; break;
            }

            items.Add(new Dictionary<string, object>
            {
                ["source_ref"] = it.SourceRef, ["decision"] = decision, ["sanitized_text"] = text,
                ["redaction_categories"] = cats, ["uncertainty"] = uncertainty, ["residual_concerns"] = residual
            });
        }
        return Task.FromResult<(string?, string)>((Envelope(request, "PII_REVIEW_RESULT", "PiiReview", "PortalEvidencePipeline",
            new Dictionary<string, object> { ["items"] = items }), ""));
    }

    internal static string Envelope(dynamic req, string type, string sender, string recipient, object payload) =>
        JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["schema_version"] = "1.2", ["message_type"] = type, ["case_id"] = (string)req.CaseId,
            ["request_id"] = (string)req.RequestId, ["sender"] = sender, ["sender_version"] = "synthetic",
            ["recipient"] = recipient, ["payload"] = payload
        });
}

public sealed class SyntheticTicketCheckModel : ITicketCheckModel
{
    public enum Mode { Normal, FabricatedQuote, ClaimReleasable }
    private readonly Mode _mode;
    public SyntheticTicketCheckModel(Mode mode = Mode.Normal) => _mode = mode;

    public Task<(string? Json, string Error)> CheckAsync(Envelope<TicketCheckRequestPayload> request, ModelPolicyGate.Status gate, CancellationToken ct)
    {
        if (!gate.LiveTextAllowed) return Task.FromResult<(string?, string)>((null, "policy-blocked"));

        var items = new List<object>();
        foreach (var it in request.Payload.Items)
        {
            // Take a real substring as the evidence quote (first ~40 chars), unless misbehaving.
            var quote = it.Text.Length <= 40 ? it.Text : it.Text[..40];
            if (_mode == Mode.FabricatedQuote) quote = "THIS QUOTE IS NOT IN THE TEXT";
            var cls = Regex.IsMatch(it.Text, "resolv|fixed", RegexOptions.IgnoreCase) ? "CONFIRMED_RESOLUTION"
                    : Regex.IsMatch(it.Text, "workaround", RegexOptions.IgnoreCase) ? "PROPOSED_WORKAROUND"
                    : "REPORTED_ISSUE";
            items.Add(new Dictionary<string, object>
            {
                ["source_ref"] = it.SourceRef, ["classification"] = cls, ["evidence_quote"] = quote, ["applies_to"] = "UNKNOWN"
            });
        }
        var payload = new Dictionary<string, object>
        {
            ["items"] = items, ["internal_finding"] = "Synthetic internal finding for test only.",
            ["confidence"] = "MEDIUM", ["customer_releasable"] = _mode == Mode.ClaimReleasable
        };
        return Task.FromResult<(string?, string)>((SyntheticPiiReviewModel.Envelope(request, "TICKET_CHECK_RESULT", "TicketChecker", "PortalEvidencePipeline", payload), ""));
    }
}
