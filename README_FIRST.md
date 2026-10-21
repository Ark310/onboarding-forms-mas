# FormsHub MAS v0.6.1

## Start the updated version
1. Press Ctrl+C in the old web/support, Portal Activity and ReadMe connector windows. Close the previous dedicated portal Chrome window. Do not delete the saved browser profile or login.
2. Extract this ZIP into Documents\FormsHub MAS, creating FormsHub_MAS_v0.6.1. Keep old versions separate.
3. Double-click Run-POC.cmd. It builds and checks the solution, starts ReadMe and Portal Activity in separate windows, and starts the web server.
4. Open http://127.0.0.1:5085 on the SAME machine. Refresh if the browser opened before the server was ready. Complete portal login/2FA in the dedicated portal browser if required.
5. Wait for Ready. Type your question, paste screenshots into the composer with Ctrl+V, or select Add images. Send submits text and images together.

Commands: /new starts another case; /help shows help; /exit ends this support session. Start chat reconnects. Closing the UI tab does not stop the server; reopen the address. Do not rerun Run-POC while its connector is still running. Use Start-Web.cmd to restart only the web process, Start-Portal.cmd for only the portal process. The portal worker reuses a valid saved session. Start-Support.cmd retains terminal mode.

## What changed
- Search clears BOTH Description and Comments text filters before every query. This prevents stale text filters being combined with a subsequent question. Other portal access restrictions remain intact.
- Query planning interleaves phrases with single-word fallbacks, including submit/submission/submitting and upload variants. Ranking normalizes common operation inflections. The six-query cap no longer excludes all single-word fallbacks.
- PII Review returns exact private substrings and approved replacement placeholders. C# reconstructs the redacted text from the original. Models no longer rewrite whole comments during redaction. The existing fidelity and privacy gates STILL validate the result.
- Technical cause, proposed workaround and confirmation wording remain intact. Unknown, overlapping or invented redaction spans block the item.
- A product-context exclusion check and stricter checker instructions prevent unrelated deployment/closure evidence being treated as a troubleshooting answer. This is a guard, not proof that any remaining match is relevant.
- At most two image-review calls or two text-review pipelines run concurrently. Inspection limit remains 30 tickets, 12 images and bounded pagination. Number of calls is not guaranteed to decrease; live latency has not been benchmarked here.
- Portal Activity reports separate search/extraction, image review and text-review timings.
- CS instructions prioritize useful guidance, label historical workarounds as unconfirmed and keep internal source IDs out of prose. KB sources are retained. The internal POC banner and structured restrictions remain.

## Acceptance tests on your machine
1. Repeat the application-submission question WITHOUT a ticket number. The known target is ticket 1042. The expected evidence is a suggested re-upload workaround conditional on possible upload corruption, not a confirmed fix. Nothing is hardcoded to this ticket or answer.
2. Repeat the Risk Score question. An unrelated internal-fields deployment or No Services Available screenshot must not be presented as its fix.
3. Use /new between these questions and reverse their order. Search results should not depend on the previous text filter.
4. Check Portal Activity for query/candidate counts, [Review] rejection reasons and [Timing] stages. If the known ticket is still missed, share these counts and the normalized KB question from the run after removing identifiers. Do not send credentials or browser profiles.

## Boundaries
Read-only portal workflow: no create/edit/delete operations were enabled. Search uses the existing verified read-only search POST; downloads remain bounded image GETs. Ticket creation remains a DRAFT saved locally, after user agreement; no portal submission integration exists.

Images: up to three, 4096 pixels per dimension and 3 MB after PNG conversion. Crop excessive images. Raw images go to the private visual reviewer; only approved observations reach CS. Typed prompts should be non-sensitive. No zero-PII guarantee: identifying spans may be missed by a model, and local regex does not reliably detect names/organizations.

This is a single-operator LOCAL INTERNAL POC at 127.0.0.1, not a hosted customer service. Existing Codex ChatGPT login is reused, with no new OpenAI API key. Plan limits still apply. Private review uses restricted temporary files with best-effort deletion, not guaranteed secure erasure. Approved conversations remain in Runs; raw portal text/images are not put there by the pipeline. Provider retention follows your account settings/terms.

## For your developers
Open FormsHub.MAS.sln in Visual Studio. Main changes: Coordinator/PortalSearchPlan.cs, Coordinator/EvidenceRelevance.cs, Coordinator/PortalEvidenceBridge.cs, Coordinator/PortalFallback.cs, PortalBrowserProbe/Model/SpanRedaction.cs, PortalBrowserProbe/Model/CodexReviewModels.cs, and Agents/CustomerSupport/instructions.txt.

New private wire message PII_SPAN_RESULT has schema 1.0, declared in SpanRedaction.Schema. It has the same version/type/correlation/sender/recipient envelope style. The adapter converts validated spans into the existing schema 1.2 PII_REVIEW_RESULT for the pipeline. KB protocol 1.0 is unchanged. No unstructured inter-agent handoff was introduced.
