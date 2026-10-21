# FormsHub MAS v0.4 — Portal ticket-evidence pipeline

v0.4 = v0.3 (unchanged) **plus** the `PortalBrowserProbe` project, which adds browser-assisted portal
retrieval and a PII Review → Ticket Checker evidence pipeline. The existing KB flow and schema 1.0 are
untouched. New stages use schema 1.1. **Live model processing of real portal text is blocked by an
administrator instruction** (see `Validation_Report_v0.4.md` §Blocker); everything else runs.

## Requirements (verified on this machine)
- Windows Server 2019, .NET SDK 10, Google Chrome installed (probe uses `Channel="chrome"`, no browser download).
- Node.js + the OpenAI Codex CLI logged in with ChatGPT (`node ...\codex.js login status` → "Logged in using ChatGPT").
- No paid APIs, API keys, hosting or tunnels.

## Build
```powershell
Set-Location "C:\Users\Administrator\Documents\FormsHub MAS\FormsHub_MAS_v0.4"
dotnet restore FormsHub.MAS.sln
dotnet build FormsHub.MAS.sln -c Debug
```

## Run — no portal, no model (safe to run anytime)
```powershell
Set-Location "C:\Users\Administrator\Documents\FormsHub MAS\FormsHub_MAS_v0.4\PortalBrowserProbe"
dotnet run --no-build -- selftest --with-browser      # 100 local checks (privacy, guard, pipeline)
```

## Run — real model on SYNTHETIC text (no portal; needs Codex login)
```powershell
# One-time: log a PRIVATE Codex home (keeps probe model I/O out of the shared history):
dotnet run --no-build -- model-login        # prints the exact login command to run once
dotnet run --no-build -- doctor             # confirms the private home is logged in

# Real Codex PII Review + Ticket Checker over invented text:
dotnet run --no-build -- realmodeltest      # one invented item, full validation
dotnet run --no-build -- demo               # end-to-end on synthetic fixtures; writes a private finding
dotnet run --no-build -- retention-test     # sends a synthetic marker; searches Codex storage for it
```
Until the private home is logged in, append `--shared-home` to reuse your existing ChatGPT login
(disclosed; this writes Codex session/history into the shared `%USERPROFILE%\.codex`).

## Run — live portal (needs your manual 2FA login; interactive)
```powershell
# Comment-search behaviour (counts only; 1/2/3 words). Use generic product terms, never customer names:
dotnet run --no-build -- searchmodes --w1 "export" --w2 "export mapping" --w3 "form level mapping"

# Automatic batch: description search + up to 5 distinct tickets through the full pipeline.
# Live text -> model stage is policy-blocked, so this reports retrieval + local filtering + a model block.
dotnet run --no-build -- batch --term "form mapping" --question "How was the mapping issue resolved?" --comment-phrase "form level mapping"
```
A Chrome window opens on the login page; log in yourself (2FA), then press ENTER in the console. The
probe never reads the login form, takes no screenshots/traces, downloads nothing, and prints only
statuses, counts and sanitized step names.

## What is where
- `PortalBrowserProbe/Browser` — Chrome session + deny-by-default request guard (`RequestPolicy`).
- `PortalBrowserProbe/Portal` — verified selectors + bounded navigation + batch retrieval.
- `PortalBrowserProbe/Pipeline` — Stage A pre-filter, output checks, `EvidencePipeline`.
- `PortalBrowserProbe/Contracts/V11` — schema 1.1 contracts + strict validator (1.0 untouched in `Shared/Protocol`).
- `PortalBrowserProbe/Model` — `PrivateCodexRunner`, Codex-backed stages, `ModelPolicyGate`, retention test.
- `PortalBrowserProbe/Demo` — synthetic fixtures + orchestrator (real models on synthetic data).
- `PortalBrowserProbe/SelfTest` — local + synthetic end-to-end tests.

## Privacy & safety invariants
- Raw ticket text, IDs, URLs, credentials and attachments never reach the console, Runs, diagnostics or the ZIP.
- Secrets / uncertain privacy block the **item**, not the batch. Names/orgs are a known local-filter gap, deferred to PII Review.
- PII Review APPROVE is not a guarantee of anonymity; Stage C (fidelity + detector re-scan) and exact-quote validation also gate.
- Visibility is UNKNOWN (no verified DOM flag) ⇒ `customer_releasable=false` always. CustomerSupport is disconnected.
- The private tester finding (sanitized text) is written OUTSIDE the repo/ZIP and labelled internal, not customer-shareable.
```
```
