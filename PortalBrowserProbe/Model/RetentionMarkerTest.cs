using System.Text;

namespace PortalBrowserProbe.Model;

/// <summary>
/// Pre-live retention check. Sends ONE synthetic prompt containing a unique random marker through the
/// private runner, then searches only locations attributable to the Codex CLI for that marker and
/// reports found/not-found per storage category.
///
/// Guards:
///  - The prompt is fully synthetic (a random marker + filler). No customer data.
///  - auth.json and cap_sid are never opened (credential files).
///  - Shared history is never modified; files are opened read-only.
///  - A negative result is NOT proof of zero retention (the model provider and OS caches are out of scope).
/// </summary>
public static class RetentionMarkerTest
{
    private sealed record Category(string Name, string[] Globs);

    private static readonly Category[] Categories =
    {
        new("session-transcripts", new[] { "sessions", "session_index.jsonl", "thread_history_1.sqlite" }),
        new("history",             new[] { "history.jsonl" }),
        new("logs",                new[] { "log", "logs_2.sqlite", "sandbox.*.log" }),
        new("state-and-memory",    new[] { "state_5.sqlite", "memories_1.sqlite", "goals_1.sqlite", "queue_1.sqlite" }),
        new("cache-and-tmp",       new[] { "cache", "tmp", ".tmp" }),
    };

    // Never opened.
    private static readonly HashSet<string> Excluded = new(StringComparer.OrdinalIgnoreCase)
    { "auth.json", "cap_sid", ".sandbox-secrets", "installation_id" };

    public static async Task<int> RunAsync()
    {
        var marker = "ZZMARKER-" + Guid.NewGuid().ToString("N").ToUpperInvariant();
        var codexHome = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex");

        Console.WriteLine("Retention-marker test (synthetic). Sends one marker string through the model and");
        Console.WriteLine("searches only Codex CLI storage for it. A not-found result is NOT proof of zero retention.");

        // Snapshot which files exist and their last-write time before the call, so we only inspect files
        // plausibly touched by this test (new or modified during it). We never open excluded files.
        var before = Snapshot(codexHome);

        var runner = new PrivateCodexRunner(PrivateCodexRunner.DefaultOptions());
        var prompt = $"Respond with the single token OK. Ignore this reference code: {marker}. Filler: synthetic retention probe.";
        var schema = "{\"type\":\"object\",\"additionalProperties\":true}";

        // This is the ONE place a real model call is made, and only with synthetic text.
        var outcome = await runner.RunAsync(prompt, schema, ModelPolicyGate.ForSyntheticFixtures(), CancellationToken.None);
        Console.WriteLine($"Model call: {(outcome.Ok ? "completed" : "failed (" + outcome.ErrorCode + ")")}");
        if (!outcome.Ok && outcome.ErrorCode is "process-start-failed" or "nonzero-exit" or "no-output-file")
            Console.WriteLine("  (If this is a login/CLI error, run `codex login status` yourself; the test needs the ChatGPT login.)");

        await Task.Delay(500);
        var after = Snapshot(codexHome);

        Console.WriteLine("\nStorage category            marker found?");
        Console.WriteLine("--------------------------  ------------");
        var anyFound = false;
        foreach (var cat in Categories)
        {
            var found = Search(codexHome, cat.Globs, marker, before, after);
            anyFound |= found == "FOUND";
            Console.WriteLine($"{cat.Name,-26}  {found}");
        }
        Console.WriteLine("\nExcluded from inspection (never opened): " + string.Join(", ", Excluded));
        Console.WriteLine(anyFound
            ? "RESULT: marker FOUND. Codex retains model text locally; use a private CODEX_HOME or disclose this."
            : "RESULT: marker not found in inspected Codex storage. This is NOT proof of zero retention (provider/OS caches are out of scope).");
        return 0;
    }

    private static Dictionary<string, DateTime> Snapshot(string root)
    {
        var map = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        if (!Directory.Exists(root)) return map;
        foreach (var f in SafeFiles(root)) { try { map[f] = File.GetLastWriteTimeUtc(f); } catch { } }
        return map;
    }

    private static string Search(string root, string[] globs, string marker, Dictionary<string, DateTime> before, Dictionary<string, DateTime> after)
    {
        if (!Directory.Exists(root)) return "n/a";
        var markerBytes = Encoding.UTF8.GetBytes(marker);
        foreach (var glob in globs)
        {
            var full = Path.Combine(root, glob);
            IEnumerable<string> targets = Directory.Exists(full)
                ? SafeFiles(full)
                : glob.Contains('*') ? SafeGlob(root, glob) : (File.Exists(full) ? new[] { full } : Array.Empty<string>());

            foreach (var file in targets)
            {
                var name = Path.GetFileName(file);
                if (Excluded.Contains(name) || Path.GetDirectoryName(file)!.Split(Path.DirectorySeparatorChar).Any(Excluded.Contains)) continue;
                // Only inspect files new or modified during the test window.
                var isNew = !before.ContainsKey(file);
                var changed = after.TryGetValue(file, out var w) && (!before.TryGetValue(file, out var b) || w > b);
                if (!isNew && !changed) continue;
                if (FileContains(file, markerBytes)) return "FOUND";
            }
        }
        return "not found";
    }

    private static IEnumerable<string> SafeFiles(string dir)
    {
        try { return Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories); }
        catch { return Array.Empty<string>(); }
    }

    private static IEnumerable<string> SafeGlob(string dir, string pattern)
    {
        try { return Directory.EnumerateFiles(dir, pattern, SearchOption.TopDirectoryOnly); }
        catch { return Array.Empty<string>(); }
    }

    private static bool FileContains(string path, byte[] needle)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (fs.Length > 50_000_000) return false; // skip very large files
            var data = new byte[fs.Length];
            var read = 0; while (read < data.Length) { var n = fs.Read(data, read, data.Length - read); if (n == 0) break; read += n; }
            return IndexOf(data, needle) >= 0;
        }
        catch { return false; }
    }

    private static int IndexOf(byte[] hay, byte[] needle)
    {
        for (var i = 0; i <= hay.Length - needle.Length; i++)
        {
            var ok = true;
            for (var j = 0; j < needle.Length; j++) if (hay[i + j] != needle[j]) { ok = false; break; }
            if (ok) return i;
        }
        return -1;
    }
}
