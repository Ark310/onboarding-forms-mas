# Legacy standalone probe commands

For the integrated v0.5.3 live MAS, use the root README_FIRST.md and Run-POC.cmd. The legacy standalone probe gate and demo commands below do not control the integrated owner-authorized workflow.

> These are historical standalone-probe instructions. For the integrated v0.5.1 live MAS, use ../README_FIRST.md and Run-POC.cmd. The integrated adapter now prepares a persistent portal login before chat; the standalone probe still has its older defaults.

# PortalBrowserProbe

A bounded feasibility probe for a **temporary**, browser-assisted FormsHub portal adapter.
- It is separate from `FormsHub_MAS_v0.3` and not wired into it.
- It does not reimplement the portal's encryption protocol.
- It makes no AI or model calls.

## Requirements (verified on this machine 2026-10-20)
- Windows Server 2019. Playwright's documentation lists Windows Server 2019 or later as supported.
- .NET SDK 10.0.x. Target `net10.0`.
- **Google Chrome installed system-wide.** The probe uses `Channel = "chrome"`, so it needs no Playwright browser download and no `pwsh`.
- NuGet access for the first restore (`Microsoft.Playwright` 1.63.0).

## Commands (Windows PowerShell 5.1)
```powershell
Set-Location "C:\Users\Administrator\Documents\FormsHub MAS\PortalDiscovery\PortalBrowserProbe"
dotnet restore
dotnet build -c Debug

# Synthetic privacy checks (no browser, no portal)
dotnet run --no-build -- selftest

# Synthetic checks + headless Chrome against a SYNTHETIC page (no portal contact)
dotnet run --no-build -- selftest --with-browser

# Live, bounded: visible Chrome, manual login with 2FA, ONE search, ONE result you authorise
dotnet run --no-build -- live --field comments      # or: --field description
```
Run `live` in your own interactive PowerShell window, because it waits for keyboard input.

Outputs go to `Output\`:
- `selftest-results.json` (synthetic data only)
- `probe-result-<utc>.json` (sanitized structural evidence only)

## Layout
| Folder | Responsibility |
|---|---|
| `Contracts/` | `IPortalEvidenceReader` plus typed requests and results. No Playwright types. |
| `Browser/` | Chrome session with a temporary profile; client-side read-only request guard. |
| `Portal/` | Verified selectors and bounded navigation (`PlaywrightPortalEvidenceReader`). |
| `Extraction/` | Captures verified elements in memory; builds allow-listed evidence. |
| `Privacy/` | Local detectors and a test-only redactor. |
| `Validation/` | Allow-list and canary checks on output. |
| `SelfTest/` | Synthetic fixtures and checks. |

## What the probe never does
- Reads the login form.
- Persists or exports cookies, tokens or storage.
- Takes screenshots, traces, video or HAR files.
- Downloads anything.
- Clicks ticket controls.
- Calls SQL or dynamic-query endpoints.
- Prints ticket IDs, URLs, titles, free text or exception messages.
