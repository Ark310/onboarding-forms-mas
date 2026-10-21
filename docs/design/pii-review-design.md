# PII Review → Ticket Checker: Design for Approval

Date: 2026-10-21. **Status: proposal. No model processing is implemented.** `FormsHub_MAS_v0.3` is unchanged. Nothing here adds paid APIs, API keys or new services.

## 1. Existing model invocation (verified by reading MAS v0.3; nothing modified)
- **Mechanism:** `Coordinator\CodexClient.cs` starts the **OpenAI Codex CLI** through `node.exe` (`%APPDATA%\npm\node_modules\@openai\codex\bin\codex.js`) using `Process.Start`. There is no HTTP client and no SDK.
- **Authentication:** the existing **ChatGPT login** of the Codex CLI.
  - `Doctor()` requires "Logged in using ChatGPT".
  - API-key login is rejected, and `forced_login_method="chatgpt"` is set.
  - `OPENAI_API_KEY`, `CODEX_API_KEY`, `OPENAI_BASE_URL` and two other key-related variables are removed from the child process.
- **Flags:**
  - `--ask-for-approval never exec --ignore-user-config --skip-git-repo-check --sandbox read-only --ephemeral --json --model <settings.json Model>`
  - shell tool, apps and web search disabled
  - `--output-schema <file> --output-last-message <file> -`
- **Data passing:**
  - **Prompt:** sent through **stdin**, never on the command line.
  - **Result:** the final JSON is read from the `--output-last-message` file.
  - **Captured streams:** stdout (a JSONL event stream) and stderr.
