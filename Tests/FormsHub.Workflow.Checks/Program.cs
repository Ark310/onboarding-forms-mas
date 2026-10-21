using System.Text.Json.Nodes;
using FormsHub.Coordinator;
using System.Text.Json;
using PortalBrowserProbe.Contracts.V12;
using PortalBrowserProbe.Model;
using PortalBrowserProbe.Pipeline;
int failed=0;
void Check(string name, bool result) {Console.WriteLine((result?"PASS ":"FAIL ")+name);if(!result)failed++;}
Check("tracking phrase is included before query cap",PortalSearchPlan.Build("Can we track ID verification links sent to customers?").Contains("tracking"));
Check("ID links title phrase is included",PortalSearchPlan.Build("Can we track ID verification links?").Contains("id links"));
Check("image rejects arbitrary bytes",!UserImages.ValidPng(new byte[100]));
var pngHeader=new byte[24];new byte[]{137,80,78,71,13,10,26,10}.CopyTo(pngHeader,0);pngHeader[19]=10;pngHeader[23]=10;
Check("image accepts bounded PNG header",UserImages.ValidPng(pngHeader));
pngHeader[16]=127;
Check("image rejects excessive dimensions",!UserImages.ValidPng(pngHeader));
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

// Search regression: the old heuristic drops the distinctive feature and error context.
Check("ID verification query preserves the feature",PortalFallback.SearchPhrase("Wondering if there is a way to track ID verification links?").Contains("verification"));
Check("workflow query preserves the operation",PortalFallback.SearchPhrase("There was a problem processing your request on submitted forms moving to next workflow").Contains("workflow"));
var enhancement=await new PortalEvidenceBridge(safePii,new EnhancementStub()).ReviewAsync("Can ID verification links be tracked?",cid,rid,1,[new("SRC-01-01","COMMENT","Enhancement requested: track ID verification links. No development commitment recorded.")],[],CancellationToken.None);
Check("enhancement evidence reaches CS without a resolution",enhancement["payload"]!["status"]!.GetValue<string>()=="INTERNAL_FINDING_AVAILABLE");


Check("enhancement classification survives the CS boundary",enhancement["payload"]!["evidence"]![0]!["classification"]!.GetValue<string>()=="ENHANCEMENT_REQUESTED");
Check("query plan tries short fallback variants",PortalSearchPlan.Build("track ID verification links sent to customers").Contains("vouched")&&PortalSearchPlan.Build("track ID verification links sent to customers").All(x=>x.Split(' ').Length<=3));
Check("candidate ranking favors workflow context",PortalSearchPlan.Score("submitted forms workflow error","submitted forms workflow")>PortalSearchPlan.Score("submitted forms workflow error","unrelated email login"));
var many=Enumerable.Range(1,20).SelectMany(t=>Enumerable.Range(1,4).Select(i=>new EvidencePipeline.TextItem($"SRC-{t:00}-{i:00}","COMMENT","Resolved by applying form mapping. Tester confirmed export works."))).ToArray();
var large=await bridge.ReviewAsync("How was export resolved?",cid,rid,20,many,[],CancellationToken.None);
Check("eighty evidence items are reviewed in bounded batches",large["payload"]!["status"]!.GetValue<string>()=="INTERNAL_FINDING_AVAILABLE");
var visual=JsonNode.Parse("""{"schema_version":"1.2","message_type":"IMAGE_REVIEW_RESULT","case_id":"CASE-12345678","request_id":"image-test","sender":"PiiReview","sender_version":"0.6.1","recipient":"PortalAdapter","payload":{"source_ref":"SRC-01-I01","decision":"APPROVE","uncertainty":"LOW","observed_text":"There was a problem processing your request","residual_concerns":[]}}""")!;
Check("structured image error accepted for subsequent PII review",ScreenshotReview.Validate(visual.ToJsonString(),cid,"image-test","SRC-01-I01") is not null);
visual["payload"]!["uncertainty"]="HIGH";
Check("uncertain image transcription is withheld",ScreenshotReview.Validate(visual.ToJsonString(),cid,"image-test","SRC-01-I01") is null);
visual["payload"]!["uncertainty"]="LOW";
Check("image correlation mismatch is rejected",ScreenshotReview.Validate(visual.ToJsonString(),cid,"different","SRC-01-I01") is null);
Check("image read explicitly enabled only for known download GET",PortalBrowserProbe.Browser.RequestPolicy.Evaluate("GET","https://support-api.contoso.example/api/BugPosts/123/download",false,true).Verdict==PortalBrowserProbe.Browser.RequestPolicy.Verdict.Allow);
Check("image download POST remains blocked",PortalBrowserProbe.Browser.RequestPolicy.Evaluate("POST","https://support-api.contoso.example/api/BugPosts/123/download",false,true).Verdict==PortalBrowserProbe.Browser.RequestPolicy.Verdict.Block);
Check("foreign image origin remains blocked",PortalBrowserProbe.Browser.RequestPolicy.Evaluate("GET","https://other.example/api/BugPosts/123/download",false,true).Verdict==PortalBrowserProbe.Browser.RequestPolicy.Verdict.Block);

