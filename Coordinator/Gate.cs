using System.Globalization;
using System.Text.Json.Nodes;
namespace FormsHub.Coordinator;

/// <summary>Validates the bundled protocol's supported schema vocabulary and handoff IDs.
/// This is deliberately a small validator for these fixed schemas, not a general JSON Schema library.</summary>
public static class Gate
{
    public static void Schema(JsonNode n,JsonNode root,string definition) => Validate(n,root["$defs"]![definition]!,root,"$");
    public static void Standalone(JsonNode n,JsonNode schema)=>Validate(n,schema,schema,"$");
    static void Validate(JsonNode? n,JsonNode s,JsonNode root,string path)
    {
        if(s["$ref"] is JsonValue reference) {var r=reference.GetValue<string>(); if(!r.StartsWith("#/$defs/")) Fail(path,"Unsupported reference"); Validate(n,root["$defs"]![r[8..]]!,root,path);return;}
        if(s["allOf"] is JsonArray all) foreach(var part in all) Validate(n,part!,root,path);
        if(s["not"] is JsonNode forbidden) {bool matches=true;try{Validate(n,forbidden,root,path);}catch(InvalidDataException){matches=false;}if(matches) Fail(path,"Forbidden value");}
        if(s["if"] is JsonNode condition) {bool matches=true;try{Validate(n,condition,root,path);}catch(InvalidDataException){matches=false;}var branch=s[matches?"then":"else"];if(branch is not null) Validate(n,branch,root,path);}
        foreach(var keyword in new[]{"oneOf","anyOf"}) if(s[keyword] is JsonArray branches) {
            int matches=0; foreach(var b in branches) {try{Validate(n,b!,root,path);matches++;}catch(InvalidDataException){}}
            if(matches==0 || keyword=="oneOf" && matches!=1) Fail(path,"Schema branch mismatch");
        }
        if(s.AsObject().TryGetPropertyValue("const",out var c) && !JsonNode.DeepEquals(n,c)) Fail(path,"Unexpected constant");
        if(s["enum"] is JsonArray choices && !choices.Any(x=>JsonNode.DeepEquals(x,n))) Fail(path,"Invalid enum");
        if(s["type"] is JsonNode t) {
            var types=t is JsonArray a ? a.Select(x=>x!.GetValue<string>()).ToArray() : new[]{t.GetValue<string>()};
            bool Match(string type)=>type switch {"null"=>n is null,"object"=>n is JsonObject,"array"=>n is JsonArray,"string"=>n is JsonValue v && v.TryGetValue<string>(out _),"boolean"=>n is JsonValue v && v.TryGetValue<bool>(out _),_=>throw new InvalidDataException("Unsupported schema type")};
            if(!types.Any(Match)) Fail(path,"Wrong value type");
        }
        if(n is JsonObject obj) {
            if(s["required"] is JsonArray required) foreach(var r in required) if(!obj.ContainsKey(r!.GetValue<string>())) Fail(path,"Missing "+r);
            var props=s["properties"] as JsonObject;
            foreach(var p in obj) {
                if(props is not null && props.TryGetPropertyValue(p.Key,out var child)) Validate(p.Value,child!,root,path+"."+p.Key);
                else if(s["additionalProperties"]?.ToJsonString()=="false") Fail(path,"Unexpected field "+p.Key);
            }
        }
        if(n is JsonArray arr) {
            if(s["minItems"] is JsonNode lower && arr.Count<lower.GetValue<int>()) Fail(path,"Too few items");
            if(s["maxItems"] is JsonNode max && arr.Count>max.GetValue<int>()) Fail(path,"Too many items");
            if(s["items"] is JsonNode item) for(int i=0;i<arr.Count;i++) Validate(arr[i],item,root,path+"["+i+"]");
        }
        if(n is JsonValue value && value.TryGetValue<string>(out var str)) {
            if(s["minLength"] is JsonNode min && str.EnumerateRunes().Count()<min.GetValue<int>()) Fail(path,"Text too short");
            if(s["format"]?.GetValue<string>()=="uri" && !Uri.TryCreate(str,UriKind.Absolute,out _)) Fail(path,"Invalid URI");
            if(s["format"]?.GetValue<string>()=="date-time" && !DateTimeOffset.TryParse(str,CultureInfo.InvariantCulture,DateTimeStyles.RoundtripKind,out _)) Fail(path,"Invalid timestamp");
        }
    }
    static void Fail(string path,string reason)=>throw new InvalidDataException(path+": "+reason);
    public static void Correlate(JsonNode n,string type,string caseId,string requestId,string sender,string recipient)
    {
        foreach(var pair in new[]{("message_type",type),("case_id",caseId),("request_id",requestId),("sender",sender),("recipient",recipient)})
            if(n[pair.Item1]?.GetValue<string>()!=pair.Item2) Fail("$", "Handoff mismatch: "+pair.Item1);
    }
    // Extra business rules go beyond the shape schema: do not display unsupported/mocked answers.
    public static void Knowledge(JsonNode n)
    {
        var p=n["payload"]!; string d=p["decision"]!.GetValue<string>();
        if(d=="ANSWER_SUPPORTED") {
            if(p["retrieval_status"]!.GetValue<string>()!="OK" || p["knowledge_mode"]!.GetValue<string>()!="LIVE" || string.IsNullOrWhiteSpace(p["answer"]?.GetValue<string>()) || p["sources"]!.AsArray().Count==0) Fail("$","Unsupported answer evidence state");
        }
        if(p["knowledge_mode"]!.GetValue<string>()=="MOCK") Fail("$","MOCK output is not allowed in live runs");
        if(d is "RETRIEVAL_FAILURE" or "INVALID_REQUEST") {
            if(p["answer"] is not null || p["sources"]!.AsArray().Count!=0 || p["supported_information"]!.AsArray().Count!=0 || p["knowledge_mode"]!.GetValue<string>()!="NONE") Fail("$","Failure response contains product evidence");
        }
        if(d=="RETRIEVAL_FAILURE" && p["retrieval_status"]!.GetValue<string>() is not ("ERROR" or "UNAVAILABLE")) Fail("$","Failure retrieval status mismatch");
        if(d=="CLARIFICATION_REQUIRED" && p["clarification_questions"]!.AsArray().Count is <1 or >3) Fail("$","Clarification must contain 1-3 questions");
        if(d=="ESCALATION_REQUIRED" && string.IsNullOrWhiteSpace(p["escalation_reason"]?.GetValue<string>())) Fail("$","Missing escalation reason");
        foreach(var source in p["sources"]!.AsArray()) {
            if(!Uri.TryCreate(source!["url"]!.GetValue<string>(),UriKind.Absolute,out var u) || u.Scheme!="https" || u.Host!="docs.contoso.example" || !u.AbsolutePath.StartsWith("/docs/")) Fail("$","Source outside approved documentation");
        }
    }
}
