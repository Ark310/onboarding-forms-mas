using System.ComponentModel;
using System.Text.Json;
using FormsHub.KbConnector.Core;
using ModelContextProtocol.Server;

namespace FormsHub.KbConnector.Web;

/// <summary>Only these two named read tools are exposed to ChatGPT. No general HTTP tool exists.</summary>
[McpServerToolType]
public sealed class KbTools(ReadMeClient client)
{
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };
    [McpServerTool(Name = "search_kb", ReadOnly = true), Description("Search current approved public FormsHub documentation. Returns article IDs; fetch relevant articles before answering. ERROR means retrieval failed, not that no documentation exists.")]
    public async Task<string> Search([Description("Normalized product question without personal identifiers or secrets.")] string question, CancellationToken cancellationToken)
        => JsonSerializer.Serialize(await client.SearchAsync(question, cancellationToken), Json);

    [McpServerTool(Name = "get_kb_article", ReadOnly = true), Description("Read a public FormsHub article by its slug from search_kb. Never pass a URL. Returns article text and citation information, or a safe error.")]
    public async Task<string> GetArticle([Description("Article slug returned by search_kb, for example 32-manage-teams-1.")] string article_id, CancellationToken cancellationToken)
        => JsonSerializer.Serialize(await client.GetArticleAsync(article_id, cancellationToken), Json);
}
