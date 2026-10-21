using System.Text.Json.Serialization;

namespace PortalBrowserProbe.Contracts.V12;

// ---------------------------------------------------------------------------------------------
// Schema "1.2" contracts for the PII Review and Ticket Checker stages.
// The MAS "1.0" contracts (KB_REQUEST, KB_RESPONSE, TICKET_CREATION_REQUEST) are untouched and live
// only in FormsHub_MAS_v0.3. These 1.1 types are separate on purpose: a 1.0 validator must never
// accept them, and the 1.1 validator accepts only the four message types defined here.
// Envelope fields mirror 1.0: schema_version, message_type, case_id, request_id, sender,
// sender_version, recipient, payload.
// ---------------------------------------------------------------------------------------------

public static class V12
{
    public const string SchemaVersion = "1.2";

    public const string PiiReviewRequest = "PII_REVIEW_REQUEST";
    public const string PiiReviewResult = "PII_REVIEW_RESULT";
    public const string TicketCheckRequest = "TICKET_CHECK_REQUEST";
    public const string TicketCheckResult = "TICKET_CHECK_RESULT";

    public const string Pipeline = "PortalEvidencePipeline";
    public const string PiiReviewer = "PiiReview";
    public const string TicketChecker = "TicketChecker";

    /// <summary>Placeholders that local code or the PII Review model may substitute for removed text.</summary>
    public static readonly IReadOnlyList<string> Placeholders = new[]
    {
        "[EMAIL]", "[PHONE]", "[URL]", "[IP]", "[NUMBER]", "[CREDENTIAL]",
        "[PERSON]", "[ORG]", "[ADDRESS]", "[ACCOUNT_ID]", "[CUSTOMER_CONTEXT]", "[REDACTED]",
        "[QUOTED_EMAIL_REMOVED]", "[SIGNATURE_REMOVED]"
    };

    public const int MaxItemTextChars = 2000;
    public const int MaxItems = 60;          // 5 tickets x (description + comments), bounded
    public const int MaxQuoteChars = 300;
    public const int MaxFindingChars = 1000;
}

public sealed record Envelope<TPayload>(
    [property: JsonPropertyName("schema_version")] string SchemaVersion,
    [property: JsonPropertyName("message_type")] string MessageType,
    [property: JsonPropertyName("case_id")] string CaseId,
    [property: JsonPropertyName("request_id")] string RequestId,
    [property: JsonPropertyName("sender")] string Sender,
    [property: JsonPropertyName("sender_version")] string SenderVersion,
    [property: JsonPropertyName("recipient")] string Recipient,
    [property: JsonPropertyName("payload")] TPayload Payload);

// ---- PII Review ------------------------------------------------------------------------------

public sealed record PiiReviewItem(
    [property: JsonPropertyName("source_ref")] string SourceRef,
    [property: JsonPropertyName("kind")] string Kind,            // DESCRIPTION | COMMENT | QUESTION
    [property: JsonPropertyName("text")] string Text);           // locally pre-filtered text

public sealed record PiiReviewRequestPayload(
    [property: JsonPropertyName("items")] IReadOnlyList<PiiReviewItem> Items);

public sealed record PiiReviewDecision(
    [property: JsonPropertyName("source_ref")] string SourceRef,
    [property: JsonPropertyName("decision")] string Decision,                 // APPROVE | BLOCK
    [property: JsonPropertyName("sanitized_text")] string SanitizedText,
    [property: JsonPropertyName("redaction_categories")] IReadOnlyList<string> RedactionCategories,
    [property: JsonPropertyName("uncertainty")] string Uncertainty,           // LOW | MEDIUM | HIGH
    [property: JsonPropertyName("residual_concerns")] IReadOnlyList<string> ResidualConcerns);

public sealed record PiiReviewResultPayload(
    [property: JsonPropertyName("items")] IReadOnlyList<PiiReviewDecision> Items);

// ---- Ticket Checker --------------------------------------------------------------------------

public sealed record CheckItem(
    [property: JsonPropertyName("source_ref")] string SourceRef,
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("text")] string Text);           // PII-approved, locally verified text

public sealed record TicketCheckRequestPayload(
    [property: JsonPropertyName("question")] string Question,    // PII-approved question text
    [property: JsonPropertyName("items")] IReadOnlyList<CheckItem> Items);

public sealed record CheckClassification(
    [property: JsonPropertyName("source_ref")] string SourceRef,
    [property: JsonPropertyName("classification")] string Classification,     // see Enums.Classifications
    [property: JsonPropertyName("evidence_quote")] string EvidenceQuote,      // exact substring of approved text
    [property: JsonPropertyName("applies_to")] string AppliesTo);             // UNKNOWN unless stated

public sealed record TicketCheckResultPayload(
    [property: JsonPropertyName("items")] IReadOnlyList<CheckClassification> Items,
    [property: JsonPropertyName("internal_finding")] string InternalFinding,
    [property: JsonPropertyName("confidence")] string Confidence,
    [property: JsonPropertyName("customer_releasable")] bool CustomerReleasable);

public static class Enums
{
    public static readonly HashSet<string> Decisions = new(StringComparer.Ordinal) { "APPROVE", "BLOCK" };
    public static readonly HashSet<string> Uncertainty = new(StringComparer.Ordinal) { "LOW", "MEDIUM", "HIGH" };
    public static readonly HashSet<string> Kinds = new(StringComparer.Ordinal) { "DESCRIPTION", "COMMENT", "QUESTION", "IMAGE_OBSERVATION", "TITLE", "STATUS" };
    public static readonly HashSet<string> RedactionCategories = new(StringComparer.Ordinal)
    {
        "PERSON_NAME", "ORG_NAME", "CONTACT", "ADDRESS", "ACCOUNT_ID", "CREDENTIAL",
        "INFRASTRUCTURE", "CUSTOMER_CONTEXT", "INTERNAL_COMMERCIAL", "OTHER"
    };
    public static readonly HashSet<string> Classifications = new(StringComparer.Ordinal)
    {
        "REPORTED_ISSUE", "SUSPECTED_CAUSE", "PROPOSED_WORKAROUND", "CONFIRMED_RESOLUTION", "ENHANCEMENT_REQUESTED", "DEVELOPMENT_IN_PROGRESS", "FIX_REPORTED", "OTHER"
    };
    public static readonly HashSet<string> Confidence = new(StringComparer.Ordinal) { "LOW", "MEDIUM", "HIGH" };
}
