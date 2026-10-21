# FormsHub MAS v0.5.3 — local web chat

## Start here
1. In all OLD support, Portal Activity and ReadMe connector windows, press Ctrl+C. Close the old dedicated portal Chrome window. Do not delete your login profile.
2. Extract this ZIP into Documents\FormsHub MAS. It creates FormsHub_MAS_v0.5.3. Keep older versions separate.
3. Double-click Run-POC.cmd. It builds/checks the solution, starts the connector and Portal Activity separately, and starts the web chat.
4. Open http://127.0.0.1:5085 in Chrome on the SAME machine. If the browser opened before the server, refresh it.
5. Complete portal login/2FA in the separate portal browser when requested. Wait for Ready in web chat.
6. Ask a question. Paste a screenshot into the text box using Ctrl+V, or click Add images. Send question submits text and images together.

Commands: /new starts a fresh case; /help shows help; /exit ends the support session. Start chat reconnects without restarting the portal. Closing a browser tab does not stop the local server; reopen the address to return. To reopen only the UI use the address, not Run-POC.cmd. Stop the web server with Ctrl+C in its window. To restart it use Start-Web.cmd while the connector and portal remain open. Start-Support.cmd retains the original terminal mode.

Single local operator, one shared chat session. Not a hosted or multi-user service. Bound to 127.0.0.1 only. No extra OpenAI API key is introduced; existing Codex ChatGPT login and plan limits apply. No guarantee of zero model-provider retention. Approved product observations and normal conversation are saved in Runs; raw uploaded image bytes are not saved by the web application. The private reviewer uses restricted temporary files with best-effort deletion. Screenshots may contain PII; private review is not a mathematical guarantee of removal.

Images: up to three; PNG/JPEG/WebP accepted by the browser and converted to PNG, maximum 4096 pixels per dimension and 3 MB PNG each. Oversize images must be cropped manually to avoid silently destroying error text. Images go through private visual PII review; only approved product observations reach CS. Rejected image review blocks that message. Raw images never reach KB or TicketChecker. No image attachments are submitted to the portal. Keep typed questions non-sensitive.

## Changes
- Web composer with clipboard images, file selection, previews/removal, session commands and readiness state.
- Same-user portal-worker ownership lock prevents a second launch binding the pipe or opening the same profile. Reuse existing worker rather than killing other processes.
- Broader verification-link queries including tracking and id links; current rendered category/status fields join the reviewed ticket context.
- New/assigned enhancement requests must not be described as development underway.
- ReadMe and KB behavior retained; portal operations remain guarded read-only workflow operations.

## Required live acceptance checks
Ask the original ID link tracking question WITHOUT a ticket number. Confirm the search retrieves the relevant enhancement; expect recorded request / New, not underway. This package has not been authenticated to your live portal here. If missed, provide the Portal Activity counts/limitations (no raw customer text) so the exact remaining search or extraction stage can be identified. The displayed status selectors are grounded in the published frontend but still need this live check.
Test screenshot-only error context with a cropped synthetic product screenshot. Test /new, /exit, Start chat, and close/reopen the browser tab. Portal login should remain valid until the portal expires it.

## Visual Studio
Open FormsHub.MAS.sln. Coordinator supports --web; settings.json and existing ReadMe user secrets remain the configuration sources. Keep the connector and Portal Activity running separately. Never put secrets or browser profiles in ZIPs/source control.
