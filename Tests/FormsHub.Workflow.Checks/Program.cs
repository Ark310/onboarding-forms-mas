using System.Text.Json.Nodes;
using FormsHub.Coordinator;
using System.Text.Json;
using PortalBrowserProbe.Contracts.V11;
using PortalBrowserProbe.Model;
using PortalBrowserProbe.Pipeline;
int failed=0;
void Check(string name, bool result) {Console.WriteLine((result?"PASS ":"FAIL ")+name);if(!result)failed++;}
JsonNode Kb(string decision)=>new JsonObject{{"payload",new JsonObject{{"decision",decision}}}};
Check("KB unsupported answer routes to ticket lookup",PortalRouting.ShouldLookup(Kb("ESCALATION_REQUIRED"),true));
Check("KB retrieval failure can still consult tickets",PortalRouting.ShouldLookup(Kb("RETRIEVAL_FAILURE"),true));
Check("supported KB answer avoids ticket lookup",!PortalRouting.ShouldLookup(Kb("ANSWER_SUPPORTED"),true));
Check("clarification avoids unnecessary portal query",!PortalRouting.ShouldLookup(Kb("CLARIFICATION_REQUIRED"),true));
Check("invalid KB handoff never opens portal",!PortalRouting.ShouldLookup(Kb("INVALID_REQUEST"),true));
Check("disabled portal preserves existing KB flow",!PortalRouting.ShouldLookup(Kb("ESCALATION_REQUIRED"),false));

void Rejects(string name, Action action) {try{action();Check(name,false);}catch(InvalidDataException){Check(name,true);}}
const string cid="CASE-12345678",rid="REQ-12345678";
var live=TicketFinding.Create(cid,rid,"NOT_SHAREABLE");
TicketFinding.Validate(live,cid,rid);Check("live status-only result accepted",true);
var leak=TicketFinding.Create(cid,rid,"PRIVACY_BLOCKED",[("SRC-01-01","private ticket text")]);
Rejects("blocked text cannot reach CS",()=>TicketFinding.Validate(leak,cid,rid));
var preview=TicketFinding.Create(cid,rid,"INTERNAL_FINDING_AVAILABLE",[("SRC-01-01","Reviewed historical resolution")]);
TicketFinding.Validate(preview,cid,rid);Check("internal reviewed evidence accepted",true);
var publicClaim=preview.DeepClone();publicClaim["payload"]!["audience"]="PUBLIC";
Rejects("internal evidence cannot be relabelled public",()=>TicketFinding.Validate(publicClaim,cid,rid));
Rejects("stale ticket result rejected",()=>TicketFinding.Validate(preview,cid,"REQ-87654321"));
var claim=TicketFinding.Create(cid,rid,"NOT_SHAREABLE");claim["payload"]!["customer_releasable"]=true;
Rejects("model cannot declare live data customer shareable",()=>TicketFinding.Validate(claim,cid,rid));

