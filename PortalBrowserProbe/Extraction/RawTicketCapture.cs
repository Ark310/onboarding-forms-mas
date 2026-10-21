namespace PortalBrowserProbe.Extraction;

/// <summary>
/// Raw, live ticket content captured from the page. It exists ONLY in process memory, is never
/// serialised, logged or written to disk, and is discarded once EvidenceBuilder has produced the
/// sanitized evidence. ToString() is overridden so accidental logging cannot print content.
/// </summary>
internal sealed class RawTicketCapture
{
    public required IReadOnlyList<string> LabelTexts { get; init; }
    public required IReadOnlyList<string> CommentHtml { get; init; }
    public string? CommentHeaderText { get; init; }

    public override string ToString() => "[RawTicketCapture: content withheld]";

    /// <summary>All raw strings, used by OutputValidator as "must not appear in output" canaries.</summary>
    public IEnumerable<string> AllRawStrings()
    {
        foreach (var s in LabelTexts) yield return s;
        foreach (var s in CommentHtml) yield return s;
        if (CommentHeaderText is not null) yield return CommentHeaderText;
    }
}
