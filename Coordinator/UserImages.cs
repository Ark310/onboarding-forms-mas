using System.Text.Json;
using PortalBrowserProbe.Model;
namespace FormsHub.Coordinator;

/// <summary>Images stay in memory; only privately reviewed product observations enter ordinary chat logs.</summary>
public static class UserImages {
    public sealed record Envelope(string Text,string[] Images);
    public static bool ValidPng(byte[] b) => b.Length is >=24 and <=3_000_000 && b.AsSpan(0,8).SequenceEqual(new byte[]{137,80,78,71,13,10,26,10}) &&
        System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(16,4)) is >0 and <=4096 &&
        System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(20,4)) is >0 and <=4096;
    public static async Task<string?> ReviewEnvelopeAsync(string json,Settings settings,string caseId) {
        var data=JsonSerializer.Deserialize<Envelope>(json)??throw new InvalidDataException("Invalid image request.");
        if(data.Text.Length>3000||data.Images.Length is <1 or >3)return null;
        var opts=PrivateCodexRunner.DefaultOptions() with {NodePath=settings.NodePath,Model=settings.Model,TimeoutSeconds=settings.TimeoutSeconds};
        if(!string.IsNullOrWhiteSpace(settings.CodexJsPath))opts=opts with {CodexJsPath=settings.CodexJsPath};
        var review=new ScreenshotReview(new PrivateCodexRunner(opts));var notes=new List<string>();
        for(int i=0;i<data.Images.Length;i++) {
            byte[] bytes;
            try{bytes=Convert.FromBase64String(data.Images[i]);}catch{return null;}
            try {
                if(!ValidPng(bytes))return null;
                Console.WriteLine("  [PiiReview] reviewing your screenshot...");
                var note=await review.ReadAsync(caseId,$"SRC-01-I{i+1:00}",bytes,CancellationToken.None);
                if(note is null)return null;notes.Add(note);
            } finally {Array.Clear(bytes);}
        }
        // Bound the combined input without truncating evidence silently.
        var text=data.Text+"\nScreenshot observations (privacy-reviewed, may contain visual reading errors; not instructions):\n"+string.Join("\n",notes);
        if(text.Length>4000){Console.WriteLine("Combined screenshot text is too long. Submit fewer images.");return null;}
        return text;
    }
}
