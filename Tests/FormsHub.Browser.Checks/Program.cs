using Microsoft.Playwright;
using PortalBrowserProbe.Browser;
using PortalBrowserProbe.Portal;
using PortalBrowserProbe.Contracts;
if(args.Contains("--without-browser")) return await SessionReadinessChecks.Run();
int failed=0;
void Check(string name,bool value){Console.WriteLine((value?"PASS ":"FAIL ")+name);if(!value)failed++;}
var temp=Path.Combine(Path.GetTempPath(),"AML-portal-session-check-"+Guid.NewGuid().ToString("N"));
var logins=0;
async Task ConfigureFixture(BrowserSession session,bool blank=false,bool abort=false)
{
    // Every network request is intercepted. Only invented local HTML is rendered; no real login.
    await session.Context.RouteAsync("**/*",async route=>{
        var d=RequestPolicy.Evaluate(route.Request.Method,route.Request.Url,route.Request.IsNavigationRequest);
        if(d.Verdict==RequestPolicy.Verdict.Block||abort){await route.AbortAsync("blockedbyclient");return;}
        var path=new Uri(route.Request.Url).AbsolutePath;
        string body=blank?"<html><body></body></html>":path=="/login"
            ? "<html><body><div class='login-card'><button id='fixture-login' onclick=\"localStorage.setItem('fixture_session','valid');location.href='/bugs/advanced-search'\">Synthetic sign in</button></div></body></html>"
            : "<html><body><script>if(localStorage.getItem('fixture_session')!=='valid')location.href='/login';else document.write(\"<input formcontrolname='descriptionContains'><button>Search</button>\");</script></body></html>";
        await route.FulfillAsync(new(){Status=200,ContentType="text/html",Body=body});
    });
}
try {
    await using(var session=await BrowserSession.LaunchAsync(true,null,temp)) {
        await ConfigureFixture(session);
        var reader=new PlaywrightPortalEvidenceReader(session,new ReadOnlyRequestGuard(),async()=>{
            logins++;await session.Page.Locator("#fixture-login").ClickAsync();
        });
        var first=await reader.EnsureSessionAsync(CancellationToken.None);
        Check("startup waits for authenticated search controls",first.Status==PortalLookupStatus.Success&&logins==1);
        var second=await reader.EnsureSessionAsync(CancellationToken.None);
        Check("repeated question reuses session without login",second.Status==PortalLookupStatus.Success&&logins==1);
        Check("one foreground page instead of a blank spare tab",session.Context.Pages.Count==1);
    }
    await using(var session=await BrowserSession.LaunchAsync(true,null,temp)) {
        await ConfigureFixture(session);
        var reader=new PlaywrightPortalEvidenceReader(session,new ReadOnlyRequestGuard(),()=>{logins++;return Task.CompletedTask;});
        var restored=await reader.EnsureSessionAsync(CancellationToken.None);
        Check("fresh launch restores dedicated profile session",restored.Status==PortalLookupStatus.Success&&logins==1);
    }
    await using(var session=await BrowserSession.LaunchAsync(true,null)) {
        await ConfigureFixture(session,blank:true);
        var reader=new PlaywrightPortalEvidenceReader(session,new ReadOnlyRequestGuard(),()=>Task.CompletedTask);
        var blank=await reader.EnsureSessionAsync(CancellationToken.None);
        Check("HTTP 200 blank page is not reported ready",blank.Status==PortalLookupStatus.NavigationFailure);
        Check("blank page diagnostic contains status without page content",reader.StartupDiagnostic.Contains("http=200")&&!reader.StartupDiagnostic.Contains("fixture_session"));
    }
    await using(var session=await BrowserSession.LaunchAsync(true,null)) {
        await ConfigureFixture(session,abort:true);
        var reader=new PlaywrightPortalEvidenceReader(session,new ReadOnlyRequestGuard(),()=>Task.CompletedTask);
        var rejected=await reader.EnsureSessionAsync(CancellationToken.None);
        Check("navigation failure is diagnosed before model work",rejected.Status==PortalLookupStatus.NavigationFailure&&reader.StartupDiagnostic.Contains("failed_requests="));
    }
}finally{if(Directory.Exists(temp))Directory.Delete(temp,true);}
Console.WriteLine($"{failed} failed");return failed==0?0:1;
