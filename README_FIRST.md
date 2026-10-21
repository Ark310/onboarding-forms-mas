# FormsHub MAS v0.5.2 — live internal POC

This is a complete source package. Keep v0.5.1 as your rollback; extract this ZIP into Documents\FormsHub MAS as a separate FormsHub_MAS_v0.5.2 folder. Do not overlay it onto the old folder.

## Start from a clean run

1. In the old support chat, type `/exit`.
2. In the old ReadMe connector window, press Ctrl+C. Close the old POC Chrome window and any old Portal Activity window. Do not terminate unrelated Chrome or dotnet processes.
3. Extract this ZIP into `C:\Users\Administrator\Documents\FormsHub MAS`.
4. Open PowerShell and paste:

```powershell
Set-Location 'C:\Users\Administrator\Documents\FormsHub MAS\FormsHub_MAS_v0.5.2'
.\Run-POC.cmd
```

5. The launcher builds the solution and runs checks. It reuses your existing ReadMe user secret and private Codex ChatGPT login. No new key needs to be pasted. If the private login has expired, follow the sign-in window.
6. Two additional command windows open: **KB Connector** and **Portal Activity**. Portal Activity opens the dedicated Chrome profile. Log in/complete 2FA there if needed. Wait for `Portal worker READY`. The support chat then starts. Leave both activity windows open.
7. Use `/new` between independent test cases. Use `/exit` to stop chat. Portal Activity stays open for another chat session; Ctrl+C in that window stops the adapter and its owned browser.

If startup says port 5080 is occupied, the old ReadMe connector is still running. Stop that specific window and try again. If the portal worker cannot start, close the previous POC portal window and its dedicated browser, then run `Start-Portal.cmd`. `Start-Support.cmd` reconnects to a running v0.5.2 portal worker. A valid browser session is reused, but expired sessions still require manual authentication.

Open `FormsHub.MAS.sln` in Visual Studio to edit. `Build.cmd` rebuilds and checks the code. For this prototype, the command launcher is the simplest way to start all processes in the right order.

## What changed and why

- **Query selection:** the old heuristic often reduced a detailed question to generic terms such as `form`, or took the first two long words. The new deterministic planner uses feature/error phrases, context and short fallback variants. It adds no search-planning model call.
- **Search coverage:** both description and comment searches, up to 6 phrases, 3 pages per search, deduplicated candidates, local relevance ranking, up to 30 ticket inspections. These are bounds, not an exhaustive portal scan. Keywords inside an image are not searchable through the portal text search; context must retrieve the ticket first.
- **Ticket interpretation:** requested enhancements, explicit development in progress, developer-reported fixes, verified resolutions and proposed workarounds remain distinct. Exact supporting quotes and source kinds cross the structured boundary. An open ticket does not imply work has started. A reported fix does not prove deployment to the current user's environment.
- **Thread context:** screenshot observations, description and comments retain the same anonymous ticket prefix. Up to four whole tickets are packed into bounded model batches. No borrowing a resolution from a different ticket.
- **Descriptions:** reads the frontend's actual `bg_long_desc` control where present. Fixes the empty `InnerText` check that excluded textareas containing a value.
- **Images:** reads rendered inline raster images, up to 3 per ticket and 12 per lookup; uses original pixel resolution where available, otherwise reports displayed-resolution fallback. The known attachment-read GET is enabled only in image mode; the response must contain raster image bytes. No attachment Save/Download button is clicked and no write endpoint is added. Identical images reuse the review within that lookup.
- **Comment completeness:** the portal counts file posts too. The adapter checks rendered post cards when text-comment count alone does not match, instead of automatically excluding image-bearing tickets. Unverifiable completeness is still reported and withheld.
- **Long comments:** local filtering runs on the whole item first, then text up to 20,000 filtered characters can be split into bounded sections. Items above that bound, oversized tickets and blocked content are reported as coverage limits.
- **Windows:** portal login, retrieval and private review progress now live in a separate Portal Activity process. The chat receives structured, reviewed findings over a same-user local named pipe. No public tunnel or listening HTTP port is needed for the portal adapter.
- **KB presentation:** v0.5.1 full steps, limitations and deduplicated sources are preserved.

## Settings and efficiency

Edit `settings.json` before launching:

| Setting | Default | Hard bound |
|---|---:|---:|
| PortalMaxTickets | 30 | 1–90 |
| PortalMaxQueries | 6 | 1–10 |
| PortalPagesPerQuery | 3 | 1–5 |
| PortalMaxImages | 12 | 0–30 |

Start with the defaults. Raising every limit increases retrieval time and ChatGPT usage. Ranking, deduplication, whole-ticket batching and duplicate-image reuse reduce repeated work; speed has not been benchmarked against your live portal. A lookup has a ten-minute budget. Timeout is a retrieval failure, never evidence that no ticket exists.

Search progress shows query index, field, row count, distinct candidates, inspected tickets and image counts without printing raw ticket content. A partial search or extraction/review failure must remain visible in the answer's limitations.

## Repeat the two acceptance cases

Use `/new`, then:

> Can we track ID verification links sent to customers, including whether they have been opened or used and who sent them?

Pass: the known enhancement is found and described accurately. If the record only requests it, the answer says requested—not “being built.” If the search misses it, save the content-free Portal Activity output plus the support response; do not treat that as a passed test.

Use `/new`, then:

> On Submitted Forms, moving a form to the next workflow shows “There was a problem processing your request, please contact system administrator.” Has this happened before, and is a fix recorded?

Pass: a relevant screenshot is read, correlated with its own ticket's fix comment, and the answer distinguishes a development-reported fix from a confirmed deployment/current-user resolution. No fabricated repair instructions.

Also retest the normal “add team and permissions” KB question: it should retain full steps and sources and avoid unnecessary portal lookup.

## Contracts and privacy

KB/CS protocol 1.0 remains unchanged. The portal PII/checker and ticket-finding contracts are version **1.2**. `Shared/Protocol/Ticket_Finding_Schema_v1.2.json` documents the final boundary. `PortalBrowserProbe/Contracts/V12` contains the strict review validators. The old 1.1 contract is not silently relabelled as compatible.

The runtime remains a private, owner-authorized internal POC. Raw portal text and images may reach the private OpenAI PII-review stages through the existing Codex ChatGPT login. TicketChecker and CS receive only reviewed text. This is not a guarantee of perfect anonymization. Names/organization detection is model-dependent; regex alone cannot guarantee removal. Model-reported classification and visual reading also require live quality evaluation.

No ticket creation, edit, deletion, comment posting, seen/flag marking, SQL execution or dynamic-query endpoint is enabled. Search POST and authentication operations remain the explicit exceptions to GET-only reading. Client-side guarding is not a substitute for server-enforced read-only credentials.

Raw content is not written to ordinary Runs logs. Image input and model output use restricted temporary files; cleanup is best effort, not secure erasure. The dedicated persistent Chrome profile retains authentication and may retain browsing data. OpenAI retention follows the account/service settings; this package does not promise zero retention. Reviewed internal findings can be saved outside the source folder and reviewed support handoffs remain in Runs. Do not share those files or your browser/Codex profile in a source ZIP.

## Verification status

See `Validation_Report_v0.5.2.md`. Local checks use synthetic fixtures; the application runtime uses the live KB and portal. No real portal login or new real model calls were performed in this build environment. Your two live acceptance cases are pending, not claimed passed.