- **What `Run()` persists today, under `Runs\POC-<guid>\`:**
  - the model's final JSON output
  - the **full `--json` event stream** (`*.events.jsonl`)
  - stderr (`*.diagnostic.txt`)
  - `*.attempt1` copies on retry
  - an empty `work-<guid>` folder
  - The Coordinator also writes `NNN-input.json` (conversation history) and prints replies to the console.

**Consequence:** `CodexClient.Run()` must **not** be reused unchanged for PII Review. It would write review input and output into `Runs\`.

## 2. Proposed data flow
```
[Portal, browser adapter]
  description search (operator's --term) → first result page → up to 5 distinct tickets
  per ticket: comments in observed order (verified .comment-html-content)
        │  raw HTML/text: PROCESS MEMORY ONLY
        ▼
[Stage A  Local pre-filter, deterministic C#]
  drop: attachments, images, links' targets, author/date (not extracted), labels, ticket IDs/URLs/titles
  cut: quoted email history (From:/Sent:/To:/Subject: blocks), signature blocks
  redact: emails, phones, URLs/tenant hosts, IPs, account-like numbers, credential patterns
  BLOCK item: credential/secret indicator that remains after redaction, prompt-injection text,
              text over the length bound, or a retrieval-incomplete ticket
        │  pre-filtered text + local source refs (SRC-xx; mapping kept in memory)
        ▼
[Stage B  PII Review model, Codex CLI with ChatGPT login]   ← RESIDUAL PII CAN REACH THIS MODEL
  returns PII_REVIEW_RESULT JSON (schema-validated)
        ▼
[Stage C  Local post-check, deterministic C#]
  schema valid · decision APPROVE · uncertainty not HIGH · re-run all local detectors on
  sanitized_text (any hit → BLOCK) · only allowed placeholders · no text absent from Stage A input
  (sentence-level overlap check) · length bounds
        │  approved sanitized items only
        ▼
[Stage D  Ticket Checker model, Codex CLI]
  receives ONLY approved sanitized text + the operator's question
  returns TICKET_CHECK_RESULT JSON: per-item REPORTED_ISSUE / PROPOSED_WORKAROUND /
  CONFIRMED_RESOLUTION / OTHER with quoted spans from the sanitized text
        ▼
[Stage E  Local output check → private internal finding]
  CustomerSupport receives NOTHING in this milestone.
```

## 3. Exactly which text each model receives
| Model | Receives | Never receives |
|---|---|---|
| **PII Review** | **Stage A output only:** comment text with quoted history and signatures cut and recognisable contact, credential and identifier patterns replaced by placeholders (`[EMAIL]`, `[PHONE]`, `[URL]`, `[IP]`, `[NUMBER]`, `[CREDENTIAL]`), plus a local source ref, comment position and length bound. **This text CAN still contain person names, organisation names, product or tenant nicknames, free-text addresses, and context that identifies a customer.** | Ticket IDs, URLs, titles, field values, labels, authors, dates, attachments, images, raw HTML, the browser session, credentials, any item blocked in Stage A. |
| **Ticket Checker** | Only PII-Review-APPROVED `sanitized_text` items that also passed Stage C, plus the operator's internal question. | Everything PII Review blocked, all Stage A input, all raw content. |
| **CustomerSupport** | **Nothing** in this milestone. Later, only a `ShareableFinding`, and only when visibility is verified external **and** cross-customer reuse is separately approved. | Raw or pre-filtered ticket text. |

**Description text:** the description container's selector is still unverified, so descriptions are **not extracted**. Verifying it on the live page (structure only) is a prerequisite if descriptions are wanted.

**Visibility:** no reliable per-comment internal/external marker was verified in the rendered DOM. Every item is therefore `visibility: UNKNOWN`, which blocks any customer-facing use. Retrieval continues.

## 4. Message schemas (proposed; need a MAS "1.0" compatibility decision)
Envelope as in MAS 1.0: `schema_version, message_type, case_id, request_id, sender, sender_version, recipient, payload`.
New message types: `PII_REVIEW_REQUEST`, `PII_REVIEW_RESULT`, `TICKET_CHECK_REQUEST`, `TICKET_CHECK_RESULT`. Adding them is an additive change to "1.0" or a version bump. **Your decision.**

`PII_REVIEW_RESULT.payload.items[]` (bounded):
| Field | Type / bound |
|---|---|
| `source_ref` | `^SRC-[0-9]{2}-[0-9]{2}$` |
| `decision` | `APPROVE` \| `BLOCK` |
| `sanitized_text` | string, at most 2,000 characters; required non-empty only when APPROVE |
| `redaction_categories` | array of enum: PERSON_NAME, ORG_NAME, CONTACT, ADDRESS, ACCOUNT_ID, CREDENTIAL, INFRASTRUCTURE, CUSTOMER_CONTEXT, INTERNAL_COMMERCIAL, OTHER |
| `uncertainty` | `LOW` \| `MEDIUM` \| `HIGH` (HIGH means local BLOCK) |
| `residual_concerns` | array of enum (same list), at most 10 |

`TICKET_CHECK_RESULT.payload`:
- `items[]`: `source_ref`, `classification` (REPORTED_ISSUE \| SUSPECTED_CAUSE \| PROPOSED_WORKAROUND \| CONFIRMED_RESOLUTION \| OTHER), `evidence_quote` (must be a substring of the approved sanitized text, at most 300 characters), `applies_to` (`UNKNOWN` unless stated).
- `internal_finding`: at most 1,000 characters.
- `confidence`: LOW \| MEDIUM \| HIGH.
- `customer_releasable`: `false` (constant in this milestone).

A PII Review **APPROVE is not a guarantee of anonymity.** It is one gate among three (Stage A, Stage C, and Stage E plus your review).

## 5. Keeping raw review input and output out of logs and Runs
- **A new `PrivateCodexRunner`** in the probe project, not in MAS. It uses the same Codex CLI and ChatGPT login and the same hardening flags (`--ephemeral`, `--ignore-user-config`, read-only sandbox, tools and web search off).
- **What it changes from the existing runner:**
  - Working directory and `--output-last-message` go to a **per-call folder under `%LOCALAPPDATA%\FormsHubProbe\private\<guid>`**, restricted to the current user. The folder is **deleted in `finally`**.
  - The JSONL event stream and stderr are read **into memory only** and never written. Diagnostics record the exit code, duration and validation status only.
  - The prompt goes through stdin, as now.
- **Never written anywhere:**
  - Stage A text
  - PII Review input and output
  - Ticket Checker input
  - The `Runs\` folder, console, ILogger, Windows Event Log and exception messages all stay free of this text.
- **Final internal findings** (approved sanitized text plus classifications) are written to one file in a **separate restricted folder** (not `Runs\`) for your review. The coding agent (this Claude Code session) **does not open it**. Console and batch summaries hold statuses and counts only.

**Retention the application cannot control (no zero-retention promise):**
- **OpenAI side:** text sent through Codex with a ChatGPT login is processed and may be retained by OpenAI under the terms and data controls of the ChatGPT plan or workspace used, including any training opt-out setting. The application cannot change or verify this. `--ephemeral` only affects local Codex session files.
- **Codex CLI local files (verified to exist, contents not opened):** `%USERPROFILE%\.codex` holds `sessions\` (4 files), `history.jsonl`, `logs_2.sqlite`, a `log\` folder, `thread_history_1.sqlite`, `state_5.sqlite`, `memories_1.sqlite` and others.
  - **Unverified:** whether an `--ephemeral` `exec` call adds review text to any of these, especially the log database.
  - **Check before live use:** run one synthetic PII Review call with a unique synthetic marker string, then search these files for the marker. Report only found / not found.
  - **If found:** that store becomes a documented retention location. Possible responses are a dedicated `CODEX_HOME` for the private runner with cleanup, or accepting and disclosing the risk.
- **This coding session:** the Claude Code transcript keeps everything shown in it. The design prevents ticket text from reaching it, but earlier discovery rounds already exposed some identifiers (recorded in the discovery report).
- **Memory and OS:** process memory can be paged to disk. Deleted files may remain recoverable.

## 6. Policy flag (needs a decision by the data owner)
This design **intentionally lets residual personal and customer data reach an external model** (PII Review through ChatGPT/Codex). My organisation-level instruction says never to include customer PII in my own work products, and your organisation may have similar data-processing requirements. Before implementation, please confirm that sending possibly-identifying ticket text to OpenAI under your ChatGPT plan is approved for this data. I won't treat that as approved by default.

## 7. What is implemented now vs. after approval
| Item | State |
|---|---|
| Backup of the working probe | Done: `PortalBrowserProbe_backup_20261021` |
| Request guard: explicit method/path rules, exact HTTPS origins, page allow-list | **Done.** 42 synthetic cases PASS |
| Ticket navigation exact-origin validation | **Done.** 14 synthetic cases PASS |
| Automatic five-ticket description-search batch | After approval |
| Stage A pre-filter as a blocking stage (secret, prompt-injection and length blocks) | After approval (detectors exist) |
| `PrivateCodexRunner`, PII Review, Stage C, Ticket Checker, Stage E | **After approval of this design and §6** |
| Live batch run | After the above. It needs your login with 2FA |

**Guard note for the next live run:** reference lookups (statuses, priorities, status groups), dashboards and comment previews are now **blocked**. If the ticket page fails to render without one of them, the run will report it as a blocked-request entry. Adding a rule will need your explicit approval; it won't be widened automatically.
