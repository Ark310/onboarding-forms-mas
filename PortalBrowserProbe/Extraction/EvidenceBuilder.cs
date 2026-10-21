using System.Text.RegularExpressions;
using PortalBrowserProbe.Contracts;
using PortalBrowserProbe.Portal;
using PortalBrowserProbe.Privacy;

namespace PortalBrowserProbe.Extraction;

/// <summary>
/// Converts a raw capture into allow-listed structural evidence. Browser-agnostic, so it is
/// exercised identically by the synthetic self-test and the live probe.
/// </summary>
internal static class EvidenceBuilder
{
    private static readonly Regex FirstInteger = new(@"\d+", RegexOptions.CultureInvariant);
    private static readonly Regex ImgTag = new(@"<img\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex AnchorTag = new(@"<a\b[^>]*\bhref\s*=", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static TicketEvidence Build(RawTicketCapture raw)
    {
        // Only exact allow-listed label texts survive; anything else is dropped without trace.
        var labels = raw.LabelTexts
            .Select(t => t.Trim().TrimEnd(':', '*').Trim())
            .Where(t => VerifiedSelectors.TicketLabelAllowList.Contains(t, StringComparer.Ordinal))
            .Distinct(StringComparer.Ordinal)
            .OrderBy(t => t, StringComparer.Ordinal)
            .ToList();

        var comments = new List<CommentEvidence>();
        for (var i = 0; i < raw.CommentHtml.Count; i++)
        {
            var html = raw.CommentHtml[i];
            var (text, tags) = LocalPrivacyFilter.StripHtml(html);
            comments.Add(new CommentEvidence(
                Position: i + 1,
                Length: LocalPrivacyFilter.Bucket(text.Trim()),
                Images: ImgTag.Matches(html).Count,
                Links: AnchorTag.Matches(html).Count,
                Detections: LocalPrivacyFilter.Detect(text, tags),
                Signals: LocalPrivacyFilter.Signals(text),
                Visibility: VisibilityStatus.Unknown)); // no verified DOM marker exists for comment visibility
        }

        int? headerCount = null;
        if (raw.CommentHeaderText is not null)
        {
            var m = FirstInteger.Match(raw.CommentHeaderText);
            if (m.Success && int.TryParse(m.Value, out var n)) headerCount = n;
        }

        return new TicketEvidence(
            VerifiedLabelsPresent: labels,
            Description: DescriptionExtraction.NotExtracted_SelectorUnverified,
            CommentsRendered: comments.Count,
            CommentHeaderCount: headerCount,
            CommentCountConsistent: headerCount == comments.Count,
            Comments: comments,
            TotalDetections: LocalPrivacyFilter.Sum(comments.Select(c => c.Detections)),
            Privacy: new PrivacyDecision(
                FreeText: FreeTextRelease.Blocked,
                Visibility: VisibilityStatus.Unknown,
                Reuse: CrossCustomerReuse.NotReviewed,
                Names: NameDetection.NotSupported,
                ReleasableToCustomerSupport: false));
    }
}
