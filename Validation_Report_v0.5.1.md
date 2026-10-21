# v0.5.1 validation — 2026-10-21

## Changes
- KB presentation now preserves the full validated KB answer and limitations rather than displaying a second model's shortened rewrite. Stable, deduplicated title/URL citations; readable console text; saved Markdown response.
- Integrated portal initializes before chat. Existing authentication is reused; manual sign-in is detected automatically. `/new` keeps the session.
- A restricted, dedicated persistent Chrome profile replaces the integrated temporary browser. The standalone legacy probe still defaults to an ephemeral profile.
- Startup reuses one foreground tab, navigates with DOM readiness rather than waiting for every background load, and verifies actual search controls. Blank login/search pages fail with safe diagnostics.
- Added GET /api/auth/profile from the current public frontend's authentication configuration. No ticket writes, SQL, attachments or broad API wildcard added.

## Executed verification
- Full .NET 10.0.402 Release solution build: PASS, 0 warnings/errors.
- Workflow/presentation/private-runner suite: 33 PASS. Before the fix, four presentation assertions and the auth-profile GET assertion failed; all now pass.
- KB contract/evidence suite: 16 PASS.
- ReadMe connector suite: 16 PASS.
- Process-level coordinator suite: five PASS, with explicit model/health stand-ins and --portal off. Confirms existing KB pipeline, full answer display, error handling and API-key isolation.
- Actual reader readiness loop with browser transport stand-ins: five PASS. Login -> ready, reuse, expiry, navigation failure, and blank-page rejection. The blank-page check exercised the 30-second timeout.
- Probe privacy/guard/pipeline suite: 100 checks, zero FAIL, two KNOWN GAP (person and organisation name recognition by the deterministic filter). These gaps are not anonymity guarantees.
- Current public portal login HTML and public JavaScript were retrieved over HTTP. This is source inspection, not authenticated portal verification.

## Browser / live verification limits
The native Chrome checks and public-login browser diagnostic were attempted but BLOCKED at browser startup by this authoring host: socket() failed: Operation not permitted. No assertions in that native browser suite ran; it is not marked passed. The separate readiness-loop tests above did run.

The exact cause of the user's earlier Windows blank screen cannot be conclusively established without its diagnostic. v0.5.1 addresses identified startup weaknesses and a missing authentication read dependency, and now reports safe failure details. Do not claim the user's Windows blank-screen symptom has been live-verified as resolved.

Windows Chrome profile persistence/ACLs, Windows .cmd execution, real portal authentication/2FA, real ticket searches and actual model quality still require the owner's Windows acceptance run. No credentials or live ticket data were copied here.

## Acceptance on Windows
1. Stop old chat/connector/POC browser; extract v0.5.1 separately and launch Run-POC.cmd.
2. Sign in to the portal if prompted. Do not press Enter; wait for [Portal] READY and You:.
3. Ask a known KB question: verify full steps/optional fields/limitations and one source list. Open the saved *-answer.md if desired.
4. Ask a known portal issue missing from KB; compare the private POC result with the actual ticket.
5. Use /new and repeat: no unnecessary login. Close with /exit and launch again: saved login should be reused if the portal still considers it valid.
6. If blank/failure persists, share only the PORTAL_NOT_READY / PORTAL_BROWSER_START_FAILED line first.

Optional native-browser regression command after Build.cmd (invented fixtures only, no portal credentials):
`dotnet .\Tests\FormsHub.Browser.Checks\bin\Release\net10.0\FormsHub.Browser.Checks.dll`

Runtime sources remain live. Test fixtures are never fallback product data.
