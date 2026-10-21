using System.Text.RegularExpressions;
using PortalBrowserProbe.Contracts.V12;
using PortalBrowserProbe.Privacy;

namespace PortalBrowserProbe.Pipeline;

public enum PrefilterStatus { Ready, Blocked, Empty }

public enum BlockReason
{
    None,
    SuspectedUnresolvedSecret,
    PromptInstructionText,
    ExceedsLengthBound,
    RetrievalIncomplete,
    ModelStageDisabledForLiveText,
    PiiReviewBlocked,
    PiiReviewUncertain,
    PiiReviewResidualConcern,
    FidelityCheckFailed,
    PostCheckDetectorHit,
    ContractInvalid,
    ModelCallFailed
}

/// <summary>Stage A output for one text item. Text exists in process memory only.</summary>
public sealed class PrefilteredItem
{
    public required string SourceRef { get; init; }
    public required string Kind { get; init; }
    public required PrefilterStatus Status { get; init; }
    public BlockReason Reason { get; init; }
    public string Text { get; init; } = "";
    public IReadOnlyDictionary<string, int> PlaceholderCounts { get; init; } = new Dictionary<string, int>();
    public override string ToString() => $"[PrefilteredItem {SourceRef}: content withheld]";
}

/// <summary>
/// Stage A: deterministic local filtering before any model sees text.
///  1. HTML -> text (block tags become line breaks; scripts/styles removed).
///  2. Cut quoted e-mail history and signature blocks (from the first marker to the end).
///  3. Replace recognisable credentials, contact details and identifiers with placeholders.
///  4. BLOCK the item if a suspected secret, prompt-instruction text, or an over-length result remains.
/// Text is never truncated: an over-length item is blocked rather than shortened.
/// Names and organisations are NOT detected here; that is the explicit job of the PII Review stage.
/// </summary>
public static class LocalPrefilter
{
    private const RegexOptions O = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private static readonly TimeSpan T = TimeSpan.FromSeconds(2);

    private static readonly Regex QuotedHeader = new(@"^[ \t]*(From|Sent|To|Cc|Subject|Date)[ \t]*:.*$", O | RegexOptions.Multiline, T);
    private static readonly Regex Signature = new(@"^[ \t]*(--[ \t]*|regards,?|best regards,?|kind regards,?|thanks,?|thank you,?|cheers,?|sincerely,?)[ \t]*$", O | RegexOptions.Multiline, T);

    // Ordered (pattern, placeholder). Credentials first so "password: x@y.z" becomes [CREDENTIAL], not [EMAIL].
    private static readonly (Regex Pattern, string Placeholder)[] Replacements =
    {
        (new Regex(@"-----BEGIN [A-Z ]*PRIVATE KEY-----[\s\S]*?(-----END [A-Z ]*PRIVATE KEY-----|$)", O, T), "[CREDENTIAL]"),
        (new Regex(@"\b(password|passwd|pwd|passcode|secret|client[_ -]?secret|api[_ -]?key|access[_ -]?key|token)\b[ \t]*(is|=|:)[ \t]*\S+", O, T), "[CREDENTIAL]"),
        (new Regex(@"\bbearer[ \t]+[A-Za-z0-9\-._~+/]{10,}=*", O, T), "[CREDENTIAL]"),
        (new Regex(@"\beyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}", O, T), "[CREDENTIAL]"),
        (new Regex(@"\b(server|data source)[ \t]*=[^;\r\n]+;[^\r\n]*", O, T), "[CREDENTIAL]"),
        (new Regex(@"\b(user ?(name|id)?|login)[ \t]*(is|=|:)[ \t]*\S+", O, T), "[CREDENTIAL]"),
        (new Regex(@"[A-Z0-9._%+\-]+@[A-Z0-9.\-]+\.[A-Z]{2,}", O, T), "[EMAIL]"),
        (new Regex(@"\b(?:https?|ftp)://[^\s<>""']+", O, T), "[URL]"),
        (new Regex(@"\b(?:[a-z0-9\-]+\.)+(?:com|net|org|io|ca|co|uk|us|info|biz|test|example|local|internal)\b(?:/[^\s<>""']*)?", O, T), "[URL]"),
        (new Regex(@"\b(?:\d{1,3}\.){3}\d{1,3}\b", O, T), "[IP]"),
        (new Regex(@"(?<![\w])\+?\d[\d \t().\-]{7,}\d(?![\w])", O, T), "[PHONE]"),
        (new Regex(@"\b\d{6,}\b", O, T), "[NUMBER]"),
    };

