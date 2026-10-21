using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
namespace FormsHub.Coordinator;

/// <summary>Presentation only: never asks another model to shorten a verified KB answer.
/// Preserves the answer and limitations, and assigns one stable number per consulted URL.</summary>
public static class AnswerPresentation
{
    public static string ForMarkdown(string reply, JsonNode? kb)
    {
        if (kb?["payload"]?["decision"]?.GetValue<string>() != "ANSWER_SUPPORTED") return reply;
        var payload = kb["payload"]!;
        var sources = payload["sources"]!.AsArray()
            .Where(s => s is not null).DistinctBy(s => s!["url"]!.GetValue<string>()).ToArray();
        var answer = payload["answer"]!.GetValue<string>().Replace("\r\n", "\n").Trim();
        // Remove only source-only lines; retain sentences and their inline citations.
        answer = string.Join("\n", answer.Split('\n').Where(line => {
            bool sourceLine = sources.Any(s => line.Contains(s!["url"]!.GetValue<string>(), StringComparison.Ordinal));
            if (!sourceLine) return !Regex.IsMatch(line.Trim(), @"(?i)^#{0,6}\s*(sources?|references?):?$");
            var remainder = line;
            foreach (var source in sources) {
                remainder = remainder.Replace(source!["url"]!.GetValue<string>(), "", StringComparison.Ordinal);
                remainder = remainder.Replace(source["title"]?.GetValue<string>() ?? "\0", "", StringComparison.Ordinal);
            }
            remainder = Regex.Replace(remainder, @"(?i)\b(sources?|references?|documentation)\b", "");
            return string.IsNullOrWhiteSpace(line) || Regex.IsMatch(remainder, @"[\p{L}\p{N}]");
        })).Trim();
        for (int i = 0; i < sources.Length; i++) {
            var url = sources[i]!["url"]!.GetValue<string>();
            var marker = $"[{i + 1}]";
            answer = Regex.Replace(answer, @"\[([^\]]+)\]\(" + Regex.Escape(url) + @"\)", "$1 " + marker);
            answer = answer.Replace(url, marker, StringComparison.Ordinal);
        }
        var limits = payload["limitations"]?.AsArray().Select(x => x!.GetValue<string>())
            .Where(x => !string.IsNullOrWhiteSpace(x) && !answer.Contains(x, StringComparison.Ordinal)).Distinct().ToArray() ?? [];
        if (limits.Length > 0) answer += "\n\nLimitations:\n" + string.Join("\n", limits.Select(x => "- " + x));
        return answer + "\n\nSources:\n" + string.Join("\n", sources.Select((s, i) =>
            $"[{i + 1}] {s!["title"]?.GetValue<string>() ?? "Documentation"} — {s["url"]!.GetValue<string>()}"));
    }

    public static string ForConsole(string reply, JsonNode? kb) => PlainText(ForMarkdown(reply, kb));
    public static string PlainText(string markdown)
    {
        var text = Regex.Replace(markdown, @"(?m)^\s{0,3}#{1,6}\s+", "");
        text = Regex.Replace(text, @"\*\*(.*?)\*\*|__(.*?)__", m => m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value);
        text = Regex.Replace(text, @"`([^`\r\n]+)`", "$1");
        return text.Trim();
    }
}
