# FormsHub MAS: Multi-Agent Support Assistant

> A local, contract-first multi-agent support assistant for an AML/KYC onboarding-forms product. It answers from the
> product documentation first. When the docs can't answer, it searches historical support tickets through a read-only
> browser and strips personal data before any model sees the text.

![.NET](https://img.shields.io/badge/.NET-10-512bd4?logo=dotnet&logoColor=white)
![C#](https://img.shields.io/badge/C%23-ASP.NET%20Core-239120?logo=csharp&logoColor=white)
![Playwright](https://img.shields.io/badge/Playwright-.NET%20%2B%20Chrome-45ba4b?logo=playwright)
![MCP](https://img.shields.io/badge/MCP-ModelContextProtocol.AspNetCore-6b4fbb)
![Codex CLI](https://img.shields.io/badge/OpenAI-Codex%20CLI-412991?logo=openai)
![ReadMe](https://img.shields.io/badge/docs-ReadMe%20API-018ef5)
![Checks](https://img.shields.io/badge/checks-212%20passing-0a9edc)
![License](https://img.shields.io/badge/license-MIT-green)
![Built with Claude Code](https://img.shields.io/badge/Built%20with-Claude%20Code-d97757?logo=anthropic)

<!-- showcase:banner:start -->
> 🧭 Part of **Abdul Raqeeb Khatri's portfolio**: [📂 Hub](https://github.com/Ark310/portfolio) · [🌐 Site](https://portfolio.khatris.ca) · [💼 Experience](https://github.com/Ark310/experience)
<!-- showcase:banner:end -->

## Overview

**FormsHub** (a pseudonym; the product's real name is withheld for confidentiality) is the company's SaaS product for anti-money-laundering (AML/KYC) client onboarding. Applicants fill in
and submit online application forms and upload files. ID verification runs through a third-party provider. Compliance
teams then review the submitted forms through workflows, risk scoring, team permissions and form copy
options. (This summary comes from the code: the portal search planner, the agent prompts and the documentation article
slugs.) The product has public documentation on ReadMe and a separate **support portal** where years of customer
tickets hold fixes, workarounds and known enhancement requests.

To answer a support question, someone had to search both places by hand. This project automates that for one internal
operator. The operator asks a question in a small local web chat:

1. A **CustomerSupport** agent works out what is being asked and sends a sanitized request to a **KnowledgeBase**
   agent. KnowledgeBase answers *only* from documentation it actually retrieved during that run.
2. If the docs don't support an answer, the coordinator searches the **support portal** automatically, in a
   bounded and read-only way. Each ticket comment passes a local privacy filter, then a private **PII Review**
   model, then a fidelity check. A **Ticket Checker** model then classifies what the ticket actually shows: a
   confirmed resolution, a proposed workaround, a suspected cause, an enhancement request, and so on.
3. CustomerSupport writes the reply. A historical workaround is labelled as unconfirmed, and the reply never
   claims a ticket was submitted.

It is explicitly a **single-operator LOCAL INTERNAL POC** on `127.0.0.1`, not a customer-facing service. It went
through nine releases in one week (v0.2 → v0.6.1, 14–21 October 2026).

<!-- showcase:why-impact:start -->
## 💡 Why I Built It

Support answers for the product were split between the documentation site and years of old tickets in the support portal, and finding them by hand was slow. Old tickets also contain customer names and contact details that must never be pasted into an AI chat. I wanted one question box that checks the docs first, then the ticket history, and only shows ticket evidence after the personal data has been removed.

## 📈 Impact

- Replaced two manual searches with one automatic pipeline: docs first, then a bounded read-only ticket search capped at 30 tickets, 6 queries and 12 images
- Final release passes 212 automated checks: 77 workflow, 16 KB contract, 98 privacy, 16 ReadMe and 5 browser readiness
- One recorded live run reviewed 30 tickets, 178 text items and 12 images in about 520 seconds, without any write access to the portal

`9 releases in 8 days` · `212 checks` · `4 live agent roles`
<!-- showcase:why-impact:end -->

## Features

- **Six agent roles, four live.** CustomerSupport, KnowledgeBase, PiiReview and TicketChecker each run as a
  *separate, fresh* Codex CLI run with their own instructions and output schema (`Agents/`). TicketCreation and
  TicketTriage are reserved placeholders. A ticket is only ever saved as a local **draft**.
- **Contract-first hand-offs.** Agents never talk in free text. Every hand-off is a versioned JSON envelope
  (`schema_version, message_type, case_id, request_id, sender, sender_version, recipient, payload`). C# validates
  each one (`Coordinator/ContractChecks.cs`, `Gate.cs`, `PortalBrowserProbe/Contracts/V12`) and rejects wrong
  recipients, stale or mismatched IDs, extra fields and MOCK evidence.
- **Documentation evidence that has to be real.** The KB connector is an ASP.NET Core service and MCP server on
  loopback. It exposes exactly two fixed read operations, `search_kb` and `get_kb_article`. Any source URL in a KB
  answer must match a successful `get_kb_article` event from the same run. A model saying "LIVE" is not enough.
  If a turn makes no tool calls it gets one recovery attempt, then stops with `KB_TOOLS_NOT_VERIFIED`. That case is
  never reported as a documentation outage.
- **Read-only portal search** (`PortalBrowserProbe/`): Playwright with system Chrome and a dedicated, ACL-restricted
  persistent profile. The operator signs in once by hand, with 2FA, and the probe never sees the credentials.
- **A layered privacy pipeline.** It runs a local regex pre-filter, then the private model PII review, then
  exact-span redaction rebuilt in C#, then fidelity and detector re-checks, then Ticket Checker. Raw portal text never
  reaches `Runs/`, the console or the logs.
- **Screenshots.** Up to three pasted images go to a private visual reviewer. Only the product text it approves
  continues down the pipeline.
- **Credential isolation.** API-key environment variables are stripped from every child Codex process and ChatGPT
  sign-in is forced, so no OpenAI API key is involved. The ReadMe key lives in .NET User Secrets, outside the repo.
- **Local web UI** on `127.0.0.1:5085`. It uses a per-launch token and exact Origin and Host checks, and rejects
  cross-origin and token-less requests. It shows progress heartbeats during long portal lookups.
- **Honest validation reports per release.** Each report keeps local tests, stand-in models, real synthetic model
  calls and unrun live checks apart. *"Unrun stages are not marked PASS."*

## Agent roles

| Role | Sees | Produces | Notes |
|---|---|---|---|
| **CustomerSupport** | The conversation, the validated `KB_RESPONSE`, and approved `TICKET_FINDING` evidence | The reply, plus `RESPOND`, `ASK_KB` or `PREPARE_TICKET` | Owns the conversation. Never invents product behaviour, never claims a ticket was opened, and keeps internal source IDs out of the prose |
| **KnowledgeBase** | Only the one `KB_REQUEST` (no transcript) | `KB_RESPONSE`: `ANSWER_SUPPORTED`, `CLARIFICATION_REQUIRED`, `ESCALATION_REQUIRED`, `RETRIEVAL_FAILURE` or `INVALID_REQUEST` | Makes at most 4 searches and must fetch the articles it cites. Treats retrieved text as data, not instructions |
| **PiiReview** | Ticket text that has already passed the local pre-filter | `PII_SPAN_RESULT`: exact private substrings and approved placeholders | Runs in a private Codex home with no tools and no web, in an ephemeral read-only sandbox |
| **TicketChecker** | Only PII-approved, fidelity-checked text and the operator's question | `REPORTED_ISSUE`, `SUSPECTED_CAUSE`, `PROPOSED_WORKAROUND`, `CONFIRMED_RESOLUTION`, `FIX_REPORTED`, `ENHANCEMENT_REQUESTED` or `DEVELOPMENT_IN_PROGRESS` | Every classification needs an exact quote from the approved text. Unknown applicability stays `UNKNOWN` |
| TicketCreation / TicketTriage | (none) | (none) | Placeholders. No portal write integration exists |

## Privacy and PII: what is guaranteed and what isn't

**Enforced in code:**

- **Nothing raw reaches CustomerSupport.** It only gets `TICKET_FINDING` records (schema 1.2) that passed every gate,
  marked `customer_releasable=false` and labelled INTERNAL POC.
- **The local pre-filter runs first** (`Privacy/LocalPrivacyFilter.cs`, `Pipeline/LocalPrefilter.cs`). It drops
  attachments, ticket IDs, URLs, titles, authors and dates. It cuts quoted e-mail history and signature blocks, and
  it replaces e-mails, phone numbers, URLs and tenant hosts, IP addresses, account-like numbers and credential
  patterns with placeholders. An item is blocked outright if a credential indicator survives, if it contains
  prompt-injection text, if it is too long, or if its ticket was retrieved incompletely.
- **Redaction is exact-span** (v0.6.1, `Model/SpanRedaction.cs`). The model only returns *which* substrings are
  private and *which* approved placeholder replaces each one. C# rebuilds the text from the original, so a model
  never rewrites a comment. The item is blocked if a span is unknown, overlapping or invented, or if a placeholder
  isn't on the approved list.
- **Results are re-checked after review.** The schema must be valid. The decision must be `APPROVE` with `LOW`
  uncertainty and no residual concerns. Every local detector runs again on the output, and a fidelity check proves
  that only redactions changed. Any failure blocks that item, not the whole batch.
- **Raw text is kept off disk.** Private model calls run in a per-call folder under `%LOCALAPPDATA%` that is
  restricted to the current user and deleted in `finally`. The JSONL event stream is read into memory and never
  written. `Runs/` holds only approved conversation hand-offs.
- **The portal session is read-only, deny by default** (`Browser/RequestPolicy.cs`, `ReadOnlyRequestGuard.cs`).
  Requests must go to exact HTTPS origins and match explicit (method, anchored path) rules for login, advanced
  search, the ticket record and its comments. Create, edit, delete, comment, SQL and dynamic-query endpoints are
  blocked, and so are dashboards and arbitrary GETs. A blocked request that breaks the page is reported, never
  silently allowed. There are 42 request cases and 14 URL cases in the self-tests.

**Explicitly *not* guaranteed** (the project's own reports say so):

- **No zero-PII guarantee.** The model's span review is probabilistic. The local filter does not reliably catch
  person or organisation names: there are two documented `KNOWN GAP` checks.
- **Residual personal data can reach the PII Review model.** That is the model's job. The data owner approved this
  before any live use (see [`docs/design/pii-review-design.md`](docs/design/pii-review-design.md), §6).
- **No zero-retention guarantee.** Provider retention follows the ChatGPT plan's terms. A retention-marker test
  found no synthetic marker in local Codex storage when `--ephemeral` was used, but that does not prove nothing is
  retained. Deleting a temp file is not secure erasure.

## How the portal search works

The support portal is the company's ticketing system, which this repo refers to generically as `support.contoso.example`.

1. **Plan the queries** (`Coordinator/PortalSearchPlan.cs`). There is no extra model call here. The planner
   expands the normalized question into short phrases and single-word fallbacks, such as *submitting application*,
   *submission*, *upload* and *risk score*. Phrases and single words are interleaved so the 6-query cap never cuts
   off every broad fallback. Word forms are normalized for ranking (submit/submitted/submission and so on).
2. **Search the way the UI does.** The probe drives the portal's own advanced search over descriptions and
   comments. Both text filters are cleared before every query (v0.6.1) so a stale filter can't combine with the
   next question.
3. **Rank and bound the results.** Rows are ranked by overlap with the question, and the search stops at
   **30 tickets, 6 queries, 3 pages per query and 12 images**. All limits are set in `settings.json`.
4. **Extract** each ticket's description and comments using verified selectors. Inline images go to the private
   visual reviewer (at most two image reviews and two text reviews run at once).
5. **Filter, review, classify.** This is the privacy pipeline above. A product-context check stops unrelated
   history, such as a deployment note about a different feature, from being offered as a fix.
6. **Hand off.** Only approved findings go to CustomerSupport, grouped per anonymous ticket (`SRC-xx`) so facts from
   different tickets are never merged.

One recorded live run inspected 30 tickets, 178 text items and 12 images in about 520 seconds. Forty-three items were
blocked by the fidelity check. That run is what led to the switch to exact-span redaction in v0.6.1.

## Architecture

```mermaid
flowchart LR
  UI["Local web chat<br/>127.0.0.1:5085<br/>token + Origin/Host checks"] --> CO["Coordinator (C#)<br/>routing + contract validation"]
  CO -- "Codex CLI run" --> CS["CustomerSupport"]
  CO -- "Codex CLI run" --> KB["KnowledgeBase"]
  KB -- "MCP: search_kb / get_kb_article" --> CN["KB Connector<br/>ASP.NET Core 127.0.0.1:5080"]
  CN -- "fixed read-only calls" --> RM[("Product docs<br/>ReadMe API")]
  CO -- "named pipe (current user only)<br/>only when KB is unsupported" --> PW["Portal worker<br/>PortalBrowserProbe"]
  PW -- "Playwright, read-only guard" --> SP[("Support portal")]
  PW --> LF["Local pre-filter"] --> PII["PiiReview<br/>(private Codex home)"] --> FC["Span rebuild +<br/>fidelity checks"] --> TC["TicketChecker"]
  TC -- "TICKET_FINDING 1.2" --> CO
```

```
Agents/                 instructions + output schema per role
Connector/              ReadMe KB connector (ASP.NET Core + MCP) and its 16 checks
Coordinator/            console + local web UI, Codex runner, routing, gates, portal bridge
PortalBrowserProbe/     Playwright worker: guard, extraction, privacy filter, private review models, self-tests
Shared/Protocol/        Agent protocol 1.0 + schemas (TICKET_FINDING 1.2, IMAGE_REVIEW_RESULT 1.2)
Tests/                  workflow + browser-readiness check suites, synthetic fixtures, Python process-level check
docs/                   PII review design, Claude Code work order
Archive/, Validation_Report_v0.6.1.md, PATCH_v0.3.*.txt   per-release evidence, kept as shipped
```

## Getting Started

**Requirements:** Windows, the [.NET 10 SDK](https://dotnet.microsoft.com/), Node.js with the official Codex CLI
(`npm i -g @openai/codex`) signed in with ChatGPT, Google Chrome, a ReadMe API key for the documentation project, and
an account on the support portal.

```powershell
git clone https://github.com/Ark310/onboarding-forms-mas.git
cd onboarding-forms-mas

# one-time: store the ReadMe key in .NET User Secrets (never in the repo)
dotnet user-secrets set "ReadMe:ApiKey" "YOUR_README_API_KEY_HERE" --project Connector\src\FormsHub.KbConnector.Web

# build + run every local check (no model calls)
.\Build.cmd

# start everything: connector, portal worker window, web UI
.\Run-POC.cmd          # then open http://127.0.0.1:5085
```

Individual pieces are started by `Start-Connector.cmd`, `Start-Portal.cmd`, `Start-Web.cmd` and `Start-Support.cmd`
(terminal mode), and `Start-Private-Login.cmd` does the one-time ChatGPT sign-in for the private review home.
`README_FIRST.md` is the operator guide that shipped with v0.6.1.

**Checks:**

```powershell
dotnet run --project Coordinator\FormsHub.Coordinator.csproj -c Release -- --self-test   # KB contract checks
dotnet run --project Tests\FormsHub.Workflow.Checks -c Release                         # workflow suite
dotnet run --project PortalBrowserProbe -c Release -- selftest                           # privacy + guard suite
python Tests\check_automatic_routing.py --dotnet dotnet   # process-level, uses a stand-in Codex CLI
```

## Configuration

| Where | What |
|---|---|
| `settings.json` | `Model` (the Codex model), `TimeoutSeconds`, `PortalMaxTickets` (30), `PortalMaxQueries` (6), `PortalPagesPerQuery` (3), `PortalMaxImages` (12) |
| .NET User Secrets (`formshub-kb-connector-local-v010`) | `ReadMe:ApiKey`, set to `YOUR_README_API_KEY_HERE` |
| `Connector/.../appsettings.json` | ReadMe API generation and version. No secrets |
| `PortalBrowserProbe/Browser/RequestPolicy.cs` | The portal and API origins (`https://support.contoso.example`, `https://support-api.contoso.example`) and the allow-listed paths |

Runtime output that is never committed: `Runs/` (per-case hand-offs), the Chrome profile under
`%LOCALAPPDATA%\FormsHubMAS\PortalBrowser`, and the private Codex home under `%LOCALAPPDATA%\FormsHubProbe`.

## Project Journey / Version History

| Version | Date | What changed |
|---|---|---|
| Protocol 1.0 | 14 Oct | The project started as **ChatGPT Workspace Agents**, with no code. This version wrote down the message protocol, the JSON Schema, builder prompts and a manual continuity test script, which involved copy-pasting JSON between agents by hand. |
| v0.2 | 19 Oct | The first git commit (tag `kb-baseline-v0.2`). The earlier C# ReadMe connector (v0.1, which needed a tunnel) was turned into a **local Codex** edition: a loopback MCP server, so no public tunnel and no API key. |
| v0.3 → v0.3.2 | 19 Oct | The first real MAS: a C# coordinator routes CustomerSupport → KB → CustomerSupport automatically. **v0.3.1:** the schema converter treated the JSON property `title` as metadata and deleted it, which caused an HTTP 400. **v0.3.2:** a KB turn with no tool calls claimed the tools were unavailable, so tool evidence is now verified and recovery is bounded. |
| Portal discovery | 20–21 Oct | A read-only study of the support portal. It produced the standalone PortalBrowserProbe and the [PII review design](docs/design/pii-review-design.md), which was put to the data owner for approval before any model saw ticket text. |
| v0.4 | 21 Oct | Built by Claude Code from a [written work order](docs/ai-workflow/claude-work-order-v0.4.md). It added the private Codex runner, PII Review and Ticket Checker, schema 1.1 and a retention test. Live text to models was still blocked by a policy gate. |
| v0.5 / v0.5.1 | 21 Oct | Automatic portal fallback after an unsupported KB answer, four live roles, full KB answers instead of a shortened rewrite, and a persistent portal profile. |
| v0.5.2 | 21 Oct | A live run missed two known tickets, which **exposed seven retrieval defects**: a weak search phrase, no ranking, only confirmed resolutions being forwarded, images never read, a miscounted comment total, an out-of-date selector and oversized items being dropped. |
| v0.5.3 | 21 Oct | The local web UI with token, Origin and Host checks, and a portal worker lock. |
| v0.6.0 | 21 Oct | `SUSPECTED_CAUSE` findings handed to CustomerSupport, progress heartbeats, and block reasons that don't reveal content. |
| v0.6.1 | 21 Oct | Exact-span redaction, both search filters cleared before each query, word-variant fallbacks, a product-context exclusion and bounded concurrency. **212 checks pass.** |

**What didn't work, and what changed because of it:**
- Letting the PII model rewrite whole comments caused many fidelity failures, so the model now picks spans instead.
- Relying on the model to *say* it used the docs tool was unreliable, so event-level evidence checks were added.
- First-page, unranked search missed known tickets, so query planning and ranking were added.

**Still open:** live acceptance testing, such as whether a normal question retrieves the known target ticket. The
v0.6.1 report lists it as *not claimed*.

History note: v0.2 is the project's real git commit. Every other commit was rebuilt from the shipped release zips
and version folders, dated by when each release was packaged. The portfolio files were added on 17 Nov 2026.

## 🤖 Built with AI

This project was designed and run by one engineer, who directed AI coding agents through written work orders and
then accepted or rejected what came back based on the evidence.

- **Codex** (OpenAI, through the official CLI) wrote most releases. The validation reports record its builds, for
  example *".NET SDK 10.0.402, Linux: full solution Release build: PASS"*. Codex is also the runtime that runs each
  agent role.
- **Claude Code** built v0.4 (merging the portal probe into the MAS) from the work order in
  [`docs/ai-workflow/`](docs/ai-workflow/claude-work-order-v0.4.md), and wrote the PII review design.
- **Every release came with an evidence report** (`Archive/`, `Validation_Report_v0.6.1.md`). Each report kept local
  tests, stand-in models, real synthetic model calls and unrun live checks apart, and never marked an unrun stage as
  PASS.
- **Numbers:** 14 commits from the build period (plus 2 portfolio commits), 9 releases in 8 days, and 212 automated checks in the final release (77 workflow, 16 KB
  contract, 98 privacy, 16 ReadMe and 5 browser-readiness). The Claude Code and Codex session logs stayed on the
  workstation where the project was built, so there are no session counts here.

Designed and built by Abdul Raqeeb Khatri, with Claude Code and Codex as AI pair-programmers.

## License

[MIT](LICENSE) © 2026 Abdul Raqeeb Khatri

<!-- showcase:footer:start -->
---

<p align="center"><a href="https://github.com/Ark310/portfolio">← Back to the portfolio hub</a> · <a href="https://portfolio.khatris.ca">Interactive site</a> · <a href="https://github.com/Ark310/experience">Experience</a></p>

**Related projects:** [Enterprise Knowledge Platform](https://github.com/Ark310/enterprise-knowledge-platform) · [Knowledge Base Assistant](https://github.com/Ark310/knowledge-base-assistant) · [Confluence to Guide Converter](https://github.com/Ark310/confluence-to-guide-converter)
<!-- showcase:footer:end -->
