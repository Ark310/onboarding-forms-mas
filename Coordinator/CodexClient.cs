using System.Diagnostics;
using System.Text;
using System.Text.Json.Nodes;
namespace FormsHub.Coordinator;

public sealed record Settings(string Model="gpt-5.6-sol", string CodexJsPath="", string NodePath="node.exe", int TimeoutSeconds=180, int PortalMaxTickets=30, int PortalMaxQueries=6, int PortalPagesPerQuery=3, int PortalMaxImages=12);

/// <summary>Calls the official npm-installed Codex CLI via Node, without cmd.exe command interpolation.
/// Customer text goes to stdin, never into a command line. No OpenAI SDK/API key is used.</summary>
public sealed class CodexClient(string root, Settings settings)
{
    string JsPath => string.IsNullOrWhiteSpace(settings.CodexJsPath)
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),"npm","node_modules","@openai","codex","bin","codex.js")
        : Path.GetFullPath(settings.CodexJsPath);
    public async Task Doctor()
    {
        if(!File.Exists(JsPath)) throw new InvalidOperationException("Codex npm entry point not found. Set CodexJsPath in settings.json using your npm global root. Expected: "+JsPath);
        var login=await Execute(new[]{"login","status"},null,30);
        if(login.Exit!=0 || !(login.Out+login.Err).Contains("Logged in using ChatGPT",StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Sign in with ChatGPT using codex.cmd login before using this runner. API-key login is not accepted.");
        var help=await Execute(new[]{"exec","--help"},null,30);
        if(help.Exit!=0 || !help.Out.Contains("--ignore-user-config") || !help.Out.Contains("--output-schema")) throw new InvalidOperationException("This Codex version lacks required exec options. Inspect codex.cmd exec --help; do not bypass protections.");
        Console.WriteLine("Codex ChatGPT login and required exec options: OK");
    }
    public async Task<JsonNode> Run(string name,string prompt,string schema,string output,bool kb,bool allowRecovery=true)
    {
        Console.WriteLine($"  [{name}] working...");
        var args=new List<string>{"--ask-for-approval","never","exec","--ignore-user-config","--skip-git-repo-check","--sandbox","read-only","--ephemeral","--json","--model",settings.Model};
        void Config(string value) {args.Add("-c");args.Add(value);}
        Config("forced_login_method=\"chatgpt\"");
        Config("model_reasoning_effort=\"medium\"");
        Config("features.shell_tool=false");
        Config("features.apps=false");
        Config("web_search=\"disabled\"");
        if(kb) {
            Config("mcp_servers.formshub-kb.url=\"http://127.0.0.1:5080/mcp\"");
            Config("mcp_servers.formshub-kb.enabled_tools=[\"search_kb\",\"get_kb_article\"]");
        }
        args.AddRange(new[]{"--output-schema",schema,"--output-last-message",output,"-"});
        string work=Path.Combine(Path.GetDirectoryName(output)!,"work-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        var result=await Execute(args,prompt,settings.TimeoutSeconds,work);
        await File.WriteAllTextAsync(output+".events.jsonl",result.Out,Encoding.UTF8);
        await File.WriteAllTextAsync(output+".diagnostic.txt",result.Err,Encoding.UTF8);
        if(result.Exit!=0) throw new InvalidOperationException($"{name} stopped (exit {result.Exit}). See the local diagnostic file: {output}.diagnostic.txt. No downstream handoff was made.");
        if(!File.Exists(output) || new FileInfo(output).Length>200_000) throw new InvalidDataException("Missing or oversized agent response");
        var response=JsonNode.Parse(await File.ReadAllTextAsync(output)) ?? throw new InvalidDataException("Empty JSON response");
        if(kb && RetrievalTrace.UnverifiedUnavailable(response,result.Out)) {
            if(!allowRecovery) throw new InvalidOperationException("KB_TOOLS_NOT_VERIFIED: two KB attempts reported unavailable tools without any recorded KB call. This does not prove a ReadMe outage. See "+output+".events.jsonl and its .attempt1 files.");
            Console.WriteLine("  [KnowledgeBase] tool access was not verified; one recovery attempt...");
            // Preserve the first attempt before the retry writes the normal result paths.
            foreach(var suffix in new[]{"",".events.jsonl",".diagnostic.txt"}) if(File.Exists(output+suffix)) File.Move(output+suffix,output+suffix+".attempt1",overwrite:true);
            return await Run(name,"\nRUNTIME RECOVERY INSTRUCTION: The preceding attempt returned UNAVAILABLE without making any recorded KB tool call. The configured server is formshub-kb with search_kb(question) and get_kb_article(article_id). Use its tools if callable; if tools require discovery, use only the available discovery mechanism to locate formshub-kb. Do not infer availability or an outage from the presence of instructions. Do not use Firecrawl, other services, shell, or memory. Attempt the relevant KB search before answering this valid product request when the tool is available. If it truly cannot be discovered/called, return a truthful retrieval failure; do not fabricate tool calls or evidence. This is the only recovery attempt.\n"+prompt,schema,output,kb,false);
        }
        if(kb) RetrievalTrace.VerifySources(response,result.Out);
        return response;
    }
    async Task<(int Exit,string Out,string Err)> Execute(IEnumerable<string> args,string? input,int seconds,string? workingDirectory=null)
    {
        var start=new ProcessStartInfo(settings.NodePath) {WorkingDirectory=workingDirectory??root,UseShellExecute=false,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,CreateNoWindow=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8};
        start.ArgumentList.Add(JsPath);
        foreach(var a in args) start.ArgumentList.Add(a);
        // Remove key-based credentials from the child only; preserve the user's saved Codex authentication.
        foreach(var key in new[]{"OPENAI_API_KEY","CODEX_API_KEY","OPENAI_BASE_URL","CONTROL_PLANE_API_KEY","ReadMe__ApiKey"}) start.Environment.Remove(key);
        using var process=Process.Start(start) ?? throw new InvalidOperationException("Could not start Codex");
        var stdout=process.StandardOutput.ReadToEndAsync();var stderr=process.StandardError.ReadToEndAsync();
        using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
        try {
            if(input is not null) await process.StandardInput.WriteAsync(input.AsMemory(),timeout.Token);
            process.StandardInput.Close();
            await process.WaitForExitAsync(timeout.Token);
        } catch {try{process.Kill(entireProcessTree:true);}catch{} throw;}
        return(process.ExitCode,await stdout,await stderr);
    }
}
