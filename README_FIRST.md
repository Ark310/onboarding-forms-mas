# FormsHub MAS v0.5.1 — LIVE internal POC

This release connects the coordinator to the portal. It does not substitute invented tickets or a demo data source when you run it.

## Start on your Windows Server machine

1. Extract the ZIP into `C:\Users\Administrator\Documents\FormsHub MAS`. Keep v0.3/v0.4 as backups; do not merge folders.
2. Close the old support console with `/exit`. Stop the old KB connector window with Ctrl+C. Port 5080 must be available.
3. Open the new `FormsHub_MAS_v0.5.1` folder and double-click `Run-POC.cmd`.
4. It builds the solution, runs local checks, and checks the private review login. If sign-in is needed, complete ChatGPT login using the Contoso account. This is one-time setup for the private login home; no API key is requested or copied.
5. The launcher opens the KB connector and waits for `/health`. Your existing ReadMe user secret is reused (same UserSecretsId). If the key is missing, the launcher stops instead of guessing. Do not send secrets in chat.
6. Chrome opens the portal before chat starts. Complete portal sign-in/2FA if prompted. No Enter key is needed: the adapter waits for the real search form, then prints `[Portal] READY`. An existing valid login is reused automatically.
7. Type a real product-help question at `You:`. Keep your own chat input free of personal/client/secret details because support history is saved locally. If KB cannot support an answer, the existing portal session searches and reads candidates automatically. You do not select/open each ticket or log in for every question.
8. `/new` starts another case without discarding the portal login. `/exit` closes the portal window while retaining its dedicated profile for next time. Stop the separate KB connector with Ctrl+C when finished. Session expiry/2FA rules are controlled by the portal and can still require sign-in.

Once portal startup is READY, typical question progress is CustomerSupport -> KnowledgeBase -> Portal -> PiiReview -> TicketChecker -> CustomerSupport. An applicable KB answer skips portal access. Greeting/clarification and direct ticket-draft requests keep their existing behavior.

If the console input does not wait for typing, run a single real question from PowerShell in this folder:

```powershell
.\Start-Support.cmd --question "I tried exporting a form and it failed. Is there a relevant historical resolution?"
```

This is an example question for the live system, not an assertion that a matching ticket or resolution exists. For a useful evaluation, use an issue you know exists in your portal. The code never fabricates a match to make a test pass.

## KB answer presentation in v0.5.1

The coordinator displays the validated KB answer without allowing the final CS model to shorten it. KB instructions request complete documented steps, prerequisites, required/optional fields, and relevant limitations. Console output uses plain headings and numbered steps. One numbered source list contains article titles and URLs. Each displayed response is also saved as `Runs\POC-...\001-answer.md` (the turn number increments); that file preserves Markdown formatting.

## What is connected

- CustomerSupport: natural-language conversation, structured KB request, final internal response.
- KnowledgeBase: existing live ReadMe retrieval and evidence checks (protocol 1.0 unchanged).
- TicketChecker: actual Codex classification of PII-approved live historical evidence.
- PiiReview: separate model stage between local portal extraction and TicketChecker/CS; a privacy specialist in addition to the three support roles.
- Coordinator: automatically routes fallback when KB says ESCALATION_REQUIRED or RETRIEVAL_FAILURE. No copy/paste of handoffs.
- C# browser adapter: live description search plus a short comment search, at most five distinct candidates from the first result pages. Original full question is preserved separately for review. Literal search is bounded, not exhaustive semantic retrieval.

## Private POC boundary

You authorized processing live ticket text for this private POC. The coordinator's integrated live path uses that approval; it does not inherit a coding assistant's session policy as a product rule. The old standalone probe's legacy disabled path remains available only for backward compatibility, not as the integrated launch path.

Local code drops HTML/images/quoted history/signatures where recognized, redacts recognizable contact/credential/identifier patterns, and blocks suspected residual secrets, injection and oversized items. Residual names and identifying context can still reach the dedicated PII model. It must approve with LOW uncertainty and no residual concerns, followed by local fidelity/detector checks. These checks reduce risk; they do not guarantee anonymity.

TicketChecker receives approved text only. CS receives only approved source text that TicketChecker classified as a confirmed relevant historical resolution; the unchecked model summary is not forwarded. A history match does not prove the current issue shares a root cause or that a prior fix applies now. Missing version/applicability stays unknown.

