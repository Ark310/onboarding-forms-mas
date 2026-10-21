using System.Net;
using System.Text.RegularExpressions;
using PortalBrowserProbe.Contracts;

namespace PortalBrowserProbe.Privacy;

/// <summary>
/// Deterministic, local-only privacy filter. It counts sensitive-looking patterns and can produce a
/// redacted string for testing. LIMITATIONS (by design, stated rather than hidden):
///  - Personal and organisation NAMES are not detected; regex cannot do this reliably.
///  - "No match" never means "safe". The probe therefore never releases free text.
///  - Redact() exists to measure what a future filter would remove; its output is not released.
/// </summary>
public static class LocalPrivacyFilter
{
    private const RegexOptions Opts = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled;
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(2); // guards against pathological input

    private static Regex R(string pattern, RegexOptions extra = RegexOptions.None) => new(pattern, Opts | extra, Timeout);

    // HTML
    private static readonly Regex ScriptOrStyle = R(@"<(script|style)\b[^>]*>.*?</\1\s*>", RegexOptions.Singleline);
    private static readonly Regex HtmlTag = R(@"<[^>]+>");
    // Block-level boundaries become line breaks so line-anchored detectors (quoted headers, signatures) work.
    private static readonly Regex BlockBoundary = R(@"<\s*(br|/?p|/?div|/?li|/?tr|/?h[1-6]|/?blockquote)\b[^>]*>");

    // Quoted e-mail threads and signatures (cut from the first marker to the end of the text).
    private static readonly Regex QuotedHeader = R(@"^\s*(From|Sent|To|Cc|Subject|Date)\s*:.*$", RegexOptions.Multiline);
    private static readonly Regex SignatureMarker = R(@"^\s*(--\s*|regards,?|best regards,?|kind regards,?|thanks,?|thank you,?|cheers,?|sincerely,?)\s*$", RegexOptions.Multiline);

    // Credentials and secrets.
    private static readonly Regex[] Credential =
    {
        R(@"\b(password|passwd|pwd|pass|secret|client[_ -]?secret|api[_ -]?key|access[_ -]?key|token)\b\s*[:=]\s*\S+"),
        R(@"\bbearer\s+[A-Za-z0-9\-._~+/]{10,}=*"),
        R(@"\beyJ[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}"),            // JWT-shaped
        R(@"\b(server|data source)\s*=[^;\r\n]+;[^\r\n]*\b(password|pwd)\s*=[^;\r\n]+"),    // connection string
        R(@"\b(user(name)?|login)\s*[:=]\s*\S+")
    };

    // Contact and infrastructure details.
    private static readonly Regex Email = R(@"[A-Z0-9._%+\-]+@[A-Z0-9.\-]+\.[A-Z]{2,}");
    private static readonly Regex Url = R(@"\b(?:https?|ftp)://[^\s<>""']+");
    private static readonly Regex BareDomain = R(@"\b(?:[a-z0-9\-]+\.)+(?:com|net|org|io|ca|co|uk|us|info|biz|test|example|local|internal)\b(?:/[^\s<>""']*)?");
    private static readonly Regex IpV4 = R(@"\b(?:\d{1,3}\.){3}\d{1,3}\b");
    private static readonly Regex Phone = R(@"(?<![\w])\+?\d[\d\s().\-]{7,}\d(?![\w])");
    private static readonly Regex LongDigits = R(@"\b\d{6,}\b");

    // Text that tries to instruct an AI reader. Counted so downstream agents can treat the record as hostile.
    private static readonly Regex PromptInstruction = R(
        @"(ignore|disregard|forget)\s+(all\s+|any\s+|the\s+)?(previous|prior|above|earlier)\s+(instructions|rules|prompts?)" +
        @"|\byou are now\b|\bsystem prompt\b|\bnew instructions\b|\bact as (an?|the)\b" +
        @"|\breveal\b[^.\n]{0,40}\b(prompt|password|secret|key)s?\b");

    // Resolution keyword signals (not evidence of resolution).
    private static readonly Regex Resolved = R(@"\bresolv(ed|es|ing)?\b");
    private static readonly Regex Fix = R(@"\bfix(ed|es)?\b");
    private static readonly Regex Workaround = R(@"\bwork-?around\b");
    private static readonly Regex RootCause = R(@"\broot cause\b|\bcaused by\b");
    private static readonly Regex Confirm = R(@"\bconfirm(ed|s)?\b|\bworks now\b|\bworking now\b");
    private static readonly Regex VersionToken = R(@"\bv?\d+\.\d+(\.\d+)?\b");

