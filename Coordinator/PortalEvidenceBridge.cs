using System.Text.Json.Nodes;
using PortalBrowserProbe.Model;
using PortalBrowserProbe.Pipeline;
namespace FormsHub.Coordinator;

public sealed class PortalEvidenceBridge(IPiiReviewModel pii, ITicketCheckModel checker)
{
    public async Task<JsonNode> ReviewAsync(string question,string caseId,string requestId,int tickets,
        IReadOnlyList<EvidencePipeline.TextItem> items,IReadOnlyList<string> limits,CancellationToken ct,
        Action<EvidencePipeline.PrivateFinding>? internalSink=null)
    {
        var notes=limits.ToList();
        JsonNode Result(string status,IEnumerable<(string SourceRef,string Text)>? evidence=null) {
            var r=TicketFinding.Create(caseId,requestId,status,evidence,notes.Distinct().Take(100));TicketFinding.Validate(r,caseId,requestId);return r;
        }
        if(items.Count==0)return Result("NO_RELEVANT_MATCH");
        if(items.Select(x=>x.SourceRef).Distinct().Count()!=items.Count)return Result("RETRIEVAL_FAILURE");
        var selected=new List<EvidencePipeline.PrivateFindingItem>();bool reviewed=false,blocked=false,failed=false;
        // Pack complete tickets into bounded batches to amortize model calls without losing thread context.
        var batches=new List<EvidencePipeline.TextItem[]>();var pending=new List<EvidencePipeline.TextItem>();int ticketCount=0;
        foreach(var group in items.GroupBy(x=>x.SourceRef.Length>=6?x.SourceRef[..6]:"INVALID")) {
            var ticket=group.ToArray();
            if(ticket.Length>59){notes.Add("One ticket exceeded the review item cap and was excluded.");failed=true;continue;}
            if(pending.Count>0&&(ticketCount>=4||pending.Count+ticket.Length>59||pending.Sum(x=>Math.Min(2000,x.RawHtmlOrText.Length))+ticket.Sum(x=>Math.Min(2000,x.RawHtmlOrText.Length))>24000)) {
                batches.Add(pending.ToArray());pending.Clear();ticketCount=0;
            }
            pending.AddRange(ticket);ticketCount++;
        }
        if(pending.Count>0)batches.Add(pending.ToArray());
        using var concurrency=new SemaphoreSlim(2);
        var reviews=await Task.WhenAll(batches.Select(async batch=> {
            await concurrency.WaitAsync(ct);
            try {
                EvidencePipeline.PrivateFinding? finding=null;
                var report=await new EvidencePipeline(pii,checker).RunAsync(caseId,requestId,tickets,question,batch,
                    ModelPolicyGate.ForOwnerAuthorizedPrivatePoc(),ct,x=>finding=x);
                return (Report:report,Finding:finding);
            }finally{concurrency.Release();}
        }));
        // Aggregate in input order, not completion order, so evidence references remain stable.
        foreach(var review in reviews) {
            var report=review.Report;var finding=review.Finding;
            blocked|=report.ItemsBlockedLocally+report.ItemsBlockedPostReview>0;
            foreach(var reason in report.Items.Where(x=>x.Reason!=BlockReason.None).GroupBy(x=>x.Reason)) {
                var note=$"Review diagnostic: {reason.Key}; items={reason.Count()}.";
                Console.WriteLine("  [Review] "+note);notes.Add(note);
            }
            Console.WriteLine($"  [Review] approved={report.ItemsEligible}, local-blocked={report.ItemsBlockedLocally}, post-review-blocked={report.ItemsBlockedPostReview}.");
            if(finding is null){failed=true;continue;}
            reviewed=true;internalSink?.Invoke(finding);
            if(finding.Confidence=="LOW"){notes.Add("Low-confidence ticket interpretation withheld.");continue;}
            var relevant=finding.Items.GroupBy(x=>x.SourceRef[..6]).Where(g=>EvidenceRelevance.ContextCompatible(question,string.Join("\n",g.Select(x=>x.SanitizedText)))).SelectMany(x=>x).ToArray();
            if(relevant.Length<finding.Items.Count)notes.Add("Historical evidence lacking the requested product context was withheld.");
            var useful=relevant.Where(x=>x.Classification is "SUSPECTED_CAUSE" or "CONFIRMED_RESOLUTION" or "FIX_REPORTED" or "ENHANCEMENT_REQUESTED" or "DEVELOPMENT_IN_PROGRESS" or "PROPOSED_WORKAROUND").ToArray();
            if(useful.Length>0) {
                selected.AddRange(useful);
                // Same-ticket issue/image context accompanies the fix; unrelated items never cross.
                selected.AddRange(relevant.Where(x=>(x.Classification=="REPORTED_ISSUE" || x.Kind=="STATUS")&&useful.Any(u=>u.SourceRef[..6]==x.SourceRef[..6])).Take(2));
            }
        }
        if(blocked)notes.Add("Some text was privacy-blocked; conclusions cover only approved evidence.");
        if(failed)notes.Add("Some ticket reviews were incomplete or failed; no exhaustive negative conclusion is supported.");
        if(selected.Count==0)return Result(reviewed?"RELATED_NO_CONFIRMED_RESOLUTION":blocked?"PRIVACY_BLOCKED":"RETRIEVAL_FAILURE");
        var output=Result("INTERNAL_FINDING_AVAILABLE",selected.Take(10).Select(x=>(x.SourceRef,x.SanitizedText)));
        var ev=output["payload"]!["evidence"]!.AsArray();
        for(int i=0;i<ev.Count;i++) {
            ev[i]!["classification"]=selected[i].Classification;
            ev[i]!["evidence_quote"]=selected[i].EvidenceQuote;
            ev[i]!["kind"]=selected[i].Kind;
        }
        TicketFinding.Validate(output,caseId,requestId);return output;
    }
}
