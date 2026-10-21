namespace PortalBrowserProbe.Contracts;

// ---------------------------------------------------------------------------------------------
// Public, browser-agnostic contract for reading portal evidence.
//
// Nothing in this file references Playwright. A future API-based implementation must be able to
// implement IPortalEvidenceReader without changing callers. Results carry only allow-listed
// structural metadata and detection counts; free-text ticket content is never part of the contract.
// ---------------------------------------------------------------------------------------------

/// <summary>Reads bounded, sanitized evidence from the support portal.</summary>
public interface IPortalEvidenceReader : IAsyncDisposable
{
    /// <summary>
    /// Establishes an authenticated session. The browser implementation opens a visible browser and
    /// waits for the operator to log in manually (including 2FA); it never sees or stores credentials.
    /// </summary>
    Task<PortalSessionResult> EnsureSessionAsync(CancellationToken cancellationToken);

    /// <summary>Runs one bounded search. Returns counts and an opaque search id, never result content.</summary>
    Task<PortalSearchResult> SearchAsync(PortalSearchRequest request, CancellationToken cancellationToken);

    /// <summary>
    /// Reads one operator-authorised result from a previous search, identified only by its position.
    /// Ticket identifiers and URLs stay inside the implementation.
    /// </summary>
    Task<PortalEvidenceResult> ReadResultAsync(PortalResultHandle handle, CancellationToken cancellationToken);
}

/// <summary>Outcome categories required by the probe brief.</summary>
public enum PortalLookupStatus
{
    Success,
    NoMatch,
    LoginRequired,
    IncompleteRetrieval,
    PrivacyBlocked,
    NavigationFailure
}

/// <summary>
/// Fixed, content-free step names used in failure reports. Using an enum (rather than exception
/// messages) guarantees that diagnostics cannot embed live portal content.
/// </summary>
public enum ProbeStep
{
    None,
    BrowserLaunch,
    LoginPage,
    SessionCheck,
    OpenAdvancedSearch,
    FillSearchTerm,
    SubmitSearch,
    ReadResultRows,
    ResolveResultLink,
    OpenTicket,
    WaitForComments,
    ExtractTicket,
    PrivacyFilter,
    OutputValidation
}

/// <summary>Which verified advanced-search text box receives the term.</summary>
public enum SearchField
{
    Comments,    // verified form control: commentsContain
    Description  // verified form control: descriptionContains
}

public sealed record PortalSessionResult(PortalLookupStatus Status, ProbeStep FailedStep);

/// <summary>One bounded search. The term is operator-supplied and is never echoed to output.</summary>
public sealed record PortalSearchRequest(string SearchTerm, SearchField Field);

/// <summary>Opaque reference to "result N of search S". Contains no portal identifiers.</summary>
public sealed record PortalResultHandle(Guid SearchId, int Position);

public sealed record PortalSearchResult(
    PortalLookupStatus Status,
    Guid SearchId,
    int RenderedResultRows,
    ProbeStep FailedStep);

public sealed record PortalEvidenceResult(
    string ProbeSchemaVersion,
    PortalLookupStatus Status,
    ProbeStep FailedStep,
    TicketEvidence? Evidence);

/// <summary>Coarse length bucket so text size is visible without revealing text.</summary>
public enum LengthBucket { Empty, Under200, From200To1K, From1KTo5K, Over5K }

/// <summary>Visibility of a record to customers. Not rendered in the verified DOM, so always Unknown here.</summary>
public enum VisibilityStatus { Unknown, HiddenFromExternal, VisibleToExternal }

/// <summary>Separate decision from visibility: may this evidence be reused for another customer?</summary>
public enum CrossCustomerReuse { NotReviewed, Approved, Rejected }

/// <summary>Release decision for free text. The first probe never releases free text.</summary>
public enum FreeTextRelease { Blocked }

/// <summary>Capability flags stated explicitly so consumers cannot mistake absence of detection for safety.</summary>
public enum NameDetection { NotSupported }

public enum DescriptionExtraction { NotExtracted_SelectorUnverified }

public sealed record DetectionCounts(
    int Emails,
    int Phones,
    int Urls,
    int IpAddresses,
    int CredentialIndicators,
    int QuotedEmailHeaders,
    int SignatureMarkers,
    int PromptInstructionIndicators,
    int LongDigitRuns,
    int HtmlTagsStripped);

/// <summary>Keyword signals only. A signal is not evidence of a confirmed resolution.</summary>
public sealed record ResolutionSignals(
    bool ResolvedWording,
    bool FixWording,
    bool WorkaroundWording,
    bool RootCauseWording,
    bool ConfirmationWording,
    bool VersionLikeToken);

public sealed record CommentEvidence(
    int Position,
    LengthBucket Length,
    int Images,
    int Links,
    DetectionCounts Detections,
    ResolutionSignals Signals,
    VisibilityStatus Visibility);

public sealed record PrivacyDecision(
    FreeTextRelease FreeText,
    VisibilityStatus Visibility,
    CrossCustomerReuse Reuse,
    NameDetection Names,
    bool ReleasableToCustomerSupport);

public sealed record TicketEvidence(
    IReadOnlyList<string> VerifiedLabelsPresent,
    DescriptionExtraction Description,
    int CommentsRendered,
    int? CommentHeaderCount,
    bool CommentCountConsistent,
    IReadOnlyList<CommentEvidence> Comments,
    DetectionCounts TotalDetections,
    PrivacyDecision Privacy);
