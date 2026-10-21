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
        foreach (var e in evidence ?? []) items.Add(new JsonObject { ["source_ref"] = e.SourceRef, ["text"] = e.Text });
        return new JsonObject {
            ["schema_version"]="1.1", ["message_type"]="TICKET_FINDING", ["case_id"]=caseId,
            ["request_id"]=requestId, ["sender"]="TicketChecker", ["sender_version"]="0.5.1",
            ["recipient"]="CustomerSupport", ["payload"]=new JsonObject {
                ["mode"]="LIVE", ["audience"]="INTERNAL_POC", ["status"]=status,
                ["customer_releasable"]=false, ["external_visibility"]="UNKNOWN", ["cross_customer_reuse"]="NOT_REVIEWED",
                ["evidence"]=items, ["limitations"]=new JsonArray((limitations??[]).Select(x=>(JsonNode?)JsonValue.Create(x)).ToArray())
            }
        };
    }
    public static void Validate(JsonNode message, string caseId, string requestId)
    {
        Gate.Correlate(message,"TICKET_FINDING",caseId,requestId,"TicketChecker","CustomerSupport");
        if (message["schema_version"]?.GetValue<string>()!="1.1") throw new InvalidDataException("Ticket finding version mismatch");
        var p=message["payload"]!;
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
        foreach(var e in ev) if (!Regex.IsMatch(e!["source_ref"]!.GetValue<string>(),@"^SRC-\d{2}-(D|\d{2})$") ||
            e["text"]!.GetValue<string>().Length is <1 or >2000) throw new InvalidDataException("Invalid evidence bounds");
    }
}