var thread=await new PortalEvidenceBridge(safePii,new ThreadChecker()).ReviewAsync("Error moving submitted forms to next workflow",cid,rid,1,[new("SRC-01-I01","IMAGE_OBSERVATION","There was a problem processing your request"),new("SRC-01-01","COMMENT","Development reports the workflow defect fixed. Deployment is not confirmed.")],[],CancellationToken.None);
Check("image and fix reply retain their same-ticket evidence",thread["payload"]!["evidence"]!.AsArray().Any(x=>x!["kind"]!.GetValue<string>()=="IMAGE_OBSERVATION")&&thread["payload"]!["evidence"]!.AsArray().Any(x=>x!["classification"]!.GetValue<string>()=="FIX_REPORTED"));
Check("reported fix is not promoted to confirmed resolution",!thread.ToJsonString().Contains("CONFIRMED_RESOLUTION"));
var extra=preview.DeepClone();extra["unexpected"]="x";
Rejects("unknown finding envelope fields rejected",()=>TicketFinding.Validate(extra,cid,rid));

var longParts=EvidenceChunker.Prepare("SRC-01-01","COMMENT",string.Concat(Enumerable.Repeat("The workflow investigation continues. ",100))+"Developer reports the defect fixed.",new List<string>());
Check("long comment retains final fix in bounded parts",longParts.Count>1&&longParts.All(x=>x.RawHtmlOrText.Length<=2000)&&longParts.Last().RawHtmlOrText.Contains("defect fixed"));
Check("chunk references satisfy review contract",longParts.All(x=>ContractValidatorV12.IsValidSourceRef(x.SourceRef)));
Check("SVG is not a permitted downloaded raster",!PortalBrowserProbe.Browser.RequestPolicy.IsRasterImage(System.Text.Encoding.UTF8.GetBytes("<svg onload='x'/>")));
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
 if(args.includes('--image')){const p=args[args.indexOf('--image')+1];if(!fs.existsSync(p)||fs.readFileSync(p)[0]!==137||!args.includes('--'))process.exit(24);}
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
 var imageOutcome=await runner.RunAsync("invented image input only","{}",ModelPolicyGate.ForSyntheticFixtures(),CancellationToken.None,new byte[]{137,80,78,71,13,10,26,10});
 Check("private image attachment reaches child and is cleaned",imageOutcome.Ok&&imageOutcome.CleanupWarning is null);

 var gateBlocked=await runner.RunAsync("invented input only","{}",ModelPolicyGate.ForLiveText(),CancellationToken.None);
 Check("legacy probe live gate remains disabled",!gateBlocked.Ok&&gateBlocked.ErrorCode=="policy-blocked");
}finally{Directory.Delete(temp,true);}
var suspected=await new PortalEvidenceBridge(safePii,new CauseStub()).ReviewAsync("Why did Vouched verification fail?",cid,rid,1,[new("SRC-01-01","COMMENT","The reported issue was attributed to Vouched. A fix has not been confirmed.")],[],CancellationToken.None);
Check("sanitized historical cause reaches CS",suspected["payload"]!["status"]!.GetValue<string>()=="INTERNAL_FINDING_AVAILABLE");
Check("historical cause is not upgraded to resolution",suspected["payload"]!["evidence"]![0]!["classification"]!.GetValue<string>()=="SUSPECTED_CAUSE");
Check("historical cause retains no-fix qualification",suspected["payload"]!["evidence"]![0]!["text"]!.GetValue<string>().Contains("not been confirmed"));
using(var pulseStream=new MemoryStream())using(var pulseStop=new CancellationTokenSource()) {
 var method=typeof(PortalProcess).GetMethod("PulseAsync",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static)!;
 var pulse=(Task)method.Invoke(null,[pulseStream,pulseStop.Token])!;
 await Task.Delay(10500);pulseStop.Cancel();try{await pulse;}catch(OperationCanceledException){}
 var frame=pulseStream.ToArray();var length=BitConverter.ToInt32(frame,0);
 var message=JsonNode.Parse(frame.AsSpan(4,length))!;
 Check("portal heartbeat emits a complete bounded frame",frame.Length==length+4 && message["type"]!.GetValue<string>()=="PROGRESS");
 Check("portal heartbeat stops before final response write",pulse.IsCompleted);
}
// Regression fixtures use invented identities and product wording, never customer records.
var submissionQueries=PortalSearchPlan.Build("Customers report something went wrong please contact system administrator on application submission.");
Check("submission query reaches inflected comment wording",submissionQueries.Any(q=>"customers are having issues submitting application getting error message".Contains(q)));
Check("submission ranking recognizes inflected title",PortalSearchPlan.Score("Cannot submit application", "Submission error")>PortalSearchPlan.Score("Cannot submit application", "Generic system error"));
Check("single-word fallback survives six-query budget",submissionQueries.Any(q=>!q.Contains(' ')));
Check("risk score rejects unrelated deployed internal-field history",!EvidenceRelevance.ContextCompatible("Risk Score calculation fails", "Internal fields work in staging. Deployed. No Services Available."));
Check("upload workaround retains matching context",EvidenceRelevance.ContextCompatible("File upload prevents submission", "Remove the uploaded files and upload them again, then verify whether the issue persists."));
var original="Hello Alex Example. Remove the uploaded files and upload them again, then verify whether the issue persists. This may help if the upload was corrupted. The fix is not confirmed.";
var redacted=SpanRedaction.Apply(original,[("Alex Example","[PERSON]")]);
Check("span redaction preserves conditional workaround",redacted.Contains("This may help if the upload was corrupted. The fix is not confirmed."));
Check("constructed redaction passes unchanged fidelity gate",OutputChecks.RedactionFidelity(original,redacted));
Check("repeated identity occurrences are all removed",SpanRedaction.Apply("Alex Example told Alex Example",[("Alex Example","[PERSON]")])=="[PERSON] told [PERSON]");
Rejects("invented redaction quote rejected",()=>SpanRedaction.Apply(original,[("Not in source","[PERSON]")]));
Rejects("overlapping redactions rejected",()=>SpanRedaction.Apply(original,[("Alex Example","[PERSON]"),("Example","[PERSON]")]));
Rejects("unapproved placeholder rejected",()=>SpanRedaction.Apply(original,[("Alex Example","[MADE_UP]")]));
var spanRequest=new Envelope<PiiReviewRequestPayload>("1.2","PII_REVIEW_REQUEST",cid,rid,"PortalEvidencePipeline","0.6.1","PiiReview",new([new("SRC-01-01","COMMENT",original)]));
var spanJson=new JsonObject{["schema_version"]="1.0",["message_type"]="PII_SPAN_RESULT",["case_id"]=cid,["request_id"]=rid,["sender"]="PiiReview",["sender_version"]="0.6.1",["recipient"]="PortalEvidencePipeline",["payload"]=new JsonObject{["items"]=new JsonArray(new JsonObject{["source_ref"]="SRC-01-01",["decision"]="APPROVE",["uncertainty"]="LOW",["residual_concerns"]=new JsonArray(),["redaction_categories"]=new JsonArray("PERSON_NAME"),["redactions"]=new JsonArray(new JsonObject{["quote"]="Alex Example",["placeholder"]="[PERSON]"})})}};
var canonical=SpanRedaction.ConvertResult(spanJson.ToJsonString(),spanRequest);
Check("span contract converts to standard review envelope",canonical is not null && JsonNode.Parse(canonical)!["payload"]!["items"]![0]!["sanitized_text"]!.GetValue<string>()==redacted);
spanJson["request_id"]="OTHER-REQUEST";
Check("span contract rejects wrong correlation",SpanRedaction.ConvertResult(spanJson.ToJsonString(),spanRequest) is null);
var concurrencyPii=new ConcurrencyPii(safePii);
await new PortalEvidenceBridge(concurrencyPii,new CheckerStub(false)).ReviewAsync("Export fails",cid,rid,9,Enumerable.Range(1,9).Select(i=>new EvidencePipeline.TextItem($"SRC-{i:00}-01","COMMENT","Resolved export issue; tester confirmed export works.")).ToArray(),[],CancellationToken.None);
Check("private review concurrency is bounded to two",concurrencyPii.Peak==2);
Console.WriteLine($"{failed} failed");return failed==0?0:1;