// Exercise the real filtering/contract/bridge code. Only the external model dependency is a stand-in.
var resolution=new EvidencePipeline.TextItem("SRC-01-01","COMMENT","Resolved by applying form mapping. Tester confirmed export works. Reporter Zelda Quillfeather.");
var safePii=new ReviewStub(false,false);
var checker=new CheckerStub(false);
var bridge=new PortalEvidenceBridge(safePii,checker);
var result=await bridge.ReviewAsync("How was export resolved?",cid,rid,1,[resolution],[],CancellationToken.None);
Check("reviewed resolution reaches internal CS contract",result["payload"]!["status"]!.GetValue<string>()=="INTERNAL_FINDING_AVAILABLE");
Check("PII removed before internal CS handoff",!result.ToJsonString().Contains("Zelda")&&!result.ToJsonString().Contains("Quillfeather"));
Check("checker receives only reviewed source text",!checker.LastInput.Contains("Zelda"));
Check("private preview never becomes public",result["payload"]!["customer_releasable"]!.GetValue<bool>()==false);
var blockedChecker=new CheckerStub(false);
var blocked=await new PortalEvidenceBridge(new ReviewStub(true,false),blockedChecker).ReviewAsync("How was export resolved?",cid,rid,1,[resolution],[],CancellationToken.None);
Check("privacy rejection withholds ticket text",blocked["payload"]!["evidence"]!.AsArray().Count==0&&blockedChecker.Calls==0);
var fabricated=await new PortalEvidenceBridge(safePii,new CheckerStub(true)).ReviewAsync("How was export resolved?",cid,rid,1,[resolution],[],CancellationToken.None);
Check("fabricated checker quote never reaches CS",fabricated["payload"]!["evidence"]!.AsArray().Count==0);
var unresolved=await bridge.ReviewAsync("How was export resolved?",cid,rid,1,[new("SRC-01-01","COMMENT","Reported export error. Investigation pending. No resolution recorded.")],[],CancellationToken.None);
Check("unresolved report does not become a solution",unresolved["payload"]!["status"]!.GetValue<string>()=="RELATED_NO_CONFIRMED_RESOLUTION");
var noMatch=await bridge.ReviewAsync("How was export resolved?",cid,rid,0,[],[],CancellationToken.None);
Check("empty completed search reports bounded no match",noMatch["payload"]!["status"]!.GetValue<string>()=="NO_RELEVANT_MATCH");
var duplicate=await new PortalEvidenceBridge(new ReviewStub(false,true),checker).ReviewAsync("How was export resolved?",cid,rid,1,[resolution],[],CancellationToken.None);
Check("duplicate PII source cannot silently approve",duplicate["payload"]!["evidence"]!.AsArray().Count==0);
var tooMany=await bridge.ReviewAsync("How was export resolved?",cid,rid,5,Enumerable.Repeat(resolution,60).ToArray(),[],CancellationToken.None);
Check("over-budget evidence does not reach models",tooMany["payload"]!["status"]!.GetValue<string>()=="RETRIEVAL_FAILURE");
Check("literal search phrase is bounded",PortalFallback.SearchPhrase("How do I fix form export mapping permissions?").Split(' ').Length<=2);

// Regression: supported KB content must survive final CS summarisation and retain one source list.
var kbPresentation=JsonNode.Parse("""
{"payload":{"decision":"ANSWER_SUPPORTED","answer":"## Add a team\n\n1. Open **Manage Teams**.\n2. Enter the optional description.\n3. Set permissions, then **Save**.\n\nSource: https://docs.contoso.example/docs/teams","limitations":["Granular permission options are not documented."],"sources":[{"title":"Manage Teams","url":"https://docs.contoso.example/docs/teams"},{"title":"Manage Teams","url":"https://docs.contoso.example/docs/teams"}]}}
""")!;
var presentationType=typeof(PortalRouting).Assembly.GetType("FormsHub.Coordinator.AnswerPresentation");
var render=presentationType?.GetMethod("ForConsole");
var rendered=render?.Invoke(null,new object?[]{"Shortened response.",kbPresentation}) as string ?? "";
Check("KB full steps survive shortened CS reply",rendered.Contains("optional description")&&rendered.Contains("3. Set permissions"));
Check("KB limitations survive presentation",rendered.Contains("Granular permission options"));
Check("KB source URL rendered once",rendered.Split("https://docs.contoso.example/docs/teams").Length-1==1);
Check("console formatting removes Markdown emphasis",rendered.Contains("Manage Teams")&&!rendered.Contains("**")&&!rendered.Contains("##"));
Check("verified auth profile read dependency allowed",PortalBrowserProbe.Browser.RequestPolicy.Evaluate("GET","https://support-api.contoso.example/api/auth/profile",false).Verdict==PortalBrowserProbe.Browser.RequestPolicy.Verdict.Allow);
Check("auth profile mutation remains blocked",PortalBrowserProbe.Browser.RequestPolicy.Evaluate("PUT","https://support-api.contoso.example/api/auth/profile",false).Verdict==PortalBrowserProbe.Browser.RequestPolicy.Verdict.Block);

