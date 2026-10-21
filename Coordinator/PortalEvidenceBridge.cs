using System.Text.Json.Nodes;
using PortalBrowserProbe.Model;
using PortalBrowserProbe.Pipeline;
namespace FormsHub.Coordinator;

/// <summary>One live-evidence boundary shared by browser retrieval and regression tests. Only evidence
/// that actually passed PII + local checks + TicketChecker classification is eligible for internal CS.
/// This never changes customer_releasable=false. Models cannot grant public disclosure permission.</summary>
public sealed class PortalEvidenceBridge(IPiiReviewModel pii, ITicketCheckModel checker)
{
    public async Task<JsonNode> ReviewAsync(string question,string caseId,string requestId,int tickets,
        IReadOnlyList<EvidencePipeline.TextItem> items,IReadOnlyList<string> limits,CancellationToken ct,
        Action<EvidencePipeline.PrivateFinding>? internalSink=null)
    {
        JsonNode Result(string status,IEnumerable<(string SourceRef,string Text)>? evidence=null) {
            var r=TicketFinding.Create(caseId,requestId,status,evidence,limits);
            TicketFinding.Validate(r,caseId,requestId);return r;
        }
        if(items.Count==0)return Result("NO_RELEVANT_MATCH");
        if(items.Count>59)return Result("RETRIEVAL_FAILURE");
        EvidencePipeline.PrivateFinding? finding=null;
        var report=await new EvidencePipeline(pii,checker).RunAsync(caseId,requestId,tickets,question,items,
            ModelPolicyGate.ForOwnerAuthorizedPrivatePoc(),ct,x=>finding=x);
        if(finding is null)return Result(report.ItemsBlockedLocally+report.ItemsBlockedPostReview>0?"PRIVACY_BLOCKED":"RETRIEVAL_FAILURE");
        // Never send the unrestricted model summary to CS. CS receives only locally validated,
        // PII-approved source text from items the Checker classified as a confirmed resolution.
        var confirmed=finding.Items.Where(x=>x.Classification=="CONFIRMED_RESOLUTION").Take(10).ToArray();
        internalSink?.Invoke(finding);
        if(confirmed.Length==0)return Result("RELATED_NO_CONFIRMED_RESOLUTION");
        return Result("INTERNAL_FINDING_AVAILABLE",confirmed.Select(x=>(x.SourceRef,x.SanitizedText)));
    }
}
