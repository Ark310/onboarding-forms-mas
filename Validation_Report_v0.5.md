# v0.5 validation — 2026-10-21

## Change
The existing coordinator now references PortalBrowserProbe and automatically invokes its live browser/PII/TicketChecker pipeline after unsupported KB results. All runtime data sources are live. The four logical model roles are CustomerSupport, KnowledgeBase, PiiReview and TicketChecker. Schema 1.0 is preserved; the new internal TICKET_FINDING boundary uses 1.1.

The private owner test can display PII-reviewed historical evidence through CS, labelled INTERNAL POC. This is intentionally not an externally published customer channel. External disclosure/reuse approval remains false/unknown. No claim of complete PII removal is made.

## Checks executed by Codex in this authoring environment

- .NET SDK 10.0.402, Linux: full solution Release build — PASS, zero warnings/errors.
- Coordinator KB contract/evidence checks — 16 PASS.
- ReadMe connector fixed-operation/access/error checks — 16 PASS.
- Probe local privacy/guard/pipeline suite, no browser flag — 100 checks, zero FAIL, two KNOWN GAP (person and organization name recognition in the deterministic filter).
- New workflow/bridge/private-runner checks — 27 PASS. External model dependencies use explicit stand-ins, with real production filtering, contracts, routing and subprocess wrapper code.
- Process-level coordinator checks — six PASS using a stand-in CLI and local health fixture: original supported KB route, wrong-ID rejection, no-call failure/recovery, actual portal-fallback invocation with safe retrieval failure, and API-key credential isolation. This is transport/control-flow verification, not actual model quality or live portal access.
- Regression reproduced before fix: missing fallback initially failed its tests; duplicate PII source silently approved initially failed a test. Both now pass. Duplicate checker refs, omitted checker items and unsupported applicability are rejected.

## Not executed here

- Your authenticated portal, Windows Chrome and manual 2FA. Your earlier one-ticket live probe succeeded, but that is not evidence that this new complete integrated run has already passed.
- Actual OpenAI/Codex model calls from this authoring environment; no user login was copied or used here. Claude's earlier synthetic-model results belong to v0.4 and are not re-labelled as v0.5 validation.
- Windows .cmd launcher execution, Windows ACL behavior on your server, and model behavior against actual live data. Source/build and cross-platform regression checks passed; Windows authenticated acceptance remains to run.
- The headless Chrome fixture suite (`--with-browser`) was not run here.

## Acceptance test on your machine

Close old connector/support windows, extract to its own folder and run Run-POC.cmd. Complete the one-time review ChatGPT login if prompted. Ask about a real known portal issue absent from the KB. When portal fallback begins, log in and complete 2FA once. Observe actual search -> PiiReview -> TicketChecker -> CS without ticket-by-ticket selection. Confirm the answer against the original ticket yourself before calling it accurate. Try a documented KB question too: it must avoid portal search. No-match, incomplete retrieval and privacy rejection must be reported honestly.

A failed/blocked run is evidence to fix that specific stage, not reason to replace live data with a demo. Do not upload raw diagnostics containing customer material; share the safe status and failure step first.
