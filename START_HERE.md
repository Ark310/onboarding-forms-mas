# FormsHub local POC v0.2

Owner: Abdul Raqeeb Khatri. This is the local Codex setup edition of connector v0.1.
The C# retrieval logic, dependencies, and User Secrets ID are retained. Old tunnel
scripts and Workspace setup guides are intentionally not included in this edition.
Existing saved Workspace Agents are separate; this package does not migrate them.

## What runs where

- C# connector: your PC, http://127.0.0.1:5080. Fixed read operations to ReadMe.
- Codex CLI: your PC, signed in with ChatGPT. Model processing remains in OpenAI's cloud.
- ReadMe: existing FormsHub documentation project, through its official API.
- No OpenAI API key, public tunnel, paid hosting, or model SDK calls are in this connector.
- Codex usage draws on the account's applicable allowance. Do not buy extra credits for this POC.
- Local loopback access is not per-user authentication: other local processes may access it.
  Keep it on loopback; do not publish the unauthenticated endpoint.

## Window labels

Window A: Codex interactive session. Type agent messages and slash commands here.
Window B: PowerShell running the connector. Keep it open while testing.
Window C: PowerShell for health checks, API tests, and MCP registration.
Never paste a PowerShell command into the Codex message box by accident.

## 1. Extract and build (Window B)

Extract the ZIP so this file and the solution are in:
C:\Users\Administrator\Documents\FormsHub MAS\FormsHub_Local_POC_v0.2
Do not accept an extra nested folder with the same name; check the solution path.

```powershell
Set-Location 'C:\Users\Administrator\Documents\FormsHub MAS\FormsHub_Local_POC_v0.2'
Test-Path '.\FormsHub.KbConnector.sln'
dotnet build .\FormsHub.KbConnector.sln --configuration Release --disable-build-servers -m:1
```
The path check must be True. Build must finish with 0 errors. Restore downloads
NuGet dependencies; it does not invoke an OpenAI model or use API credits.
If restore/build fails, stop and preserve the error. No mobile workloads are required.

## 2. Start (Window B)

```powershell
dotnet run --project .\src\FormsHub.KbConnector.Web\FormsHub.KbConnector.Web.csproj --configuration Release --no-build --launch-profile FormsHub.KbConnector.Web
```
Expect a listener at http://127.0.0.1:5080. Leave this window running.
The Development launch profile loads the existing User Secrets ID
formshub-kb-connector-local-v010. Deleting source folders did not delete that store.
If port 5080 is occupied, stop and identify the old listener rather than killing processes indiscriminately.

## 3. Health and live ReadMe checks (Window C)

```powershell
Invoke-RestMethod 'http://127.0.0.1:5080/health' | ConvertTo-Json
```
Expect status RUNNING. key_configured means a nonblank key was loaded, NOT that
ReadMe accepted it. If false, follow step 4; if true, test a known article:

```powershell
Invoke-RestMethod 'http://127.0.0.1:5080/api/article/32-manage-teams-1' | ConvertTo-Json -Depth 12
Invoke-RestMethod 'http://127.0.0.1:5080/api/search?question=team' | ConvertTo-Json -Depth 12
```
Expect status OK, article content / results from the approved project.
EMPTY from a phrase search does not establish that an article is absent.
Try short terms such as team, permissions, or form. Never use health alone as proof.
Do not share private content, secrets, or full configuration stores.

## 4. Only if the ReadMe key is missing

Stop Window B with Ctrl+C. In Window C, set the project directory as in step 1.
Prepare the following line privately in Notepad: replace ONLY PASTE_README_KEY_HERE
with your ReadMe project API key. This is NOT an OpenAI key or a tunnel ID.
Paste into PowerShell, then close the temporary note without saving it.
The literal command can remain in your local shell history; do not share that history.

