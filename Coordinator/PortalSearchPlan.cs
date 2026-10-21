using System.Text.RegularExpressions;
namespace FormsHub.Coordinator;

/// <summary>Local query expansion: no extra model call, no portal text in logs.</summary>
public static class PortalSearchPlan
{
    private static readonly HashSet<string> Stop = new("a an the how do does did i we our my your you is are was were be been being to of on in for from with and or but it this that there here have has had can could would should will please wondering way getting get problem request contact system administrator know already when what which if not no next over into them they their as at by about trying tried error help want need seen before so something went wrong screenshot screenshots observation observations reported experiencing customer customers issue issues message".Split(' '));
    public static IReadOnlyList<string> Build(string question, int maxQueries=6)
    {
        var q=question.ToLowerInvariant();var phrases=new List<string>();var singles=new List<string>();
        void Add(string p){if(!phrases.Contains(p))phrases.Add(p);}
        void Single(string p){if(!singles.Contains(p))singles.Add(p);}
        if(q.Contains("risk")||q.Contains("scor")){Add("risk score");Single("risk");Single("scoring");}
        if(q.Contains("vouch")||q.Contains("verification")) {
            Add("id verification");Single("vouched");Single("verification");
            if(q.Contains("track")||q.Contains("link")){Add("verification links");Add("id links");Single("tracking");}
        }
        if(q.Contains("workflow")){Add("workflow");Single("workflow");Add("submitted forms");}
        if(q.Contains("submit")||q.Contains("submission")) {Add("submitting application");Add("form submission");Single("submitting");Single("submission");Single("submit");}
        if(q.Contains("upload")||q.Contains("attachment")){Add("file upload");Single("upload");Single("uploaded");}
        if(q.Contains("workflow")||q.Contains("submitted form")){Add("submitted forms");Add("form status");Single("workflow");}
        if(q.Contains("copy")||q.Contains("province")){Add("copy option");Single("copy");Single("province");}
        if(q.Contains("problem processing")){Add("problem processing");Single("processing");}
        if(q.Contains("something went wrong")){Add("something went wrong");Single("application");}
        // Phrase and single-word slots are interleaved, so the cap never starves all broad fallbacks.
        var words=Regex.Matches(q,@"\b[a-z][a-z0-9]{2,}\b").Select(m=>m.Value).Where(w=>!Stop.Contains(w)).Distinct().Take(12).ToArray();
        for(int i=0;i+1<words.Length;i++)Add(words[i]+" "+words[i+1]);
        foreach(var word in words)Single(word);
        var result=new List<string>();
        for(int i=0;i<Math.Max(phrases.Count,singles.Count);i++) {
            if(i<phrases.Count&&!result.Contains(phrases[i]))result.Add(phrases[i]);
            if(i<singles.Count&&!result.Contains(singles[i]))result.Add(singles[i]);
        }
        return result.Take(Math.Clamp(maxQueries,1,10)).ToArray();
    }
    public static int Score(string question,string rowText)
    {
        string Normalize(string value)=>Regex.Replace(value.ToLowerInvariant(),@"\b(submit|submitted|submitting|submission|submissions|upload|uploads|uploaded|uploading|tracking|tracked|track|scoring|score|forms|applications|application)\b",m=>m.Value switch {
            "submitted" or "submitting" or "submission" or "submissions"=>"submit",
            "uploads" or "uploaded" or "uploading"=>"upload",
            "tracking" or "tracked"=>"track",
            "scoring"=>"score",
            "forms" or "application" or "applications"=>"form",_=>m.Value});
        var terms=Regex.Matches(Normalize(question),@"\b[a-z][a-z0-9]{2,}\b").Select(m=>m.Value).Where(w=>!Stop.Contains(w)).Distinct();
        var row=Regex.Matches(Normalize(rowText),@"\b[a-z][a-z0-9]{2,}\b").Select(m=>m.Value).ToHashSet();
        return terms.Sum(t=>row.Contains(t)?(t is "risk" or "vouched" or "workflow" or "upload" ? 3:1):0);
    }
}
