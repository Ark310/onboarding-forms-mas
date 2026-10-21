using System.IO.Pipes;
using System.Text;
using System.Text.Json.Nodes;
namespace FormsHub.Coordinator;

/// <summary>Same-user local pipe, JSON only. Portal process owns browser and private models.</summary>
public sealed class PortalProcess : IAsyncDisposable
{
    private const string Pipe="FormsHubMAS-Portal-060";
    public async Task StartAsync(CancellationToken ct) {
        Console.WriteLine("Connecting to Portal Activity window; complete login there if prompted...");
        var r=await ExchangeAsync(new JsonObject{["version"]="0.6.0",["type"]="HEALTH"},ct);
        if(r["status"]?.GetValue<string>()!="READY")throw new InvalidOperationException("Portal worker is not ready.");
    }
    public async Task<JsonNode> LookupAsync(JsonNode kb,string caseId,string requestId,CancellationToken ct) {
        Console.WriteLine("  Checking historical support records...");
        var r=await ExchangeAsync(new JsonObject{["version"]="0.6.0",["type"]="LOOKUP",["case_id"]=caseId,["request_id"]=requestId,["question"]=kb["payload"]!["normalized_question"]!.DeepClone()},ct);
        TicketFinding.Validate(r,caseId,requestId);return r;
    }
    private static async Task<JsonNode> ExchangeAsync(JsonNode request,CancellationToken ct) {
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);timeout.CancelAfter(TimeSpan.FromMinutes(12));
        using var pipe=new NamedPipeClientStream(".",Pipe,PipeDirection.InOut,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
        await pipe.ConnectAsync(600000,timeout.Token);
        await WriteAsync(pipe,request,timeout.Token);
        while(true) {
            var message=await ReadAsync(pipe,timeout.Token);
            if(message["type"]?.GetValue<string>()!="PROGRESS")return message;
            Console.WriteLine("  [Portal] lookup active — "+message["elapsed_seconds"]+" seconds elapsed. Details in Portal Activity.");
        }
    }
    public static async Task<int> RunWorkerAsync(Settings settings,CancellationToken ct) {
        Console.Title="FormsHub v0.6.0 - Portal Activity";
        // Bind first: a second worker cannot open the same browser profile.
        var lockFolder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"FormsHubMAS");
        Directory.CreateDirectory(lockFolder);
        FileStream ownership;
        try {ownership=new FileStream(Path.Combine(lockFolder,"portal-060.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);}
        catch(IOException){Console.WriteLine("Portal worker already running. Reuse its existing Portal Activity window.");return 0;}
        using var ownerHandle=ownership;
        using var server=new NamedPipeServerStream(Pipe,PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous|PipeOptions.CurrentUserOnly);
        await using var portal=new PortalFallback(settings);await portal.StartAsync(ct);
        Console.WriteLine("Portal worker READY. Leave this window open. Ctrl+C stops it.");
        while(!ct.IsCancellationRequested) {
            await server.WaitForConnectionAsync(ct);
            try {
                var r=await ReadAsync(server,ct);JsonNode response;
                if(r["version"]?.GetValue<string>()!="0.6.0")throw new InvalidDataException();
                if(r["type"]?.GetValue<string>()=="HEALTH"&&r.AsObject().Count==2)response=new JsonObject{["status"]="READY"};
                else {
                    if(r["type"]?.GetValue<string>()!="LOOKUP"||r.AsObject().Count!=5)throw new InvalidDataException();
                    var cid=r["case_id"]!.GetValue<string>();var rid=r["request_id"]!.GetValue<string>();var q=r["question"]!.GetValue<string>();
                    if(!System.Text.RegularExpressions.Regex.IsMatch(cid,@"^[A-Za-z0-9-]{8,64}$")||!System.Text.RegularExpressions.Regex.IsMatch(rid,@"^[A-Za-z0-9-]{8,64}$")||q.Length is <1 or >4000)throw new InvalidDataException();
                    var kb=new JsonObject{["payload"]=new JsonObject{["normalized_question"]=q}};
                    using var budget=CancellationTokenSource.CreateLinkedTokenSource(ct);budget.CancelAfter(TimeSpan.FromMinutes(10));
                    using var pulseStop=CancellationTokenSource.CreateLinkedTokenSource(ct);
                    var pulse=PulseAsync(server,pulseStop.Token);
                    try {response=await portal.LookupAsync(kb,cid,rid,budget.Token);}
                    catch(OperationCanceledException) when(!ct.IsCancellationRequested) {
                        response=TicketFinding.Create(cid,rid,"RETRIEVAL_FAILURE",limitations:["Portal lookup reached its ten-minute budget. No negative match conclusion is supported."]);
                    }
                    catch {response=TicketFinding.Create(cid,rid,"RETRIEVAL_FAILURE",limitations:["Portal lookup failed. No negative match conclusion is supported."]);}
                    finally {pulseStop.Cancel();try{await pulse;}catch(OperationCanceledException){}}


                }
                await WriteAsync(server,response,ct);
            }catch(OperationCanceledException){throw;}
             catch{Console.WriteLine("Portal request failed; no unreviewed content released.");}
            finally{if(server.IsConnected)server.Disconnect();}
        }
        return 0;
    }
    // One writer at a time: the pulse task is stopped and awaited before the final response.
    private static async Task PulseAsync(Stream stream,CancellationToken ct) {
        int seconds=0;
        while(!ct.IsCancellationRequested) {
            await Task.Delay(TimeSpan.FromSeconds(10),ct);seconds+=10;
            await WriteAsync(stream,new JsonObject{["type"]="PROGRESS",["elapsed_seconds"]=seconds},CancellationToken.None);
        }
    }
    private static async Task WriteAsync(Stream s,JsonNode node,CancellationToken ct) {
        var bytes=Encoding.UTF8.GetBytes(node.ToJsonString());if(bytes.Length>100000)throw new InvalidDataException();
        await s.WriteAsync(BitConverter.GetBytes(bytes.Length),ct);await s.WriteAsync(bytes,ct);await s.FlushAsync(ct);
    }
    private static async Task<JsonNode> ReadAsync(Stream s,CancellationToken ct) {
        var size=new byte[4];await s.ReadExactlyAsync(size,ct);int n=BitConverter.ToInt32(size);if(n is <2 or >100000)throw new InvalidDataException();
        var bytes=new byte[n];await s.ReadExactlyAsync(bytes,ct);return JsonNode.Parse(bytes)??throw new InvalidDataException();
    }
    public ValueTask DisposeAsync()=>ValueTask.CompletedTask;
}
