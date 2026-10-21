using System.Text.RegularExpressions;
namespace FormsHub.Coordinator;
/// <summary>Additional exclusion guard, never proof of relevance. Checker must still assess the same operation/symptom.</summary>
public static class EvidenceRelevance {
    public static bool ContextCompatible(string question,string approvedThread) {
        var q=question.ToLowerInvariant();var t=approvedThread.ToLowerInvariant();
        if(Regex.IsMatch(q,@"\brisk\b|\bscoring\b")&&!Regex.IsMatch(t,@"\brisk\b|\bscoring\b"))return false;
        if(q.Contains("vouched")&&!t.Contains("vouch")&&!t.Contains("verification"))return false;
        if(Regex.IsMatch(q,@"\b(upload|uploaded|uploading|attachment)\b")&&!Regex.IsMatch(t,@"\b(upload|uploaded|uploading|file|attachment)\b"))return false;
        return true;
    }
}