sealed class ReviewStub(bool block,bool duplicate):IPiiReviewModel
{
 public Task<(string? Json,string Error)> ReviewAsync(Envelope<PiiReviewRequestPayload> request,ModelPolicyGate.Status gate,CancellationToken ct) {
  var items=request.Payload.Items.Select(x=>new PiiReviewDecision(x.SourceRef,block?"BLOCK":"APPROVE",x.Text.Replace("Zelda Quillfeather","[PERSON]"),[],"LOW",[])).ToList();
  if(duplicate)items.Add(items.Last());
  return Task.FromResult<(string?,string)>((JsonSerializer.Serialize(new Envelope<PiiReviewResultPayload>("1.2","PII_REVIEW_RESULT",request.CaseId,request.RequestId,"PiiReview","test","PortalEvidencePipeline",new(items))),""));
 }
}
sealed class CheckerStub(bool fabricate):ITicketCheckModel
{
 public int Calls;public string LastInput="";
 public Task<(string? Json,string Error)> CheckAsync(Envelope<TicketCheckRequestPayload> request,ModelPolicyGate.Status gate,CancellationToken ct) {
  Calls++;LastInput=JsonSerializer.Serialize(request);
  var items=request.Payload.Items.Select(x=>new CheckClassification(x.SourceRef,x.Text.StartsWith("Resolved")?"CONFIRMED_RESOLUTION":"REPORTED_ISSUE",fabricate?"invented nonexistent quote":x.Text[..Math.Min(100,x.Text.Length)],"UNKNOWN")).ToArray();
  return Task.FromResult<(string?,string)>((JsonSerializer.Serialize(new Envelope<TicketCheckResultPayload>("1.2","TICKET_CHECK_RESULT",request.CaseId,request.RequestId,"TicketChecker","test","PortalEvidencePipeline",new(items,"Internal result","HIGH",false))),""));
 }
}

