using System.Text.RegularExpressions;
using PortalBrowserProbe.Contracts.V12;
using PortalBrowserProbe.Privacy;

namespace PortalBrowserProbe.Pipeline;

/// <summary>
/// Stage C / E local checks applied to model output before anything moves downstream.
/// </summary>
public static class OutputChecks
{
    private static readonly Regex PlaceholderToken = new(
        string.Join("|", V12.Placeholders.Select(Regex.Escape)), RegexOptions.CultureInvariant);
    private static readonly Regex AnyBracketToken = new(@"\[[A-Z_]{2,30}\]", RegexOptions.CultureInvariant);
    private static readonly Regex Ws = new(@"\s+", RegexOptions.CultureInvariant);

    /// <summary>
    /// Redaction-fidelity check. The reviewed text must be derivable from the reviewed INPUT only by
    /// replacing spans with approved placeholders:
    ///  - every literal (non-placeholder) segment must occur in the input, in order, without overlap
    ///    (whitespace runs are compared as single spaces);
    ///  - every gap of skipped non-whitespace input must be marked by at least one placeholder at that
    ///    position (no silent deletions that could flip meaning, e.g. dropping "not");
    ///  - bracket tokens that are not approved placeholders are rejected.
    /// This proves "no invented text"; it does not prove the redactions were sufficient.
    /// </summary>
    public static bool RedactionFidelity(string input, string sanitized)
    {
        if (AnyBracketToken.Matches(sanitized).Any(m => !V12.Placeholders.Contains(m.Value))) return false;

        var src = Ws.Replace(input, " ").Trim();

        // Walk sanitized as: literal0, ph, literal1, ph, literal2 ...
        var cursor = 0;
        var tokens = Tokenize(Ws.Replace(sanitized, " "));
        var pendingPlaceholder = false;
        foreach (var (isPlaceholder, value) in tokens)
        {
            if (isPlaceholder) { pendingPlaceholder = true; continue; }
            var literal = value.Trim();
            if (literal.Length == 0) continue;
            var at = src.IndexOf(literal, cursor, StringComparison.Ordinal);
            if (at < 0) return false;                                            // invented or reordered text
            var gap = src[cursor..at];
            if (gap.Trim().Length > 0 && !pendingPlaceholder) return false;       // unmarked deletion
            cursor = at + literal.Length;
            pendingPlaceholder = false;
        }
        var tail = src[cursor..];
        return tail.Trim().Length == 0 || pendingPlaceholder;                    // trailing deletion must be marked

        static List<(bool, string)> Tokenize(string s)
        {
            var list = new List<(bool, string)>(); var pos = 0;
            foreach (Match m in PlaceholderToken.Matches(s))
            {
                if (m.Index > pos) list.Add((false, s[pos..m.Index]));
                list.Add((true, m.Value)); pos = m.Index + m.Length;
            }
            if (pos < s.Length) list.Add((false, s[pos..]));
            return list;
        }
    }

    /// <summary>Re-runs every local detector on text that is about to move downstream. Any hit blocks.</summary>
    public static bool DetectorsClean(string text)
    {
        var d = LocalPrivacyFilter.Detect(text);
        return d.Emails == 0 && d.Phones == 0 && d.Urls == 0 && d.IpAddresses == 0 && d.CredentialIndicators == 0 &&
               d.QuotedEmailHeaders == 0 && d.PromptInstructionIndicators == 0 && d.LongDigitRuns == 0;
    }

    /// <summary>Stage C decision for one PII Review result item.</summary>
    public static BlockReason ApprovalGate(PiiReviewDecision d, string reviewedInput)
    {
        if (d.Decision != "APPROVE") return BlockReason.PiiReviewBlocked;
        if (d.Uncertainty != "LOW") return BlockReason.PiiReviewUncertain;
        if (d.ResidualConcerns.Count > 0) return BlockReason.PiiReviewResidualConcern;
        if (!RedactionFidelity(reviewedInput, d.SanitizedText)) return BlockReason.FidelityCheckFailed;
        if (!DetectorsClean(d.SanitizedText)) return BlockReason.PostCheckDetectorHit;
        return BlockReason.None;
    }
}
