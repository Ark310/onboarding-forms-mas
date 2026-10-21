using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;

namespace PortalBrowserProbe.Model;

/// <summary>
/// Private wrapper over the SAME OpenAI Codex CLI and ChatGPT login that MAS v0.3 uses, hardened so
/// model input/output does not land in Runs files, diagnostics or event logs.
///
/// LOGIN STRATEGY (v0.4 fix): the CLI login lives in a PERSISTENT, private CODEX_HOME
/// (default %LOCALAPPDATA%\FormsHubProbe\codex-home) that the operator logs into ONCE with the command
/// from <see cref="LoginCommand"/>. The runner reuses that home every call. Credentials are never
/// copied from the shared %USERPROFILE%\.codex, and the shared home is not used unless an explicit,
/// visible options object selects it. Each call still gets its OWN ephemeral scratch directory for the
/// --output-last-message file and working dir, separate from the login home.
///
/// FAIL CLOSED: if the per-call scratch directory cannot have its ACL restricted to the current user,
/// the call is abandoned before the child process starts.
///
/// The one unavoidable temp file is --output-last-message; it is a write. It is overwritten then
/// deleted, and the scratch dir is removed in finally. Deletion is NOT secure erasure.
/// </summary>
public sealed class PrivateCodexRunner
{
    public sealed record Options(string NodePath, string CodexJsPath, string Model, int TimeoutSeconds, string CodexHome, bool IsSharedHome);

    public sealed record RunOutcome(bool Ok, string ErrorCode, string? LastMessageJson, string? CleanupWarning);

    private readonly Options _opts;
    public PrivateCodexRunner(Options opts) => _opts = opts;

    public Options CurrentOptions => _opts;

