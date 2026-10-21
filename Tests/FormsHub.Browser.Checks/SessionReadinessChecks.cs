using System.Reflection;
using Microsoft.Playwright;
using PortalBrowserProbe.Browser;
using PortalBrowserProbe.Portal;
using PortalBrowserProbe.Contracts;

// The external browser transport is a stand-in; the real reader's readiness/login loop is exercised.
public static class SessionReadinessChecks
{
    public static async Task<int> Run()
    {
        int failed=0;
        void Check(string name,bool ok){Console.WriteLine((ok?"PASS ":"FAIL ")+name);if(!ok)failed++;}
        var state=new PageState();
        var page=DispatchProxy.Create<IPage,PageProxy>();((PageProxy)(object)page).State=state;
        var session=(BrowserSession)Activator.CreateInstance(typeof(BrowserSession),true)!;
        typeof(BrowserSession).GetProperty("Page")!.SetValue(session,page);
        int logins=0;
        var reader=new PlaywrightPortalEvidenceReader(session,new ReadOnlyRequestGuard(),()=>{
            logins++;state.Authenticated=true;state.Url="https://support.contoso.example/dashboard/dynamic";return Task.CompletedTask;
        });
        var first=await reader.EnsureSessionAsync(CancellationToken.None);
        Check("real readiness loop waits for login then search form",first.Status==PortalLookupStatus.Success&&logins==1);
        var again=await reader.EnsureSessionAsync(CancellationToken.None);
        Check("valid existing session skips login callback",again.Status==PortalLookupStatus.Success&&logins==1);
        state.Authenticated=false;
        var expired=await reader.EnsureSessionAsync(CancellationToken.None);
        Check("expired session can log in again",expired.Status==PortalLookupStatus.Success&&logins==2);
        state.NavigationFails=true;
        var failure=await reader.EnsureSessionAsync(CancellationToken.None);
        Check("navigation failure is explicit without raw exception",failure.Status==PortalLookupStatus.NavigationFailure&&!reader.StartupDiagnostic.Contains("PRIVATE_SENTINEL"));
        state.NavigationFails=false;state.Blank=true;
        var blank=await reader.EnsureSessionAsync(CancellationToken.None);
        Check("blank HTTP document fails readiness instead of starting chat",blank.Status==PortalLookupStatus.NavigationFailure);
        Console.WriteLine($"{failed} failed");return failed==0?0:1;
    }
}
public class PageState { public bool Authenticated; public bool Blank; public bool NavigationFails; public string Url="about:blank"; }
public class PageProxy:DispatchProxy
{
    public PageState State=new();
    protected override object? Invoke(MethodInfo? method,object?[]? args)
    {
        switch(method!.Name) {
            case "get_Url":return State.Url;
            case "get_IsClosed":return false;
            case "GotoAsync":
                if(State.NavigationFails)throw new PlaywrightException("PRIVATE_SENTINEL");
                State.Url=State.Authenticated?"https://support.contoso.example/bugs/advanced-search":"https://support.contoso.example/login";
                return Task.FromResult<IResponse?>(null);
            case "BringToFrontAsync":return Task.CompletedTask;
            case "Locator":
                var locator=DispatchProxy.Create<ILocator,LocatorProxy>();
                var proxy=(LocatorProxy)(object)locator;proxy.State=State;proxy.Selector=(string)args![0]!;return locator;
            default:throw new NotSupportedException(method.Name);
        }
    }
}
public class LocatorProxy:DispatchProxy
{
    public PageState State=new();public string Selector="";
    protected override object? Invoke(MethodInfo? method,object?[]? args)=>method!.Name=="IsVisibleAsync"
        ? Task.FromResult(!State.Blank&&(Selector==".login-card"?!State.Authenticated:State.Authenticated))
        : throw new NotSupportedException(method.Name);
}