    // Residual-secret heuristics evaluated AFTER replacement. Any hit blocks the item.
    private static readonly Regex[] ResidualSecret =
    {
        new(@"\b(password|passwd|passcode|secret|api[_ -]?key|private key|token|credentials?)\b[^.\n]{0,30}?\b(?=[A-Za-z0-9!@#$%^&*_\-+=]{6,}\b)(?=\S*\d)(?=\S*[A-Za-z])\S+", O, T),
        new(@"(?<![A-Za-z0-9])(?=[A-Za-z0-9+/_\-]{24,})(?=\S*\d)(?=\S*[a-z])(?=\S*[A-Z])[A-Za-z0-9+/_\-]{24,}={0,2}(?![A-Za-z0-9])", RegexOptions.CultureInvariant, T),
        new(@"-----BEGIN", O, T)
    };

    public static PrefilteredItem Run(string sourceRef, string kind, string rawHtmlOrText, int maxTextChars = V12.MaxItemTextChars)
    {
        var (text, _) = LocalPrivacyFilter.StripHtml(rawHtmlOrText);
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);

        text = CutFrom(text, QuotedHeader, "[QUOTED_EMAIL_REMOVED]", counts);
        text = CutFrom(text, Signature, "[SIGNATURE_REMOVED]", counts);

        foreach (var (pattern, placeholder) in Replacements)
        {
            var n = 0;
            text = pattern.Replace(text, _ => { n++; return placeholder; });
            if (n > 0) counts[placeholder] = counts.GetValueOrDefault(placeholder) + n;
        }

        text = Normalize(text);
        if (text.Length == 0 || IsOnlyPlaceholders(text))
            return new PrefilteredItem { SourceRef = sourceRef, Kind = kind, Status = PrefilterStatus.Empty, PlaceholderCounts = counts };

        BlockReason reason =
            ResidualSecret.Any(r => r.IsMatch(text)) ? BlockReason.SuspectedUnresolvedSecret :
            LocalPrivacyFilter.Detect(text).PromptInstructionIndicators > 0 ? BlockReason.PromptInstructionText :
            text.Length > maxTextChars ? BlockReason.ExceedsLengthBound :
            BlockReason.None;

        return reason == BlockReason.None
            ? new PrefilteredItem { SourceRef = sourceRef, Kind = kind, Status = PrefilterStatus.Ready, Text = text, PlaceholderCounts = counts }
            : new PrefilteredItem { SourceRef = sourceRef, Kind = kind, Status = PrefilterStatus.Blocked, Reason = reason, PlaceholderCounts = counts };
    }

    /// <summary>Collapses runs of spaces/tabs and blank lines; keeps line structure.</summary>
    public static string Normalize(string text)
    {
        var lines = text.Replace("\r\n", "\n").Split('\n').Select(l => Regex.Replace(l, @"[ \t ]+", " ").Trim());
        return Regex.Replace(string.Join("\n", lines), @"\n{3,}", "\n\n").Trim();
    }

    private static string CutFrom(string text, Regex marker, string placeholder, Dictionary<string, int> counts)
    {
        var m = marker.Match(text);
        if (!m.Success) return text;
        counts[placeholder] = counts.GetValueOrDefault(placeholder) + 1;
        return text[..m.Index] + "\n" + placeholder;
    }

    private static bool IsOnlyPlaceholders(string text) =>
        Regex.Replace(text, string.Join("|", V12.Placeholders.Select(Regex.Escape)), "").Trim().Length == 0;
}
