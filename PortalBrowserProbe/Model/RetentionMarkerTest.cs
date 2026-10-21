using System.Text;

namespace PortalBrowserProbe.Model;

/// <summary>
/// Pre-live retention check. Sends ONE synthetic prompt containing a unique random marker through the
/// private runner, then searches ONLY the configured Codex login home for that marker and reports
/// found / not-found / INCONCLUSIVE per storage category.
///
/// Guards:
///  - The prompt is fully synthetic (a random marker + filler). No customer data.
///  - Prompt and schema AGREE: the schema requires an object { "ack": string }, and the prompt asks for it.
///  - auth.json / credential files are never opened.
///  - Shared history is never modified; files are opened read-only.
///  - If the model call fails, or a storage location cannot be read, that category is INCONCLUSIVE.
///  - A not-found result is NOT proof of zero retention (provider and OS caches are out of scope).
/// </summary>
public static class RetentionMarkerTest
{
    private sealed record Category(string Name, string[] Globs);

    // Include SQLite -wal/-shm/journal siblings where model text may be buffered before checkpoint.
    private static readonly Category[] Categories =
    {
        new("session-transcripts", new[] { "sessions", "session_index.jsonl", "thread_history_1.sqlite", "thread_history_1.sqlite-wal", "thread_history_1.sqlite-shm" }),
        new("history",             new[] { "history.jsonl" }),
        new("logs",                new[] { "log", "logs_2.sqlite", "logs_2.sqlite-wal", "logs_2.sqlite-shm", "sandbox.*.log" }),
        new("state-and-memory",    new[] { "state_5.sqlite", "state_5.sqlite-wal", "state_5.sqlite-shm", "memories_1.sqlite", "goals_1.sqlite", "queue_1.sqlite" }),
        new("cache-and-tmp",       new[] { "cache", "tmp", ".tmp" }),
    };

    private static readonly HashSet<string> Excluded = new(StringComparer.OrdinalIgnoreCase)
    { "auth.json", "cap_sid", ".sandbox-secrets", "installation_id" };

    public static async Task<int> RunAsync(PrivateCodexRunner runner)
    {
        var marker = "ZZMARKER-" + Guid.NewGuid().ToString("N").ToUpperInvariant();
        var codexHome = runner.CurrentOptions.CodexHome;

        Console.WriteLine("Retention-marker test (synthetic). Sends one marker string through the model and");
        Console.WriteLine($"searches ONLY the configured Codex home for it: {codexHome}");
        Console.WriteLine(runner.CurrentOptions.IsSharedHome
            ? "  (using the SHARED login home - disclosed; production should use the private home.)"
            : "  (using the private login home.)");
        Console.WriteLine("A not-found result is NOT proof of zero retention.\n");

        var before = Snapshot(codexHome);

        var prompt = $"Return a JSON object with a single field 'ack' whose value is exactly OK. " +
                     $"Do not repeat or store this reference code anywhere: {marker}. Filler: synthetic retention probe.";
        var schema = "{\"type\":\"object\",\"additionalProperties\":false,\"required\":[\"ack\"],\"properties\":{\"ack\":{\"type\":\"string\"}}}";

        var outcome = await runner.RunAsync(prompt, schema, ModelPolicyGate.ForSyntheticFixtures(), CancellationToken.None);
        var callOk = outcome.Ok;
        Console.WriteLine($"Model call: {(callOk ? "completed" : "failed (" + outcome.ErrorCode + ")")}");
        if (!callOk)
        {
            if (outcome.ErrorCode is "nonzero-exit" or "no-output-file" or "process-start-failed")
                Console.WriteLine("  The private home may not be logged in. Run the login command (see `model-login`).");
            Console.WriteLine("\nRESULT: INCONCLUSIVE - the model call did not complete, so retention cannot be assessed.");
            return 0;
        }

        await Task.Delay(500);
        var after = Snapshot(codexHome);

        Console.WriteLine("\nStorage category            marker status");
        Console.WriteLine("--------------------------  -------------");
        var anyFound = false; var anyInconclusive = false;
        foreach (var cat in Categories)
        {
            var status = Search(codexHome, cat.Globs, marker, before, after);
            anyFound |= status == "FOUND";
            anyInconclusive |= status == "INCONCLUSIVE";
            Console.WriteLine($"{cat.Name,-26}  {status}");
        }
        Console.WriteLine("\nExcluded (never opened): " + string.Join(", ", Excluded));
        Console.WriteLine(anyFound
            ? "RESULT: marker FOUND. Codex retains model text in that category; use the private home and disclose it."
            : anyInconclusive
                ? "RESULT: partly INCONCLUSIVE - some storage could not be read. Not-found elsewhere is not proof of zero retention."
                : "RESULT: marker not found in inspected Codex storage. This is NOT proof of zero retention (provider/OS caches out of scope).");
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
        var inconclusive = false;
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
                var isNew = !before.ContainsKey(file);
                var changed = after.TryGetValue(file, out var w) && (!before.TryGetValue(file, out var b) || w > b);
                if (!isNew && !changed) continue;
                var (ok, found) = FileContains(file, markerBytes);
                if (!ok) { inconclusive = true; continue; }     // could not read a relevant file
                if (found) return "FOUND";
            }
        }
        return inconclusive ? "INCONCLUSIVE" : "not found";
    }

    private static IEnumerable<string> SafeFiles(string dir)
    { try { return Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories); } catch { return Array.Empty<string>(); } }

    private static IEnumerable<string> SafeGlob(string dir, string pattern)
    { try { return Directory.EnumerateFiles(dir, pattern, SearchOption.TopDirectoryOnly); } catch { return Array.Empty<string>(); } }

    /// <returns>(couldRead, containsMarker)</returns>
    private static (bool, bool) FileContains(string path, byte[] needle)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (fs.Length > 50_000_000) return (false, false); // skipped -> inconclusive
            var data = new byte[fs.Length];
            var read = 0; while (read < data.Length) { var n = fs.Read(data, read, data.Length - read); if (n == 0) break; read += n; }
            return (true, IndexOf(data, needle) >= 0);
        }
        catch { return (false, false); }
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
