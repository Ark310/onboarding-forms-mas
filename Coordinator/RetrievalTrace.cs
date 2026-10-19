using System.Text.Json.Nodes;
namespace FormsHub.Coordinator;

/// <summary>Checks observed CLI tool events, not the model's claim that retrieval happened.</summary>
public static class RetrievalTrace
{
    public static IReadOnlyList<JsonNode> Calls(string events)
    {
        var calls=new List<JsonNode>();
        foreach(var line in events.Split('\n',StringSplitOptions.RemoveEmptyEntries)) {
            JsonNode? e;try{e=JsonNode.Parse(line.TrimStart('\uFEFF'));}catch{continue;}
            if(e?["type"]?.GetValue<string>()=="item.completed" && e["item"]?["type"]?.GetValue<string>()=="mcp_tool_call" && e["item"]?["server"]?.GetValue<string>()=="formshub-kb") calls.Add(e["item"]!);
        }
        return calls;
    }
    public static bool UnverifiedUnavailable(JsonNode response,string events) =>
        response["payload"]?["decision"]?.GetValue<string>()=="RETRIEVAL_FAILURE" &&
        response["payload"]?["retrieval_status"]?.GetValue<string>()=="UNAVAILABLE" && Calls(events).Count==0;

    public static void VerifySources(JsonNode response,string events)
    {
        var sources=response["payload"]?["sources"] as JsonArray;
        if(sources is null || sources.Count==0) return;
        var verified=new HashSet<string>(StringComparer.Ordinal);
        foreach(var call in Calls(events)) {
            if(call["tool"]?.GetValue<string>()!="get_kb_article" || call["error"] is not null) continue;
            if(call["result"]?["content"] is not JsonArray content) continue;
            foreach(var block in content) {
                if(block?["type"]?.GetValue<string>()!="text") continue;
                JsonNode? result;try{result=JsonNode.Parse(block["text"]!.GetValue<string>());}catch{continue;}
                if(result?["status"]?.GetValue<string>()=="OK" && result["article"]?["canonical_url"] is JsonNode url) verified.Add(url.GetValue<string>());
            }
        }
        foreach(var source in sources) if(!verified.Contains(source!["url"]!.GetValue<string>()))
            throw new InvalidDataException("KB_EVIDENCE_NOT_VERIFIED: source URL has no successful get_kb_article result in this run. No supported answer was forwarded.");
    }
}
