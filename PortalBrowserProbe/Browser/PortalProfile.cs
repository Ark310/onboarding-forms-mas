using System.Security.AccessControl;
using System.Security.Principal;
namespace PortalBrowserProbe.Browser;

/// <summary>A dedicated Chrome profile, outside source/ZIP, used only for the owner's portal login.
/// Chrome owns its cookies/storage. We never copy credentials from the normal browser or export tokens.</summary>
public static class PortalProfile
{
    public static string DirectoryPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FormsHubMAS", "PortalBrowser");
    public static void Restrict(string path)
    {
        var dir = Directory.CreateDirectory(path);
        if (OperatingSystem.IsWindows()) {
            var acl = new DirectorySecurity();
            acl.SetAccessRuleProtection(true, false);
            acl.AddAccessRule(new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            dir.SetAccessControl(acl);
            if (!dir.GetAccessControl().AreAccessRulesProtected) throw new IOException("Portal profile permissions failed.");
        } else File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }
}