This console is the owner's **INTERNAL POC**, not a public customer channel. `customer_releasable=false`, external visibility UNKNOWN, and cross-customer reuse NOT_REVIEWED remain explicit. Reviewed evidence may be shown in this private test; this does not authorize publishing internal material to customers. No ticket is actually submitted, assigned, edited, commented on or deleted. Drafts are local only.

## Storage and authentication

- Existing general Codex ChatGPT login: CS and KB calls.
- Separate review ChatGPT login: `%LOCALAPPDATA%\FormsHubProbe\codex-home`. `Start-Private-Login.cmd` scopes CODEX_HOME to its child shell and does not overwrite/copy the general login.
- Dedicated portal Chrome profile: `%LOCALAPPDATA%\FormsHubMAS\PortalBrowser`. It retains authentication and browser storage on this machine under restricted user access. It is separate from your normal Chrome profile and is never copied into the ZIP. Do not share this directory. Browser persistence means this is no longer a wholly ephemeral browser; it may retain browser data as well as login state. No password/2FA value is read by the adapter.
- Raw portal HTML and prefiltered review input stay out of normal Runs/logs. Model output uses a restricted temporary file, removed after use; cleanup failures block evidence release. Deletion is not secure erasure.
- CS/KB history and approved internal CS handoffs are saved in `Runs`. Reviewed internal evidence therefore can exist in support history. Do not treat these files as public or upload them without review.
- Reviewed private finding items are saved outside the source folder in `%LOCALAPPDATA%\FormsHubMAS\InternalFindings`, with restricted access.
- Codex/provider storage is outside full application control. `--ephemeral` and a private home do not guarantee zero retention.
- The installed CLI uses your existing paid ChatGPT allowance. No OpenAI API key or model API-credit billing path is introduced. Usage limits still apply; no unlimited-usage claim.

## Troubleshooting

- Old connector running: stop its window with Ctrl+C before `Run-POC.cmd`; the launcher will not kill unrelated processes.
- Review login unavailable: run `Start-Private-Login.cmd` once, then `Start-Support.cmd`.
- Missing npm CLI/Node: keep the working installation from v0.3. `settings.json` supports NodePath, CodexJsPath, Model and TimeoutSeconds. The private review login launcher assumes the standard npm install path used in the working setup.
- Browser login/session expired: the adapter requests sign-in in its existing browser before the next portal lookup. No password/2FA/token export is needed.
- Blank or failed browser startup: chat does not start until the actual search form is visible. The console prints `PORTAL_NOT_READY` with the failed stage, HTTP/network code and content-free counts. Share that line if it fails; it contains no portal text or credentials. A blank page is not proof the portal has no tickets.
- `PORTAL_BROWSER_START_FAILED`: close the old POC Chrome window and retry; only one POC instance may own its profile. Do not open that profile manually at the same time.
- To check only startup with the connector running: `dotnet .\Coordinator\bin\Release\net10.0\FormsHub.Coordinator.dll --portal-check`. It closes the browser after verification; the profile remains saved.
- Retrieval failed or incomplete: no ticket answer is inferred. Other valid candidates can be used; limits are shown. Portal markup or rendering dependencies may need a targeted update after an actual live failure.
- No match: only this bounded search found no match. It does not prove the portal contains no relevant ticket.
- Privacy blocked: the agents could not produce approved evidence, not proof that no solution exists.
- One-time private login and portal login are different: the former authenticates model review; the latter reads your portal.

## Visual Studio and manual commands

Open `FormsHub.MAS.sln`. Coordinator is the support startup project; the KB connector must be running separately. The simplest route is the launcher above.

```powershell
# Close running old/new connector executables before rebuilding their folder.
dotnet build .\FormsHub.MAS.sln --configuration Release --disable-build-servers -m:1
.\Start-Private-Login.cmd
.\Start-Connector.cmd
# In a second PowerShell window, from the same folder:
.\Start-Support.cmd
```

`--portal off` is a developer option on the coordinator executable for the original KB-only workflow. Default and the supplied launcher use live portal integration. There is no integrated demo/fixture runtime option.

See `Validation_Report_v0.5.1.md` for exactly what was tested here and what still requires your authenticated Windows run. Previous version notes are retained under `Archive` for provenance, not current startup instructions.
