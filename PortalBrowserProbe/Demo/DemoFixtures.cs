using PortalBrowserProbe.Pipeline;

namespace PortalBrowserProbe.Demo;

/// <summary>
/// EXPLICITLY SYNTHETIC ticket fixtures used to demonstrate the end-to-end experience (CS question ->
/// prefilter -> PII Review -> Ticket Checker -> private finding) with REAL models when live portal
/// processing is policy-blocked. All names, orgs, emails and numbers are invented. This is never live
/// data and must never be relabelled as such.
/// </summary>
public static class DemoFixtures
{
    public const string Question = "How was the form-level export mapping issue resolved for the affected customer?";

    public static IReadOnlyList<EvidencePipeline.TextItem> Items() => new List<EvidencePipeline.TextItem>
    {
        new("SRC-01-D", "DESCRIPTION",
            "<p>Export mapping not applied at form level for customer Brambleworth Widgets Ltd. Reporter Zelda Quillfeather.</p>"),
        new("SRC-01-01", "COMMENT",
            "<div>Root cause: mapping was configured at account level only, so form-level export skipped the custom fields.</div>"),
        new("SRC-01-02", "COMMENT",
            "<div>Workaround: re-apply the mapping at form level and re-publish the form. Confirmed working by the customer.</div>"),
        new("SRC-01-03", "COMMENT",
            "<div>Resolved in the 7.3.2 configuration update; no code change required. Contact zelda.quillfeather@brambleworth.example for sign-off.</div>"),
        // An item that should be blocked locally (synthetic secret) to show batch continues.
        new("SRC-02-01", "COMMENT",
            "<div>Leftover token 9f8A7b6C5d4E3f2A1b0C9d8E7f was still present in the staging config.</div>"),
    };
}
