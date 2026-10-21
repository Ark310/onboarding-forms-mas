using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
namespace FormsHub.Coordinator;

/// <summary>
/// Private tester contract. The owner is testing the support roles internally, not publishing a
/// customer chat service. Only PII-reviewed, locally rechecked evidence may enter this message.
/// Internal preview is NOT external disclosure permission; portal visibility/reuse remain unknown.
/// Real ticket IDs, portal URLs, authors and raw HTML are deliberately not contract fields.
/// </summary>
public static class TicketFinding
{
    public static readonly string[] Statuses = ["INTERNAL_FINDING_AVAILABLE", "RELATED_NO_CONFIRMED_RESOLUTION", "NO_RELEVANT_MATCH", "RETRIEVAL_FAILURE", "PRIVACY_BLOCKED", "NOT_SHAREABLE"];
    public static JsonObject Create(string caseId, string requestId, string status,
        IEnumerable<(string SourceRef, string Text)>? evidence = null, IEnumerable<string>? limitations = null)
    {
        var items = new JsonArray();
        foreach (var e in evidence ?? []) items.Add(new JsonObject { ["source_ref"] = e.SourceRef, ["text"] = e.Text, ["classification"]="OTHER", ["evidence_quote"]=e.Text[..Math.Min(300,e.Text.Length)], ["kind"]="COMMENT" });
        return new JsonObject {
            ["schema_version"]="1.2", ["message_type"]="TICKET_FINDING", ["case_id"]=caseId,
            ["request_id"]=requestId, ["sender"]="TicketChecker", ["sender_version"]="0.5.2",
            ["recipient"]="CustomerSupport", ["payload"]=new JsonObject {
                ["mode"]="LIVE", ["audience"]="INTERNAL_POC", ["status"]=status,
                ["customer_releasable"]=false, ["external_visibility"]="UNKNOWN", ["cross_customer_reuse"]="NOT_REVIEWED",
                ["evidence"]=items, ["limitations"]=new JsonArray((limitations??[]).Select(x=>(JsonNode?)JsonValue.Create(x)).ToArray())
            }
        };
    }
    public static void Validate(JsonNode message, string caseId, string requestId)
    {
        if(message is not JsonObject root || root.Count!=8 || new[]{"schema_version","message_type","case_id","request_id","sender","sender_version","recipient","payload"}.Any(k=>!root.ContainsKey(k)))throw new InvalidDataException("Finding envelope shape");
        if(message["sender_version"]?.GetValue<string>()!="0.5.2")throw new InvalidDataException("Finding producer mismatch");
        Gate.Correlate(message,"TICKET_FINDING",caseId,requestId,"TicketChecker","CustomerSupport");
        if (message["schema_version"]?.GetValue<string>()!="1.2") throw new InvalidDataException("Ticket finding version mismatch");
        var p=message["payload"]!;
        if(p is not JsonObject po || po.Count!=8 || new[]{"mode","audience","status","customer_releasable","external_visibility","cross_customer_reuse","evidence","limitations"}.Any(k=>!po.ContainsKey(k)))throw new InvalidDataException("Finding payload shape");
        if(p["limitations"] is not JsonArray lim || lim.Count>100 || lim.Any(x=>x is null || x.GetValue<string>().Length>1000))throw new InvalidDataException("Finding limits shape");
        if (p["mode"]?.GetValue<string>()!="LIVE" || p["audience"]?.GetValue<string>()!="INTERNAL_POC" ||
            p["external_visibility"]?.GetValue<string>()!="UNKNOWN" || p["cross_customer_reuse"]?.GetValue<string>()!="NOT_REVIEWED" ||
            p["customer_releasable"]?.GetValue<bool>()!=false || !Statuses.Contains(p["status"]?.GetValue<string>()))
            throw new InvalidDataException("Unsafe ticket finding state");
        var ev=p["evidence"]!.AsArray();
        if (p["status"]!.GetValue<string>()!="INTERNAL_FINDING_AVAILABLE" && ev.Count!=0)
            throw new InvalidDataException("Blocked ticket text may not cross this boundary");
        if (p["status"]!.GetValue<string>()=="INTERNAL_FINDING_AVAILABLE" && ev.Count==0)
            throw new InvalidDataException("Internal finding needs reviewed evidence");
        if (ev.Count>10) throw new InvalidDataException("Too many evidence items");
        foreach(var e in ev) {
            if(e is not JsonObject o || o.Count!=5 || !PortalBrowserProbe.Contracts.V12.Enums.Classifications.Contains(e["classification"]?.GetValue<string>()??"") ||
                !PortalBrowserProbe.Contracts.V12.Enums.Kinds.Contains(e["kind"]?.GetValue<string>()??""))throw new InvalidDataException("Invalid typed evidence");
            var quote=e["evidence_quote"]?.GetValue<string>()??"";
            if(quote.Length is <1 or >300 || !(e["text"]?.GetValue<string>()??"").Contains(quote,StringComparison.Ordinal))throw new InvalidDataException("Invalid evidence quote");
        }
        foreach(var e in ev) if (!Regex.IsMatch(e!["source_ref"]!.GetValue<string>(),@"^SRC-\d{2}-(D|T|S|I\d{2}|\d{2})(-P\d{2})?$") ||
            e["text"]!.GetValue<string>().Length is <1 or >2000) throw new InvalidDataException("Invalid evidence bounds");
    }
}
