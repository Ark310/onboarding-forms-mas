using Microsoft.Playwright;
using PortalBrowserProbe.Portal;

namespace PortalBrowserProbe.Extraction;

/// <summary>
/// Reads ONLY verified elements from an already-open ticket page into a RawTicketCapture.
/// There is no fallback to whole-page text: if a verified element is missing, the caller gets an
/// exception and reports a content-free failure step.
/// </summary>
internal static class TicketPageExtractor
{
    public static async Task<RawTicketCapture> CaptureAsync(IPage page)
    {
        // <label> elements: raw texts stay in memory; EvidenceBuilder keeps only allow-listed labels.
        var labels = await page.Locator("label").AllInnerTextsAsync();

        // One innerHTML string per verified comment block (HTML is needed to count images/links).
        var commentHtml = await page.Locator(VerifiedSelectors.CommentBody)
            .EvaluateAllAsync<string[]>("els => els.map(e => e.innerHTML)");

        // The comment section header; only the first integer in it is used downstream.
        string? header = null;
        var headerLocator = page.Locator(VerifiedSelectors.CommentHeader);
        if (await headerLocator.CountAsync() > 0)
            header = await headerLocator.First.InnerTextAsync();

        return new RawTicketCapture { LabelTexts = labels, CommentHtml = commentHtml, CommentHeaderText = header };
    }
}
