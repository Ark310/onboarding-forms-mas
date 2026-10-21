using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json;
using PortalBrowserProbe.Pipeline;
namespace FormsHub.Coordinator;

/// <summary>Stores internal-only reviewed findings outside the source tree, with restricted access.
/// Never called for synthetic CS preview. Deletion/permissions are not a zero-retention guarantee.</summary>
public static class PrivateFindingStore
{
    public static string DirectoryPath=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"FormsHubMAS","InternalFindings");
    public static void Save(EvidencePipeline.PrivateFinding finding)
    {
        var dir=Directory.CreateDirectory(DirectoryPath);
        if(OperatingSystem.IsWindows()) {
            var acl=new DirectorySecurity();
            acl.SetAccessRuleProtection(true,false);
            acl.AddAccessRule(new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!,FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit|InheritanceFlags.ObjectInherit,PropagationFlags.None,AccessControlType.Allow));
            dir.SetAccessControl(acl);
            if(!dir.GetAccessControl().AreAccessRulesProtected)throw new IOException("Private finding permissions failed");
        } else File.SetUnixFileMode(dir.FullName,UnixFileMode.UserRead|UnixFileMode.UserWrite|UnixFileMode.UserExecute);
        var path=Path.Combine(dir.FullName,"internal-"+Guid.NewGuid().ToString("N")+".json");
        var content=new {label="INTERNAL ONLY — not approved for customer disclosure",customer_releasable=false,
            visibility="UNKNOWN",cross_customer_reuse="NOT_REVIEWED",finding.CaseId,finding.ApprovedQuestion,finding.Confidence,finding.Items};
        File.WriteAllText(path,JsonSerializer.Serialize(content,new JsonSerializerOptions{WriteIndented=true}));
    }
}
