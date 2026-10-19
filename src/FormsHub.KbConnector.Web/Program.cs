using FormsHub.KbConnector.Core;
using FormsHub.KbConnector.Web;
using ModelContextProtocol.Server;
using System.Text.Json;

// Local prototype only: keep this listener private; local Codex connects directly to /mcp.
var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseUrls("http://127.0.0.1:5080");
builder.Logging.AddFilter("System.Net.Http.HttpClient", LogLevel.Warning);
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower);
var readme = builder.Configuration.GetSection("ReadMe");
var key = readme["ApiKey"] ?? "";
var generation = readme["ApiGeneration"] ?? "V2";
var version = readme["Version"] ?? "stable";
// Never follow redirects with a credential. The Core client also fixes every origin/path/method.
var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(15) };
builder.Services.AddSingleton(new ReadMeClient(http, new(key, generation, version)));
builder.Services.AddMcpServer().WithHttpTransport().WithTools<KbTools>();
var app = builder.Build();
app.UseDefaultFiles();
app.UseStaticFiles();
// This proves process liveness/config presence only, not successful provider authentication.
app.MapGet("/health", () => new { status = "RUNNING", key_configured = !string.IsNullOrWhiteSpace(key), api_generation = generation, version });
app.MapGet("/api/search", (string question, ReadMeClient client, CancellationToken ct) => client.SearchAsync(question, ct));
app.MapGet("/api/article/{id}", (string id, ReadMeClient client, CancellationToken ct) => client.GetArticleAsync(id, ct));
app.MapMcp("/mcp");
app.Lifetime.ApplicationStopped.Register(http.Dispose);
app.Run();
