using System.Text.Json.Nodes;
namespace FormsHub.Coordinator;
/// <summary>Only the coordinator decides whether retrieval falls back to tickets.</summary>
public static class PortalRouting
{
    public static bool ShouldLookup(JsonNode kbResponse, bool enabled) => enabled &&
        kbResponse["payload"]?["decision"]?.GetValue<string>() is "ESCALATION_REQUIRED" or "RETRIEVAL_FAILURE";
}