    private static string DefaultCodexJs => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "npm", "node_modules", "@openai", "codex", "bin", "codex.js");

    /// <summary>Private, persistent login home. Requires a one-time <see cref="LoginCommand"/>.</summary>
    public static Options DefaultOptions() => new(
        NodePath: "node.exe",
        CodexJsPath: DefaultCodexJs,
        Model: "gpt-5.6-sol",
        TimeoutSeconds: 180,
        CodexHome: Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FormsHubProbe", "codex-home"),
        IsSharedHome: false);

    /// <summary>
    /// EXPLICIT, disclosed option that reuses the operator's existing shared ChatGPT login
    /// (%USERPROFILE%\.codex). Intended only for one-off verification when the private home is not yet
    /// logged in. Using it writes Codex session/history into the shared home.
    /// </summary>
    public static Options SharedHomeOptionsForDisclosedVerification() => DefaultOptions() with
    {
        CodexHome = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex"),
        IsSharedHome = true
    };

    /// <summary>Exact PowerShell command the operator runs once to log the private home in.</summary>
    public static string LoginCommand()
    {
        var home = DefaultOptions().CodexHome;
        return $"$env:CODEX_HOME = '{home}'; node \"{DefaultCodexJs}\" login";
    }

    /// <summary>Runs `codex login status` against the configured home. Returns (loggedIn, statusCategory).</summary>
    public async Task<(bool LoggedIn, string Status)> DoctorAsync(CancellationToken ct)
    {
        try {
            var home=Directory.CreateDirectory(_opts.CodexHome);
            if(!_opts.IsSharedHome&&!TryRestrictToCurrentUser(home))return(false,"private-home-acl-failed");
            var psi=BaseStartInfo();psi.ArgumentList.Add(_opts.CodexJsPath);
            psi.ArgumentList.Add("login");psi.ArgumentList.Add("status");
            psi.Environment["CODEX_HOME"]=_opts.CodexHome;
            using var proc=Process.Start(psi)!;
            var stdout=proc.StandardOutput.ReadToEndAsync();var stderr=proc.StandardError.ReadToEndAsync();
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);timeout.CancelAfter(TimeSpan.FromSeconds(30));
            try{await proc.WaitForExitAsync(timeout.Token);}catch(OperationCanceledException){TryKill(proc);return(false,"login-check-timeout");}
            return(proc.ExitCode==0&&((await stdout)+(await stderr)).Contains("Logged in using ChatGPT",StringComparison.OrdinalIgnoreCase),"checked");
        }catch(Exception ex){return(false,ex.GetType().Name);}
    }

    /// <summary>Prompt/output stays out of ordinary logs. Every exit path stops the owned process
    /// before cleanup; cleanup failure is returned rather than lost in a finally-after-return.</summary>
    public async Task<RunOutcome> RunAsync(string prompt,string outputSchemaJson,ModelPolicyGate.Status gate,CancellationToken ct, byte[]? imagePng=null)
    {
        if(!gate.LiveTextAllowed)return new(false,"policy-blocked",null,null);
        string? root=null;Process? proc=null;RunOutcome outcome=new(false,"not-started",null,null);
        string? cleanupWarning=null;
        try {
            var home=Directory.CreateDirectory(_opts.CodexHome);
            if(!_opts.IsSharedHome&&!TryRestrictToCurrentUser(home))return new(false,"private-home-acl-failed",null,null);
            root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"FormsHubProbe","private",Guid.NewGuid().ToString("N"));
            if(!TryRestrictToCurrentUser(Directory.CreateDirectory(root)))throw new IOException("scratch-acl-failed");
            var schemaPath=Path.Combine(root,"schema.json");var outPath=Path.Combine(root,"out.json");
            await File.WriteAllTextAsync(schemaPath,outputSchemaJson,ct);
            var psi=BaseStartInfo();psi.WorkingDirectory=root;
            foreach(var a in new[]{_opts.CodexJsPath,"--ask-for-approval","never","exec","--ignore-user-config",
                "--skip-git-repo-check","--sandbox","read-only","--ephemeral","--json","--model",_opts.Model,
                "-c","forced_login_method=\"chatgpt\"","-c","model_reasoning_effort=\"medium\"",
                "-c","features.shell_tool=false","-c","features.apps=false","-c","web_search=\"disabled\"",
                "--output-schema",schemaPath,"--output-last-message",outPath,"-"})psi.ArgumentList.Add(a);
            if(imagePng is not null) {
                if(imagePng.Length is <8 or >8_000_000 || !imagePng.AsSpan(0,8).SequenceEqual(new byte[]{137,80,78,71,13,10,26,10}))throw new InvalidDataException("image-format");
                var imagePath=Path.Combine(root,"image.png");await File.WriteAllBytesAsync(imagePath,imagePng,ct);
                psi.ArgumentList.RemoveAt(psi.ArgumentList.Count-1);
                psi.ArgumentList.Add("--image");psi.ArgumentList.Add(imagePath);psi.ArgumentList.Add("--");psi.ArgumentList.Add("-");
            }
            psi.Environment["CODEX_HOME"]=_opts.CodexHome;
            proc=new Process{StartInfo=psi};
            proc.OutputDataReceived+=(_,_)=>{};proc.ErrorDataReceived+=(_,_)=>{};
            if(!proc.Start())throw new IOException("process-start-failed");
            proc.BeginOutputReadLine();proc.BeginErrorReadLine();
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);timeout.CancelAfter(TimeSpan.FromSeconds(_opts.TimeoutSeconds));
            try {
                await proc.StandardInput.WriteAsync(prompt.AsMemory(),timeout.Token);proc.StandardInput.Close();
                await proc.WaitForExitAsync(timeout.Token);
                if(proc.ExitCode!=0)outcome=new(false,"nonzero-exit",null,null);
                else if(!File.Exists(outPath))outcome=new(false,"no-output-file",null,null);
                else if(new FileInfo(outPath).Length is 0 or >200_000)outcome=new(false,"output-size",null,null);
                else {var bytes=await File.ReadAllBytesAsync(outPath,ct);TryShred(outPath,bytes.Length);outcome=new(true,"",Encoding.UTF8.GetString(bytes),null);}
            }catch(OperationCanceledException){TryKill(proc);outcome=new(false,"timeout-or-cancelled",null,null);}
        }catch(Exception ex){outcome=new(false,ex.GetType().Name,null,null);}
        finally {
            if(proc is not null){try{if(!proc.HasExited){TryKill(proc);await proc.WaitForExitAsync();}}catch{}proc.Dispose();}
            if(root is not null&&!TryDeleteDir(root,out var warn))cleanupWarning=warn;
        }
        return outcome with {CleanupWarning=cleanupWarning};
    }

    private ProcessStartInfo BaseStartInfo() => CreateStartInfo();

    private ProcessStartInfo CreateStartInfo()
    {
        var psi = new ProcessStartInfo()
    {
        FileName = _opts.NodePath,
        UseShellExecute = false,
        RedirectStandardInput = true,
        RedirectStandardOutput = true,
        RedirectStandardError = true,
        StandardOutputEncoding = Encoding.UTF8,
        StandardErrorEncoding = Encoding.UTF8,
        CreateNoWindow = true
        };
        foreach(var v in new[]{"OPENAI_API_KEY","CODEX_API_KEY","OPENAI_BASE_URL","CONTROL_PLANE_API_KEY","ReadMe__ApiKey"})psi.Environment.Remove(v);
        return psi;
    }

    /// <summary>Restricts a directory to the current user. Returns false if the restriction cannot be applied.</summary>
    private static bool TryRestrictToCurrentUser(DirectoryInfo dir)
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) {
            try {File.SetUnixFileMode(dir.FullName,UnixFileMode.UserRead|UnixFileMode.UserWrite|UnixFileMode.UserExecute);return true;}catch{return false;}
        }
        try
        {
            var sec = new DirectorySecurity();
            var me = WindowsIdentity.GetCurrent().User!;
            sec.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            sec.AddAccessRule(new FileSystemAccessRule(me, FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            dir.SetAccessControl(sec);
            return dir.GetAccessControl().AreAccessRulesProtected; // verify; else fail closed
        }
        catch { return false; }
    }

    private static void TryShred(string path, int length)
    {
        try { using var fs = new FileStream(path, FileMode.Open, FileAccess.Write); fs.Write(new byte[length]); fs.Flush(true); }
        catch { }
        try { File.Delete(path); } catch { }
    }

    private static void TryKill(Process p) { try { p.Kill(entireProcessTree: true); } catch { } }

    private static bool TryDeleteDir(string root, out string warning)
    {
        warning = "";
        for (var attempt = 0; attempt < 3; attempt++)
        {
            try { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); return true; }
            catch { Thread.Sleep(100); }
        }
        warning = "scratch-cleanup-failed";
        return !Directory.Exists(root);
    }
}