sealed class EnhancementStub:ITicketCheckModel {
 public Task<(string? Json,string Error)> CheckAsync(Envelope<TicketCheckRequestPayload> r,ModelPolicyGate.Status g,CancellationToken ct)=>Task.FromResult<(string?,string)>((JsonSerializer.Serialize(new Envelope<TicketCheckResultPayload>("1.2","TICKET_CHECK_RESULT",r.CaseId,r.RequestId,"TicketChecker","test","PortalEvidencePipeline",new(r.Payload.Items.Select(x=>new CheckClassification(x.SourceRef,"ENHANCEMENT_REQUESTED","Enhancement requested: track ID verification links.","UNKNOWN")).ToArray(),"Requested only","HIGH",false))),""));
}

sealed class ThreadChecker:ITicketCheckModel {
 public Task<(string? Json,string Error)> CheckAsync(Envelope<TicketCheckRequestPayload> r,ModelPolicyGate.Status g,CancellationToken ct)=>Task.FromResult<(string?,string)>((JsonSerializer.Serialize(new Envelope<TicketCheckResultPayload>("1.2","TICKET_CHECK_RESULT",r.CaseId,r.RequestId,"TicketChecker","test","PortalEvidencePipeline",new(r.Payload.Items.Select(x=>new CheckClassification(x.SourceRef,x.Kind=="IMAGE_OBSERVATION"?"REPORTED_ISSUE":"FIX_REPORTED",x.Text,"UNKNOWN")).ToArray(),"Historical report; deployment unconfirmed","HIGH",false))),""));
}

sealed class CauseStub:ITicketCheckModel {
 public Task<(string? Json,string Error)> CheckAsync(Envelope<TicketCheckRequestPayload> r,ModelPolicyGate.Status g,CancellationToken ct)=>Task.FromResult<(string?,string)>((JsonSerializer.Serialize(new Envelope<TicketCheckResultPayload>("1.2","TICKET_CHECK_RESULT",r.CaseId,r.RequestId,"TicketChecker","test","PortalEvidencePipeline",new(r.Payload.Items.Select(x=>new CheckClassification(x.SourceRef,"SUSPECTED_CAUSE",x.Text,"UNKNOWN")).ToArray(),"Historical cause only","HIGH",false))),""));
}

sealed class ConcurrencyPii(IPiiReviewModel inner):IPiiReviewModel {
 private int active;public int Peak;
 public async Task<(string? Json,string Error)> ReviewAsync(Envelope<PiiReviewRequestPayload> r,ModelPolicyGate.Status g,CancellationToken ct) {
  int now=Interlocked.Increment(ref active);lock(this)Peak=Math.Max(Peak,now);
  try {await Task.Delay(40,ct);return await inner.ReviewAsync(r,g,ct);}finally{Interlocked.Decrement(ref active);}
 }
}
