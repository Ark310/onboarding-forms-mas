using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using System.Security.Cryptography;
namespace FormsHub.Coordinator;

/// <summary>One local operator/session. No portal credentials or raw screenshots are persisted by this UI.</summary>
public static class LocalWeb {
    public const string Origin="http://127.0.0.1:5085";
    public static async Task<int> RunAsync(string[] args) {
        var original=Console.Out;
        var builder=WebApplication.CreateBuilder();builder.Logging.ClearProviders();
        builder.WebHost.UseUrls(Origin);builder.WebHost.ConfigureKestrel(o=>o.Limits.MaxRequestBodySize=13_000_000);
        var app=builder.Build();var token=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var input=Channel.CreateUnbounded<string>();var capture=new CaptureWriter();bool running=false;
        var startLock=new object();
        void Start() {lock(startLock){if(running)return;running=true;capture.Reset();
            Console.SetIn(new CommandReader(input.Reader));Console.SetOut(capture);Console.SetError(capture);
            _=Task.Run(async()=>{try{await SupportApplication.RunAsync(args.Where(x=>x!="--web").ToArray());}finally{running=false;capture.WriteLine("Chat stopped. Click Start chat to reconnect.");}});
        }}
        app.Use(async(ctx,next)=>{
            ctx.Response.Headers["Cache-Control"]="no-store";
            ctx.Response.Headers["X-Content-Type-Options"]="nosniff";
            ctx.Response.Headers["Content-Security-Policy"]="default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' blob: data:; connect-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'";
            if(ctx.Request.Host.Value!="127.0.0.1:5085"){ctx.Response.StatusCode=403;return;}
            if(ctx.Request.Method=="POST"&&(ctx.Request.Headers["Origin"]!=Origin||ctx.Request.Headers["X-MAS-Token"]!=token)){ctx.Response.StatusCode=403;return;}
            await next();
        });
        string assets=Path.Combine(AppContext.BaseDirectory,"Web");
        app.MapGet("/",()=>Results.File(Path.Combine(assets,"index.html"),"text/html"));
        app.MapGet("/app.js",()=>Results.File(Path.Combine(assets,"app.js"),"text/javascript"));
        app.MapGet("/style.css",()=>Results.File(Path.Combine(assets,"style.css"),"text/css"));
        app.MapGet("/api/state",()=>Results.Json(new{token,running,ready=capture.Ready,output=capture.Snapshot()}));
        app.MapPost("/api/start",()=>{Start();return Results.Ok();});
        app.MapPost("/api/message",async(HttpContext ctx)=>{
            if(!running||!capture.TakeReady())return Results.Conflict(new{error="Wait until the current request finishes."});
            try {
                var data=await ctx.Request.ReadFromJsonAsync<UserImages.Envelope>();
                if(data is null||data.Text is null||data.Images is null||data.Text.Length>4000||data.Images.Length>3)throw new InvalidDataException();
                if(data.Images.Length==0 && string.IsNullOrWhiteSpace(data.Text))throw new InvalidDataException();
                foreach(var image in data.Images){var bytes=Convert.FromBase64String(image);try{if(!UserImages.ValidPng(bytes))throw new InvalidDataException();}finally{Array.Clear(bytes);}}
                if(data.Text.Contains('\n')&&data.Text.TrimStart().StartsWith('/'))throw new InvalidDataException();
                if(data.Text.StartsWith("/image-envelope"))throw new InvalidDataException();
                if(data.Images.Length>0&&data.Text.TrimStart().StartsWith('/'))throw new InvalidDataException();
                string message=data.Images.Length==0?data.Text:"/image-envelope "+JsonSerializer.Serialize(data);
                capture.WriteLine(data.Images.Length>0?"[You sent a question with screenshots]":data.Text);
                await input.Writer.WriteAsync(message);return Results.Ok();
            }catch{capture.RestoreReady();return Results.BadRequest(new{error="Use up to three PNG screenshots (3 MB each) and a question under 4,000 characters. Send commands without images."});}
        });
        original.WriteLine("FormsHub web chat: "+Origin+" — open this address in your browser. Keep this window open.");
        await app.StartAsync();Start();await app.WaitForShutdownAsync();return 0;
    }
    private sealed class CommandReader(ChannelReader<string> reader):TextReader {
        public override string? ReadLine()=>reader.ReadAsync().AsTask().GetAwaiter().GetResult();
    }
    private sealed class CaptureWriter:TextWriter {
        private readonly StringBuilder buffer=new();private readonly object sync=new();private bool ready;
        public override Encoding Encoding=>Encoding.UTF8;
        public bool Ready{get{lock(sync)return ready;}}
        public bool TakeReady(){lock(sync){if(!ready)return false;ready=false;return true;}}
        public void RestoreReady(){lock(sync)ready=true;}
        public void Reset(){lock(sync){buffer.Clear();ready=false;}}
        public string Snapshot(){lock(sync)return buffer.ToString();}
        public override void Write(char c){lock(sync)buffer.Append(c);}
        public override void Write(string? s){lock(sync){buffer.Append(s);if(s=="You: ")ready=true;if(buffer.Length>100000)buffer.Remove(0,buffer.Length-80000);}}
        public override void WriteLine(string? s)=>Write((s??"")+"\n");
    }
}
