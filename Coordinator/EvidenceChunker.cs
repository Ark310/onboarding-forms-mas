using PortalBrowserProbe.Pipeline;
namespace FormsHub.Coordinator;

public static class EvidenceChunker
{
    public static IReadOnlyList<EvidencePipeline.TextItem> Prepare(string source,string kind,string raw,IList<string> limits)
    {
        // Detect secrets/injection and remove email history BEFORE splitting, avoiding boundary bypasses.
        var full=LocalPrefilter.Run(source,kind,raw,20000);
        if(full.Status!=PrefilterStatus.Ready) {
            if(full.Reason==BlockReason.ExceedsLengthBound)limits.Add("One text item exceeded 20,000 filtered characters; it was withheld.");
            return [new(source,kind,raw)]; // ordinary pipeline records the blocking reason
        }
        if(full.Text.Length<=2000)return [new(source,kind,full.Text)];
        var parts=new List<EvidencePipeline.TextItem>();var remaining=full.Text;
        while(remaining.Length>0) {
            int length=Math.Min(1800,remaining.Length);
            if(length<remaining.Length) {
                int boundary=remaining.LastIndexOf(' ',length-1,length);
                if(boundary<1){limits.Add("An unbroken long text span could not be safely split; the item was withheld.");return [new(source,kind,raw)];}
                length=boundary;
            }
            parts.Add(new(source+"-P"+(parts.Count+1).ToString("00"),kind,remaining[..length]));
            remaining=remaining[length..].TrimStart();
        }
        return parts;
    }
}
