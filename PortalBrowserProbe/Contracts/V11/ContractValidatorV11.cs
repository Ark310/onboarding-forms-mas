using System.Text.Json;
using System.Text.RegularExpressions;

namespace PortalBrowserProbe.Contracts.V11;

/// <summary>
/// Strict validator for schema "1.1" messages. Rejects (never coerces):
///  - any schema_version other than "1.1" (so "1.0" messages are not accepted here, and 1.1 messages
///    are never presented to the MAS 1.0 validators, which this probe does not touch);
///  - message types other than the expected one for the call site;
///  - wrong sender/recipient pairing; case_id / request_id that do not match the request;
///  - unknown enum values, oversize text, malformed source refs, unknown/duplicate/missing items;
///  - unexpected JSON properties (additionalProperties = false semantics).
/// Returns a content-free error code, never echoing message content.
/// </summary>
public static class ContractValidatorV11
{
    private static readonly Regex SourceRef = new(@"^SRC-(Q|\d{2}-(D|\d{2}))$", RegexOptions.CultureInvariant);
    private static readonly Regex IdPattern = new(@"^[A-Za-z0-9\-]{8,64}$", RegexOptions.CultureInvariant);

    private static readonly string[] EnvelopeProps = { "schema_version", "message_type", "case_id", "request_id", "sender", "sender_version", "recipient", "payload" };

    public sealed record Expectation(string MessageType, string Sender, string Recipient, string CaseId, string RequestId);

    public static bool IsValidSourceRef(string s) => SourceRef.IsMatch(s);

    /// <summary>Parses and validates a PII_REVIEW_RESULT against the request it answers.</summary>
    public static (Envelope<PiiReviewResultPayload>? Message, string Error) ParsePiiReviewResult(
        string json, Expectation expect, IReadOnlyCollection<string> requestedRefs)
    {
        if (!TryParseEnvelope(json, expect, out var payload, out var error)) return (null, error);

        if (!OnlyProps(payload, "items")) return (null, "payload-unexpected-property");
        if (!payload.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array) return (null, "items-missing");

        var decisions = new List<PiiReviewDecision>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var i in items.EnumerateArray())
        {
            if (!OnlyProps(i, "source_ref", "decision", "sanitized_text", "redaction_categories", "uncertainty", "residual_concerns"))
                return (null, "item-unexpected-property");
            var r = Str(i, "source_ref"); var d = Str(i, "decision"); var t = Str(i, "sanitized_text"); var u = Str(i, "uncertainty");
            var cats = StrArray(i, "redaction_categories"); var res = StrArray(i, "residual_concerns");
            if (r is null || d is null || t is null || u is null || cats is null || res is null) return (null, "item-field-missing");
            if (!SourceRef.IsMatch(r) || !requestedRefs.Contains(r) || !seen.Add(r)) return (null, "item-source-ref-invalid");
            if (!Enums.Decisions.Contains(d) || !Enums.Uncertainty.Contains(u)) return (null, "item-enum-invalid");
            if (t.Length > V11.MaxItemTextChars) return (null, "item-text-too-long");
            if (d == "APPROVE" && t.Trim().Length == 0) return (null, "item-approve-without-text");
            if (cats.Any(c => !Enums.RedactionCategories.Contains(c)) || res.Any(c => !Enums.RedactionCategories.Contains(c)) || res.Count > 10)
                return (null, "item-category-invalid");
            decisions.Add(new PiiReviewDecision(r, d, t, cats, u, res));
        }
        if (seen.Count != requestedRefs.Count) return (null, "items-incomplete");

