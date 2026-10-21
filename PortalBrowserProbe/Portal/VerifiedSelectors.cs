namespace PortalBrowserProbe.Portal;

/// <summary>
/// Every selector and route the probe uses, with the evidence that verified it against the
/// rendered portal UI during discovery (2026-10-20). Selectors that were NOT verified are listed
/// at the bottom and are deliberately not used. Code-derived API field names are NOT DOM selectors.
/// </summary>
internal static class VerifiedSelectors
{
    public const string PortalOrigin = "https://support.contoso.example";
    public const string ApiHost = "support-api.contoso.example";

    // Verified: unauthenticated navigation redirected to /login?returnUrl=...
    public const string LoginPath = "/login";

    // Verified: advanced-search page route and title.
    public const string AdvancedSearchPath = "/bugs/advanced-search";

    // Verified: formcontrolname attributes read from the rendered inputs; fill() succeeded on commentsContain.
    public const string CommentsContainInput = "input[formcontrolname=\"commentsContain\"], input[name=\"commentsContain\"]";
    public const string DescriptionContainsInput = "input[formcontrolname=\"descriptionContains\"], input[name=\"descriptionContains\"]";

    // Verified: a <button> whose whole text is "Search" submitted the search (POST /api/advancedsearch/search).
    public const string SearchButtonTextPattern = @"^\s*Search\s*$";

    // Verified: after one search, 5 "tbody tr" rows rendered alongside a "5 results" count.
    public const string ResultRows = "tbody tr";

    // RUNTIME-VERIFIED ONLY: a link to /tickets/{id}/edit inside a result row. Discovery verified
    // ticket links on the page and inside list-page rows, but not inside advanced-search rows.
    // The probe fails closed (NavigationFailure) unless exactly one such link exists in the row.
    public const string RowTicketLink = "a[href*=\"/tickets/\"]";
    public const string TicketEditHrefPattern = @"^/tickets/\d+/edit$";

    // Verified: ticket pages render the custom element app-dynamic-ticket-edit.
    public const string TicketEditRoot = "app-dynamic-ticket-edit";

    // Verified: one .comment-html-content per comment; header count matched rendered count (1, 7, 7).
    public const string CommentBody = ".comment-html-content";
    public const string CommentHeader = ".section-header-comments";

    // Verified: <label> texts observed on ticket pages. Only these exact strings may be reported.
    public static readonly IReadOnlyList<string> TicketLabelAllowList = new[]
    {
        "Organization", "Project", "Priority", "Category", "Severity", "CSQA Owner",
        "Status", "Assigned to", "Title", "Change history", "Inline images", "Internal Only"
    };

    // Candidate description selectors, tried at runtime and accepted ONLY if exactly one matches, yields
    // non-empty text, and is not inside a comment block (see TryCaptureDescriptionAsync). None of these is
    // pre-verified from discovery; runtime verification decides. This is NOT whole-page scraping.
    public static readonly IReadOnlyList<string> DescriptionCandidateSelectors = new[]
    {
        "app-dynamic-ticket-edit [formcontrolname=\"bg_long_desc\"]", // public frontend databaseName DESCRIPTION
        "app-dynamic-ticket-edit [formcontrolname=\"description\"]",
        "app-dynamic-ticket-edit [data-field=\"description\"]",
        "app-dynamic-ticket-edit .ticket-description .ql-editor",
        "app-dynamic-ticket-edit .description .ql-editor",
        "app-dynamic-ticket-edit textarea[name=\"description\"]"
    };

    // NOT VERIFIED and therefore NOT USED:
    //  - description body container (never isolated in the DOM; candidates above are runtime-checked)
    //  - field VALUE elements (values sit inside dropdown buttons whose structure was not verified)
    //  - comment author / timestamp elements
    //  - any rendered internal/public visibility marker for existing comments
}
