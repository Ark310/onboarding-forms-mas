using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;

namespace PortalBrowserProbe.Model;

/// <summary>
/// Minimal, private wrapper over the SAME OpenAI Codex CLI and ChatGPT login that MAS v0.3 uses, but
/// hardened so model input/output does not land in Runs files, diagnostics or event logs:
///
///  - prompt is written to the child's STDIN (never the command line);
///  - the Codex JSONL event stream and stderr are read into MEMORY only and never persisted;
///  - the ONE unavoidable temp file is --output-last-message. It is created in a per-call directory
///    under %LOCALAPPDATA%\FormsHubProbe\private\<guid>, the directory ACL is restricted to the
///    current user BEFORE the child starts, the file lifetime is minimized, and the whole directory
///    is deleted in finally. (Deletion is best-effort: it does NOT guarantee unrecoverability, since
///    the OS may have cached, paged or journaled the bytes.)
///  - CODEX_HOME is redirected to a private, per-call directory so the CLI's own session/history/log
///    stores do not accumulate this text in the shared %USERPROFILE%\.codex. Shared Codex files and
///    auth.json are never read, copied or modified by this runner.
///
/// This runner never processes live portal text unless ModelPolicyGate.ForLiveText() allows it, which
/// it does not in this build. Callers pass a ModelPolicyGate.Status obtained for their data kind.
/// </summary>
public sealed class PrivateCodexRunner
{
    public sealed record Options(string NodePath, string CodexJsPath, string Model, int TimeoutSeconds);

    public sealed record RunOutcome(bool Ok, string ErrorCode, string? LastMessageJson);

    private readonly Options _opts;
    public PrivateCodexRunner(Options opts) => _opts = opts;

    public static Options DefaultOptions() => new(
        NodePath: "node.exe",
        CodexJsPath: Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "npm", "node_modules", "@openai", "codex", "bin", "codex.js"),
        Model: "gpt-5.6-sol",
        TimeoutSeconds: 180);

    /// <param name="gate">Policy decision for the KIND of text being sent. Live text is refused here.</param>
    public async Task<RunOutcome> RunAsync(string prompt, string outputSchemaJson, ModelPolicyGate.Status gate, CancellationToken ct)
    {
        if (!gate.LiveTextAllowed) return new(false, "policy-blocked", null);

        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FormsHubProbe", "private", Guid.NewGuid().ToString("N"));
        var dir = Directory.CreateDirectory(root);
        RestrictToCurrentUser(dir);

        var schemaPath = Path.Combine(root, "schema.json");
        var outPath = Path.Combine(root, "out.json");
        var codexHome = Directory.CreateDirectory(Path.Combine(root, "codex-home")).FullName;

        try
        {
            await File.WriteAllTextAsync(schemaPath, outputSchemaJson, ct);

            var psi = new ProcessStartInfo
            {
                FileName = _opts.NodePath,
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                WorkingDirectory = root
            };
            foreach (var a in new[]
            {
                _opts.CodexJsPath, "--ask-for-approval", "never", "exec", "--ignore-user-config",
                "--skip-git-repo-check", "--sandbox", "read-only", "--ephemeral", "--json", "--model", _opts.Model,
                "-c", "forced_login_method=\"chatgpt\"", "-c", "model_reasoning_effort=\"medium\"",
                "-c", "features.shell_tool=false", "-c", "features.apps=false", "-c", "web_search=\"disabled\"",
                "--output-schema", schemaPath, "--output-last-message", outPath, "-"
            }) psi.ArgumentList.Add(a);

            // Private CLI home; strip inherited API-key variables exactly as MAS v0.3 does.
            psi.Environment["CODEX_HOME"] = codexHome;
            foreach (var v in new[] { "OPENAI_API_KEY", "CODEX_API_KEY", "OPENAI_BASE_URL", "CONTROL_PLANE_API_KEY", "ReadMe__ApiKey" })
                psi.Environment.Remove(v);

            using var proc = new Process { StartInfo = psi };
            // stdout/stderr are consumed to memory and discarded (never written anywhere).
            var sink = new StringBuilder(0);
            proc.OutputDataReceived += (_, _) => { };
            proc.ErrorDataReceived += (_, _) => { };
            if (!proc.Start()) return new(false, "process-start-failed", null);
            proc.BeginOutputReadLine();
            proc.BeginErrorReadLine();

            await proc.StandardInput.WriteAsync(prompt.AsMemory(), ct);
            proc.StandardInput.Close();

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(_opts.TimeoutSeconds));
            try { await proc.WaitForExitAsync(timeout.Token); }
            catch (OperationCanceledException) { TryKill(proc); return new(false, "timeout", null); }

            if (proc.ExitCode != 0) return new(false, "nonzero-exit", null);
            if (!File.Exists(outPath)) return new(false, "no-output-file", null);

            var bytes = await File.ReadAllBytesAsync(outPath, ct);
            if (bytes.Length == 0 || bytes.Length > 200_000) return new(false, "output-size", null);
            // Overwrite then delete the output file as early as possible.
            TryShred(outPath, bytes.Length);
            return new(true, "", Encoding.UTF8.GetString(bytes));
        }
        catch (Exception ex)
        {
            return new(false, ex.GetType().Name, null);
        }
        finally
        {
            TryDeleteDir(root);
        }
    }

    private static void RestrictToCurrentUser(DirectoryInfo dir)
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return;
        try
        {
            var sec = new DirectorySecurity();
            var me = WindowsIdentity.GetCurrent().User!;
            sec.SetAccessRuleProtection(isProtected: true, preserveInheritance: false); // drop inherited ACEs
            sec.AddAccessRule(new FileSystemAccessRule(me,
                FileSystemRights.FullControl, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None, AccessControlType.Allow));
            dir.SetAccessControl(sec);
        }
        catch { /* best effort: if ACLs cannot be set, the finally-delete still applies */ }
    }

    private static void TryShred(string path, int length)
    {
        try { using (var fs = new FileStream(path, FileMode.Open, FileAccess.Write)) { fs.Write(new byte[length]); fs.Flush(true); } }
        catch { }
        try { File.Delete(path); } catch { }
    }

    private static void TryKill(Process p) { try { p.Kill(entireProcessTree: true); } catch { } }

    private static void TryDeleteDir(string root)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            try { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); return; }
            catch { Thread.Sleep(100); }
        }
    }
}