        return (Wrap(expect, new PiiReviewResultPayload(decisions), json), "");
    }

    /// <summary>Parses and validates a TICKET_CHECK_RESULT against the request it answers.</summary>
    public static (Envelope<TicketCheckResultPayload>? Message, string Error) ParseTicketCheckResult(
        string json, Expectation expect, IReadOnlyDictionary<string, string> approvedTextByRef)
    {
        if (!TryParseEnvelope(json, expect, out var payload, out var error)) return (null, error);
        if (!OnlyProps(payload, "items", "internal_finding", "confidence", "customer_releasable")) return (null, "payload-unexpected-property");

        var finding = Str(payload, "internal_finding"); var conf = Str(payload, "confidence");
        if (finding is null || conf is null || !payload.TryGetProperty("customer_releasable", out var rel) ||
            rel.ValueKind is not (JsonValueKind.True or JsonValueKind.False) ||
            !payload.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array)
            return (null, "payload-field-missing");
        if (rel.ValueKind == JsonValueKind.True) return (null, "customer-releasable-must-be-false");
        if (finding.Length > V11.MaxFindingChars || !Enums.Confidence.Contains(conf)) return (null, "payload-field-invalid");

        var list = new List<CheckClassification>();
        foreach (var i in items.EnumerateArray())
        {
            if (!OnlyProps(i, "source_ref", "classification", "evidence_quote", "applies_to")) return (null, "item-unexpected-property");
            var r = Str(i, "source_ref"); var c = Str(i, "classification"); var q = Str(i, "evidence_quote"); var a = Str(i, "applies_to");
            if (r is null || c is null || q is null || a is null) return (null, "item-field-missing");
            if (!approvedTextByRef.TryGetValue(r, out var approved)) return (null, "item-source-ref-not-approved");
            if (!Enums.Classifications.Contains(c)) return (null, "item-enum-invalid");
            if (q.Length == 0 || q.Length > V11.MaxQuoteChars) return (null, "quote-length-invalid");
            // Exact-quote rule: the quote must appear verbatim (ordinal) in the approved text it cites.
            if (!approved.Contains(q, StringComparison.Ordinal)) return (null, "quote-not-in-approved-text");
            if (a.Length > 100) return (null, "applies-to-too-long");
            list.Add(new CheckClassification(r, c, q, a));
        }
        return (Wrap(expect, new TicketCheckResultPayload(list, finding, conf, false), json), "");
    }

    private static bool TryParseEnvelope(string json, Expectation expect, out JsonElement payload, out string error)
    {
        payload = default; error = "";
        JsonDocument doc;
        try { doc = JsonDocument.Parse(json); } catch (JsonException) { error = "json-invalid"; return false; }
        var root = doc.RootElement.Clone();
        doc.Dispose();
        if (root.ValueKind != JsonValueKind.Object || !OnlyProps(root, EnvelopeProps)) { error = "envelope-shape-invalid"; return false; }
        if (Str(root, "schema_version") != V11.SchemaVersion) { error = "schema-version-mismatch"; return false; }
        if (Str(root, "message_type") != expect.MessageType) { error = "message-type-mismatch"; return false; }
        if (Str(root, "sender") != expect.Sender || Str(root, "recipient") != expect.Recipient) { error = "routing-mismatch"; return false; }
        if (Str(root, "case_id") != expect.CaseId || Str(root, "request_id") != expect.RequestId) { error = "correlation-mismatch"; return false; }
        if (Str(root, "sender_version") is not { Length: > 0 and <= 32 }) { error = "sender-version-invalid"; return false; }
        if (!IdPattern.IsMatch(expect.CaseId) || !IdPattern.IsMatch(expect.RequestId)) { error = "id-pattern-invalid"; return false; }
        if (!root.TryGetProperty("payload", out payload) || payload.ValueKind != JsonValueKind.Object) { error = "payload-missing"; return false; }
        return true;
    }

    private static Envelope<T> Wrap<T>(Expectation e, T payload, string json)
    {
        using var doc = JsonDocument.Parse(json);
        return new Envelope<T>(V11.SchemaVersion, e.MessageType, e.CaseId, e.RequestId, e.Sender,
            doc.RootElement.GetProperty("sender_version").GetString()!, e.Recipient, payload);
    }

    private static bool OnlyProps(JsonElement e, params string[] allowed) =>
        e.ValueKind == JsonValueKind.Object && e.EnumerateObject().All(p => allowed.Contains(p.Name, StringComparer.Ordinal))
        && allowed.All(a => e.TryGetProperty(a, out _));

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static List<string>? StrArray(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var v) || v.ValueKind != JsonValueKind.Array) return null;
        var list = new List<string>();
        foreach (var x in v.EnumerateArray()) { if (x.ValueKind != JsonValueKind.String) return null; list.Add(x.GetString()!); }
        return list;
    }
}