// Run the real private subprocess wrapper against a tiny stand-in CLI (no OpenAI call).
var temp=Path.Combine(Path.GetTempPath(),"AML-private-runner-check-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(temp);
try {
 var js=Path.Combine(temp,"fake.js");
 await File.WriteAllTextAsync(js,"""
 const fs=require('fs');const args=process.argv.slice(2);
 if(process.env.OPENAI_API_KEY||process.env.CODEX_API_KEY)process.exit(22);
 if(args[0]==='login'){console.log('Logged in using ChatGPT');process.exit(0);}
 let text='';process.stdin.on('data',x=>text+=x);process.stdin.on('end',()=>{
 if(!args.includes('forced_login_method="chatgpt"')||!args.includes('--ephemeral'))process.exit(23);
 fs.writeFileSync(args[args.indexOf('--output-last-message')+1],JSON.stringify({ack:'OK'}));
 });
 """);
 var opts=PrivateCodexRunner.DefaultOptions() with {NodePath=OperatingSystem.IsWindows()?"node.exe":"node",CodexJsPath=js,CodexHome=Path.Combine(temp,"private-home"),TimeoutSeconds=10};
 var runner=new PrivateCodexRunner(opts);
 var login=await runner.DoctorAsync(CancellationToken.None);Check("private runner authenticates against selected home",login.LoggedIn);
 var outcome=await runner.RunAsync("invented input only","{}",ModelPolicyGate.ForSyntheticFixtures(),CancellationToken.None);
 Check("private subprocess round-trip returns checked exit/output",outcome.Ok&&outcome.LastMessageJson=="{\"ack\":\"OK\"}");
 Check("private subprocess cleanup result is reported",outcome.CleanupWarning is null);
 var gateBlocked=await runner.RunAsync("invented input only","{}",ModelPolicyGate.ForLiveText(),CancellationToken.None);
 Check("legacy probe live gate remains disabled",!gateBlocked.Ok&&gateBlocked.ErrorCode=="policy-blocked");
}finally{Directory.Delete(temp,true);}
Console.WriteLine($"{failed} failed");return failed==0?0:1;

sealed class ReviewStub(bool block,bool duplicate):IPiiReviewModel
{
 public Task<(string? Json,string Error)> ReviewAsync(Envelope<PiiReviewRequestPayload> request,ModelPolicyGate.Status gate,CancellationToken ct) {
  var items=request.Payload.Items.Select(x=>new PiiReviewDecision(x.SourceRef,block?"BLOCK":"APPROVE",x.Text.Replace("Zelda Quillfeather","[PERSON]"),[],"LOW",[])).ToList();
  if(duplicate)items.Add(items.Last());
  return Task.FromResult<(string?,string)>((JsonSerializer.Serialize(new Envelope<PiiReviewResultPayload>("1.1","PII_REVIEW_RESULT",request.CaseId,request.RequestId,"PiiReview","test","PortalEvidencePipeline",new(items))),""));
 }
}
sealed class CheckerStub(bool fabricate):ITicketCheckModel
{
 public int Calls;public string LastInput="";
 public Task<(string? Json,string Error)> CheckAsync(Envelope<TicketCheckRequestPayload> request,ModelPolicyGate.Status gate,CancellationToken ct) {
  Calls++;LastInput=JsonSerializer.Serialize(request);
  var items=request.Payload.Items.Select(x=>new CheckClassification(x.SourceRef,x.Text.StartsWith("Resolved")?"CONFIRMED_RESOLUTION":"REPORTED_ISSUE",fabricate?"invented nonexistent quote":x.Text[..Math.Min(100,x.Text.Length)],"UNKNOWN")).ToArray();
  return Task.FromResult<(string?,string)>((JsonSerializer.Serialize(new Envelope<TicketCheckResultPayload>("1.1","TICKET_CHECK_RESULT",request.CaseId,request.RequestId,"TicketChecker","test","PortalEvidencePipeline",new(items,"Internal result","HIGH",false))),""));
 }
}
