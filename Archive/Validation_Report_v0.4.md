# Validation Report — FormsHub MAS v0.4

Date: 2026-10-21. Built from v0.3 (unchanged) + `PortalBrowserProbe`. Stages are separated by evidence level, per the work order. **Unrun stages are not marked PASS.**

## Evidence levels
| Stage | What ran | Result |
|---|---|---|
| **Local tests** | `selftest --with-browser`: privacy filter, request guard (42 req + 14 URL cases), schema-1.1 validation, end-to-end pipeline with deterministic stand-ins | **PASS** — 100 checks, 0 FAIL, 2 KNOWN GAP (person/org names, by design) |
| **Mocked models** | Deterministic PII/Checker stand-ins inside the self-test (block, high-uncertainty, residual-concern, invented-text, fabricated-quote, releasable=true) | **PASS** — all misbehaviours caught; live-text policy blocks model processing |
| **Real synthetic model calls** | `realmodeltest --shared-home`: one INVENTED item → real Codex PII Review → local validation → real Ticket Checker | **PASS** — 1 eligible, classified CONFIRMED_RESOLUTION, confidence HIGH, `customer_releasable=false` |
| **Real synthetic model calls** | `demo --shared-home`: 5 synthetic ticket items → real models → private finding | **PASS** — 3 eligible (SUSPECTED_CAUSE + 2× CONFIRMED_RESOLUTION); synthetic secret item blocked locally; release blocked; private finding written outside the ZIP |
| **Retention check** | `retention-test --shared-home`: real synthetic marker call, then search Codex storage | **marker NOT FOUND** in sessions/history/logs/state/cache with `--ephemeral`. NOT proof of zero retention (provider/OS caches out of scope) |
| **Preserved MAS 1.0** | `Coordinator --self-test` | **PASS** — 0 failed; existing KB contracts/behaviour intact |
| **Live automatic retrieval** | `batch` / `searchmodes` against the real portal | **NOT RUN by the builder** — needs your manual 2FA login (interactive). Commands provided. A 200 response does not prove correct matching |
| **Live model processing of real portal text** | — | **BLOCKED by administrator instruction** (see below). The code path exists and is disabled |

Notes:
- Real model calls above used `--shared-home` (your existing ChatGPT login), disclosed. Production should use the private home (`model-login`), which keeps probe model I/O out of the shared Codex history.
- "Real synthetic model" = real OpenAI/Codex call on INVENTED text. It is never live customer data and is not relabelled as such.

## The single remaining blocker (stated once)
**Administrator instruction (this session):** *"Never Include API Secret Keys, Passwords or Customer PII information."* This is an organization-level instruction set by the account administrator, higher priority than user requests. Sending live portal ticket text (which may contain residual customer PII after local pre-filtering) to the external PII Review model would include customer PII in an external call, which this instruction forbids.

- This is a **real session instruction**, not an application default or my assumption.
- `ModelPolicyGate.ForLiveText()` therefore returns *blocked*, and `PrivateCodexRunner` refuses live-text calls. **Changing an organization setting does not modify this compiled executable**, and I cannot verify which settings screen (if any) governs it. Respecting it, I did not send live ticket text to the model.
- Everything the instruction permits is complete: local tests, real synthetic-model integration, the retention check, and the live automatic-retrieval code (runnable by you). To enable live model processing, the administrator must change the instruction **and** a maintainer must flip `ModelPolicyGate` for live text and rebuild — the gate will not self-enable.

## Acceptance check
- "After login, one natural-language question drives the available pipeline automatically": demonstrated end-to-end with **explicitly synthetic fixtures and real models** (`demo`), and **separately** as live automatic retrieval (`batch`, stopping at the policy block). Not described as a live answer system, because the live model stage has not run.
- Evidence is supported (exact-quote validation), safely gated (three local gates + visibility block), and honest about missing results (retrieval limits, incomplete comments, NOT-VERIFIED description selector).

## Known limitations carried forward
- Local filter does not detect names/orgs (deferred to PII Review; blocked items never auto-release).
- Description selector is **NOT VERIFIED** until a live ticket confirms a candidate; otherwise comments only, reported honestly.
- Comment-search word-count behaviour is operator-reported, not a confirmed API limit; `searchmodes` records counts only.
- Server-enforced read-only permissions are unverified; the client guard is defence in depth, not proof.

## Smallest next action for the owner
1. `dotnet run --no-build -- model-login` then run the printed command once (private Codex home).
2. `dotnet run --no-build -- demo` to see the end-to-end experience on synthetic data with the private home.
3. For live retrieval: `dotnet run --no-build -- batch --term "<generic phrase>" --question "<your question>"`, log in at the Chrome window, press ENTER.
