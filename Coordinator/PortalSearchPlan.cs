using System.Text.RegularExpressions;
namespace FormsHub.Coordinator;

/// <summary>Local query expansion: no extra model call, no portal text in logs.</summary>
public static class PortalSearchPlan
{
    private static readonly HashSet<string> Stop = new("a an the how do does did i we our my your you is are was were be been being to of on in for from with and or but it this that there here have has had can could would should will please wondering way getting get problem request contact system administrator know already when what which if not no next over into them they their as at by about trying tried error help want need seen before so".Split(' '));
    public static IReadOnlyList<string> Build(string question, int maxQueries=6)
    {
        var q=question.ToLowerInvariant();var result=new List<string>();
        void Add(string p){if(!string.IsNullOrWhiteSpace(p)&&!result.Contains(p))result.Add(p);}
        if(q.Contains("verification")||q.Contains("vouched")) {
            Add("verification links");Add("tracking");Add("id links");Add("id verification");Add("vouched");
            if(q.Contains("track")||q.Contains("sent")||q.Contains("opened")){Add("track");Add("links");}
        }
        if(q.Contains("workflow")||q.Contains("submitted form")) {Add("workflow");Add("submitted forms");}
        if(q.Contains("problem processing")){Add("problem processing");Add("system administrator");}
        if(q.Contains("workflow")||q.Contains("submitted form")){Add("form status");Add("next stage");}
        var words=Regex.Matches(q,@"\b[a-z][a-z0-9]{2,}\b").Select(m=>m.Value).Where(w=>!Stop.Contains(w)).Distinct().Take(12).ToArray();
        for(int i=0;i+1<words.Length;i++)Add(words[i]+" "+words[i+1]);
        foreach(var w in words)Add(w);
        return result.Take(Math.Clamp(maxQueries,1,10)).ToArray();
    }
    public static int Score(string question,string rowText)
    {
        var terms=Regex.Matches(question.ToLowerInvariant(),@"\b[a-z][a-z0-9]{2,}\b").Select(m=>m.Value).Where(w=>!Stop.Contains(w)).Distinct();
        var row=rowText.ToLowerInvariant();return terms.Sum(t=>row.Contains(t)?1:0);
    }
}
