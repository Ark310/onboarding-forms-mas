using System.Text.Json.Nodes;
namespace FormsHub.Coordinator;
// These checks exercise the real gate. Fixtures are synthetic, never product evidence.
public static class ContractChecks
{
    public static int Run(string root)
    {
        int failed=0;
        void Check(string name, Action action) { try {action(); Console.WriteLine("PASS "+name);} catch(Exception ex) {failed++; Console.WriteLine("FAIL "+name+": "+ex.Message);} }
        void Reject(Action action) {try {action();} catch(InvalidDataException) {return;} throw new Exception("Expected rejection");}
        var schema=JsonNode.Parse(File.ReadAllText(Path.Combine(root,"Shared","Protocol","Agent_Message_Schema_v1.0.json")))!;
        var request=JsonNode.Parse(File.ReadAllText(Path.Combine(root,"Tests","KB_REQUEST.json")))!;
        Check("valid KB request accepted",()=> Gate.Schema(request,schema,"kb_request"));
        Check("extra field rejected",()=>{var n=request.DeepClone(); n["raw_transcript"]="unexpected"; Reject(()=>Gate.Schema(n,schema,"kb_request"));});
        Check("missing nested field rejected",()=>{var n=request.DeepClone();n["payload"]!.AsObject().Remove("normalized_question");Reject(()=>Gate.Schema(n,schema,"kb_request"));});
        Check("invalid fact provenance rejected",()=>{var n=request.DeepClone();n["payload"]!["context_facts"]=JsonNode.Parse("[{\"statement\":\"fixture\",\"basis\":\"GUESS\"}]");Reject(()=>Gate.Schema(n,schema,"kb_request"));});
        Check("wrong correlation rejected",()=>{var n=request.DeepClone();n["case_id"]="other";Reject(()=>Gate.Correlate(n,"KB_REQUEST", "TEST-CASE-001","TEST-CASE-001-KB-001","CustomerSupport","KnowledgeBase"));});
        Check("valid correlation accepted",()=>Gate.Correlate(request,"KB_REQUEST","TEST-CASE-001","TEST-CASE-001-KB-001","CustomerSupport","KnowledgeBase"));
        var response=JsonNode.Parse(File.ReadAllText(Path.Combine(root,"Tests","KB_RESPONSE.synthetic.json")))!;
        var outputSchema=JsonNode.Parse(File.ReadAllText(Path.Combine(root,"Agents","KnowledgeBase","output.schema.json")))!;
        Check("provider output schema accepts complete KB source including title",()=>Gate.Standalone(response,outputSchema));
        Check("valid live evidence state accepted",()=>{Gate.Schema(response,schema,"kb_response");Gate.Knowledge(response);});
        Check("unsupported answer rejected",()=>{var n=response.DeepClone();n["payload"]!["sources"]=new JsonArray();Reject(()=>Gate.Knowledge(n));});
        Check("source outside approved domain rejected",()=>{var n=response.DeepClone();n["payload"]!["sources"]![0]!["url"]="https://example.com/docs/test";Reject(()=>Gate.Knowledge(n));});
        Check("mock output rejected in live mode",()=>{var n=response.DeepClone();n["payload"]!["knowledge_mode"]="MOCK";Reject(()=>Gate.Knowledge(n));});
        Check("schema condition rejects failure with answer",()=>{var n=response.DeepClone();n["payload"]!["decision"]="RETRIEVAL_FAILURE";Reject(()=>Gate.Schema(n,schema,"kb_response"));});
        Check("schema rejects excessive clarification",()=>{var n=response.DeepClone();n["payload"]!["decision"]="CLARIFICATION_REQUIRED";n["payload"]!["clarification_questions"]=JsonNode.Parse("[\"a\",\"b\",\"c\",\"d\"]");Reject(()=>Gate.Schema(n,schema,"kb_response"));});
        string trace=File.ReadAllText(Path.Combine(root,"Tests","tool-events.synthetic.jsonl"));
        Check("source evidence matches successful tool result",()=>RetrievalTrace.VerifySources(response,trace));
        Check("unobserved source evidence is rejected",()=>Reject(()=>RetrievalTrace.VerifySources(response,"")));
        Check("no-call unavailable result is identified",()=>{var n=response.DeepClone();n["payload"]!["decision"]="RETRIEVAL_FAILURE";n["payload"]!["retrieval_status"]="UNAVAILABLE";if(!RetrievalTrace.UnverifiedUnavailable(n,"")) throw new Exception("Expected unverified access");});
        Console.WriteLine($"{failed} failed"); return failed;
    }
}
