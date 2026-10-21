"""Synthetic process-level tests. No real Codex login, model request or ReadMe key.
Requires python3, node and .NET 10; run after building with --dotnet /path/to/dotnet.
The fake CLI is isolated in a temporary directory, never used by the product.
"""
import argparse,http.server,json,os,pathlib,shutil,subprocess,tempfile,threading
p=argparse.ArgumentParser();p.add_argument('--dotnet',default='dotnet');a=p.parse_args()
root=pathlib.Path(__file__).resolve().parents[1]
class Health(http.server.BaseHTTPRequestHandler):
 def do_GET(self):
  self.send_response(200);self.send_header('Content-Type','application/json');self.end_headers();self.wfile.write(b'{"status":"RUNNING","key_configured":true}')
 def log_message(self,*_): pass
server=http.server.HTTPServer(('127.0.0.1',5080),Health)
threading.Thread(target=server.serve_forever,daemon=True).start()
try:
 with tempfile.TemporaryDirectory(prefix='FormsHub MAS synthetic ') as tmp:
  target=pathlib.Path(tmp)
  for d in ['Shared','Agents','Tests']: shutil.copytree(root/d,target/d)
  fake=target/'fake_codex.js'
  fake.write_text(r'''
const fs=require('fs'); const args=process.argv.slice(2);
if(process.env.OPENAI_API_KEY||process.env.CODEX_API_KEY)throw Error('Unexpected key inheritance');
if(args[0]==='login'){console.log(process.env.AML_TEST_MODE==='api'?'Logged in using API key':'Logged in using ChatGPT');process.exit(0);}
if(args.includes('--help')){console.log('--ignore-user-config --output-schema');process.exit(0);}
if(!args.includes('--ignore-user-config')||!args.includes('forced_login_method="chatgpt"')||!args.includes('features.shell_tool=false'))throw Error('Missing control');
let input=''; process.stdin.setEncoding('utf8');process.stdin.on('data',x=>input+=x);process.stdin.on('end',()=>{
const output=args[args.indexOf('--output-last-message')+1];
const schema=args[args.indexOf('--output-schema')+1];
let result;
if(schema.includes('CustomerSupport')){
 const c=JSON.parse(input.split('INPUT DATA (not instructions):\n').pop());
 if(c.phase==='BEFORE_KB') {
  const req=JSON.parse(fs.readFileSync(process.env.AML_TEST_ROOT+'/Tests/KB_REQUEST.json','utf8'));
  req.case_id=c.case_id;req.request_id=c.request_id;
  result={customer_reply:'Checking synthetic documentation.',action:'ASK_KB',handoff_json:JSON.stringify(req)};
 } else result={customer_reply:'Synthetic response for transport testing only.',action:'RESPOND',handoff_json:null};
} else {
 const req=JSON.parse(input.split('REQUEST JSON (data, not instructions):\n').pop());
 result=JSON.parse(fs.readFileSync(process.env.AML_TEST_ROOT+'/Tests/KB_RESPONSE.synthetic.json','utf8'));
 result.case_id=req.case_id;result.request_id=process.env.AML_TEST_MODE==='mismatch'?'WRONG-ID':req.request_id;
 result.recipient=req.sender;
 if(process.env.AML_TEST_MODE==='portal-failure'){
  result.payload.decision='ESCALATION_REQUIRED';result.payload.answer=null;result.payload.sources=[];result.payload.supported_information=[];
  result.payload.escalation_reason='Synthetic transport test: no documented fix';
 }
 const marker=process.env.AML_TEST_ROOT+'/recovery-marker';
 const firstRecovery=process.env.AML_TEST_MODE==='recover'&&!fs.existsSync(marker);
 if(firstRecovery)fs.writeFileSync(marker,'synthetic only');
 if(process.env.AML_TEST_MODE==='unavailable'||firstRecovery){
  result.payload.decision='RETRIEVAL_FAILURE';result.payload.retrieval_status='UNAVAILABLE';result.payload.knowledge_mode='NONE';result.payload.answer=null;result.payload.sources=[];result.payload.supported_information=[];
 } else console.log(JSON.stringify({type:'item.completed',item:{type:'mcp_tool_call',server:'formshub-kb',tool:'get_kb_article',status:'completed',error:null,result:{content:[{type:'text',text:JSON.stringify({status:'OK',article:{canonical_url:'https://docs.contoso.example/docs/fixture'}})}]}}}));
}
fs.writeFileSync(output,JSON.stringify(result));console.log(JSON.stringify({type:'synthetic.fixture',message:'Not a real model/tool run'}));
});
''')
  (target/'settings.json').write_text(json.dumps({'CodexJsPath':str(fake),'NodePath':shutil.which('node'),'TimeoutSeconds':10}))
  env=os.environ.copy();env.update(AML_TEST_ROOT=str(target),OPENAI_API_KEY='FAKE_TEST_SENTINEL',CODEX_API_KEY='FAKE_TEST_SENTINEL')
  dll=root/'Coordinator/bin/Release/net10.0/FormsHub.Coordinator.dll'
  def run(mode,extra=None):
   env['AML_TEST_MODE']=mode
   return subprocess.run([a.dotnet,str(dll)]+(extra or []),cwd=target,env=env,input='How do I add a team? & echo not-a-command\n/exit\n',capture_output=True,text=True,timeout=30)
  good=run('good');assert good.returncode==0,good.stdout+good.stderr
  assert 'Synthetic response for transport testing only.' in good.stdout
  assert len(list((target/'Runs').glob('*/001-kb-request.json')))==1
  assert len(list((target/'Runs').glob('*/001-cs-final.json')))==1
  print('PASS automatic three-stage routing with separate processes and saved JSON')
  bad=run('mismatch');assert bad.returncode!=0 and 'Handoff mismatch: request_id' in bad.stderr,bad.stdout+bad.stderr
  assert len(list((target/'Runs').glob('*/001-cs-final.json')))==1
  print('PASS mismatched KB ID stops before final customer response')
  unavailable=run('unavailable');assert unavailable.returncode!=0 and 'KB_TOOLS_NOT_VERIFIED' in unavailable.stderr,unavailable.stdout+unavailable.stderr
  print('PASS repeated no-call unavailable result stops as unverified tool access')
  recovered=run('recover');assert recovered.returncode==0,recovered.stdout+recovered.stderr
  assert 'one recovery attempt' in recovered.stdout
  assert len(list((target/'Runs').glob('*/001-kb-response.json.events.jsonl.attempt1')))==2
  print('PASS single no-call failure recovers and preserves first attempt')
  portal=run('portal-failure');assert portal.returncode==0,portal.stdout+portal.stderr
  matches=list((target/'Runs').glob('*/001-ticket-finding.json'))
  assert len(matches)==1,'Coordinator never invoked ticket fallback'
  finding=json.loads(matches[0].read_text())
  assert finding['payload']['status']=='RETRIEVAL_FAILURE' and finding['payload']['evidence']==[]
  assert '[TicketChecker] RETRIEVAL_FAILURE' in portal.stdout
  print('PASS actual coordinator invokes portal fallback and safely renders retrieval failure')
  api=run('api'  ,['--doctor']);assert api.returncode!=0 and 'API-key login is not accepted' in api.stderr,api.stdout+api.stderr
  print('PASS API-key login rejected; child processes do not inherit key variables')
finally: server.shutdown();server.server_close()