```powershell
dotnet user-secrets set 'ReadMe:ApiKey' 'PASTE_README_KEY_HERE' --project .\src\FormsHub.KbConnector.Web\FormsHub.KbConnector.Web.csproj
```
User Secrets stores development configuration outside the project; it is not an
encrypted production vault. Do not run user-secrets list or put the key in source control.
Restart with step 2 and repeat step 3. Upstream key privileges are separate from
this connector's read-only implementation. The connector performs no ReadMe writes.

## 5. Run existing synthetic checks (Window C)

```powershell
Set-Location 'C:\Users\Administrator\Documents\FormsHub MAS\FormsHub_Local_POC_v0.2'
dotnet run --project .\tests\FormsHub.KbConnector.Checks\FormsHub.KbConnector.Checks.csproj --configuration Release --no-build
```
Expect 16 passed, 0 failed. These fake HTTP checks do not validate live credentials.

## 6. Register the local tools (Window C)

First inspect the installed CLI syntax:
```powershell
codex.cmd mcp add --help
codex.cmd mcp list
```
If formshub-kb already exists, inspect it with `codex.cmd mcp get formshub-kb`.
Do not silently replace an unrelated configuration. If absent, add:
```powershell
codex.cmd mcp add formshub-kb --url http://127.0.0.1:5080/mcp
```
This registers a Streamable HTTP tool server in local Codex configuration.
No tunnel, Platform organization association, or OpenAI API key is needed here.

## 7. Start a fresh KB session (Window A)

Exit the old interactive session with /quit. In its PowerShell prompt:
```powershell
Set-Location 'C:\Users\Administrator\Documents\FormsHub MAS\FormsHub_Local_POC_v0.2'
codex.cmd -m gpt-5.6-sol
```
Use the model that succeeded in your connection test. If that changes, choose an
account-supported option using /model. Keep the existing approval protections.
Type /mcp inside Codex. Verify formshub-kb exposes search_kb and get_kb_article.
If discovery fails, stop; a prompt cannot install tools.
Paste the contents of KB_AGENT_LOCAL_INSTRUCTIONS.txt. Allow it to read only the
named protocol/schema files if approval is requested. Then paste TEST_KB_REQUEST.json.
The KB result must be one KB_RESPONSE JSON object with matching IDs, actual live
sources for a supported answer, or a truthful clarification/escalation/retrieval failure.
Do not accept an unsupported product answer merely because the JSON is well formed.

## 8. Branches and Visual Studio

After the first live KB test passes, initialize source control from the extracted
project directory, provided it is not already inside another Git repository:
```powershell
git.exe init -b main
git.exe add .
git.exe commit -m 'Baseline local KB connector and protocol'
git.exe switch -c feature/kb-agent-tests
```
If Git asks for an author name/email, stop and configure your chosen identity.
Each later change starts on its own branch and gets a versioned source ZIP.
A ZIP alone does not preserve Git branch history; retain your repository.

In Visual Studio: File > Open > Project/Solution, open FormsHub.KbConnector.sln.
Set FormsHub.KbConnector.Web as startup project. Stop the PowerShell connector
before starting the same project in Visual Studio so port 5080 is not occupied.
Select the project launch profile and run. The same User Secrets ID is reused.

## Scope and validation

This edition repackages the previously built/tested connector; it adds local setup
instructions and a local KB prompt, with no retrieval logic changes. The previous
verification file describes historical checks, not a fresh Windows or live API test.
The authoring runtime for this repackaging did not have .NET installed. Rebuild and
run the included checks on your machine. ZIP integrity and included JSON were checked.
The first live Codex tool/agent test remains pending until you perform step 7.

The historical protocol's Workspace-specific wording and retrieval-pending section
are superseded for this local run by these setup instructions and the KB prompt.
The schema and decision meanings remain version 1.0. Prompt compliance is not
code-enforced schema validation. Automated routing and a C# coordinator are future
work, and need separate verification with subscription-authenticated Codex.