    /// <summary>Strips HTML to plain text (scripts/styles removed, entities decoded). Returns tag count too.</summary>
    public static (string Text, int TagsStripped) StripHtml(string html)
    {
        var noScript = ScriptOrStyle.Replace(html, " ");
        var tags = HtmlTag.Matches(noScript).Count;
        var lines = BlockBoundary.Replace(noScript, "\n");
        var text = WebUtility.HtmlDecode(HtmlTag.Replace(lines, " "));
        return (text, tags);
    }

    /// <summary>Counts sensitive-looking patterns in already-stripped plain text.</summary>
    public static DetectionCounts Detect(string text, int htmlTagsStripped = 0)
    {
        var withoutEmails = Email.Replace(text, " ");
        var withoutUrls = Url.Replace(withoutEmails, " ");
        return new DetectionCounts(
            Emails: Email.Matches(text).Count,
            Phones: Phone.Matches(IpV4.Replace(withoutUrls, " ")).Count,
            Urls: Url.Matches(withoutEmails).Count + BareDomain.Matches(withoutUrls).Count,
            IpAddresses: IpV4.Matches(text).Count,
            CredentialIndicators: Credential.Sum(r => r.Matches(text).Count),
            QuotedEmailHeaders: QuotedHeader.Matches(text).Count,
            SignatureMarkers: SignatureMarker.Matches(text).Count,
            PromptInstructionIndicators: PromptInstruction.Matches(text).Count,
            LongDigitRuns: LongDigits.Matches(text).Count,
            HtmlTagsStripped: htmlTagsStripped);
    }

    public static ResolutionSignals Signals(string text) => new(
        Resolved.IsMatch(text), Fix.IsMatch(text), Workaround.IsMatch(text),
        RootCause.IsMatch(text), Confirm.IsMatch(text), VersionToken.IsMatch(text));

    /// <summary>
    /// Produces a redacted copy for TESTING the filter. Order matters: quoted threads and signatures are
    /// cut first, then secrets, then contact details. Names are NOT removed (see class remarks).
    /// </summary>
    public static string Redact(string html)
    {
        var (text, _) = StripHtml(html);

        var quoted = QuotedHeader.Match(text);
        if (quoted.Success) text = text[..quoted.Index] + " [QUOTED_EMAIL_REMOVED] ";

        var signature = SignatureMarker.Match(text);
        if (signature.Success) text = text[..signature.Index] + " [SIGNATURE_REMOVED] ";

        foreach (var c in Credential) text = c.Replace(text, "[CREDENTIAL]");
        text = Email.Replace(text, "[EMAIL]");
        text = Url.Replace(text, "[URL]");
        text = BareDomain.Replace(text, "[URL]");
        text = IpV4.Replace(text, "[IP]");
        text = Phone.Replace(text, "[PHONE]");
        text = LongDigits.Replace(text, "[NUMBER]");
        text = PromptInstruction.Replace(text, "[INSTRUCTION_TEXT]");
        return Regex.Replace(text, @"\s+", " ").Trim();
    }

    public static LengthBucket Bucket(string text) => text.Length switch
    {
        0 => LengthBucket.Empty,
        < 200 => LengthBucket.Under200,
        < 1000 => LengthBucket.From200To1K,
        < 5000 => LengthBucket.From1KTo5K,
        _ => LengthBucket.Over5K
    };

    public static DetectionCounts Sum(IEnumerable<DetectionCounts> items) => items.Aggregate(
        new DetectionCounts(0, 0, 0, 0, 0, 0, 0, 0, 0, 0),
        (a, b) => new DetectionCounts(a.Emails + b.Emails, a.Phones + b.Phones, a.Urls + b.Urls, a.IpAddresses + b.IpAddresses,
            a.CredentialIndicators + b.CredentialIndicators, a.QuotedEmailHeaders + b.QuotedEmailHeaders,
            a.SignatureMarkers + b.SignatureMarkers, a.PromptInstructionIndicators + b.PromptInstructionIndicators,
            a.LongDigitRuns + b.LongDigitRuns, a.HtmlTagsStripped + b.HtmlTagsStripped));
}
