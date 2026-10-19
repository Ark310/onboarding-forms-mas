# FormsHub MAS v0.3 — automatic Customer Support / KB prototype

Extract this ZIP into Documents\FormsHub MAS. It creates FormsHub_MAS_v0.3 beside
FormsHub_Local_POC_v0.2. It does not overwrite the previous folder or Git history.
No Git commands are required for this test. The new source ZIP is a release snapshot;
it does not contain your old .git directory or a new Git branch.

## Folders
- Agents/CustomerSupport: natural language role, output wrapper, instructions.
- Agents/KnowledgeBase: JSON specialist, live ReadMe tool use, output shape.
- Agents/TicketCreation and Agents/TicketTriage: clearly marked future placeholders.
- Connector: existing tested C# read-only ReadMe connector and its 16 checks.
- Coordinator: new C# console that calls official Codex CLI and routes JSON.
- Shared/Protocol: full unchanged version 1.0 agent contract.
- Tests: synthetic fixtures / executable coordinator checks.
- Runs: created on your machine; contains conversation inputs, handoffs, tool events,
  responses and diagnostics. Use synthetic data; these files can contain customer text.

## What automatic means
You type in one console. CustomerSupport prepares a sanitized KB_REQUEST, the C#
coordinator validates it and invokes a SEPARATE fresh Codex run with KB instructions.
KB tools retrieve ReadMe documentation; its JSON response is checked and passed to
CustomerSupport to produce the customer reply. No manual JSON copy/paste is needed.
The coordinator manages continuity in memory; models do not autonomously discover
or message each other. Each role is loaded from its own instructions. Conversation
history belongs to CustomerSupport; KB receives only its request and contract.
This is a local POC, not a public support portal or migration of Workspace Agents.

## Costs and access
This uses the existing official Codex ChatGPT login, not an OpenAI model API key.
It reuses the normal local authentication store; no tokens are copied into this ZIP.
ChatGPT authentication is forced and API-key environment variables removed only
from child processes. Do not purchase credits or enable extra usage for this POC.
A product-question turn normally makes THREE model runs (Support, KB, Support),
so it uses more included allowance than a single agent call. Limits/credits still
apply to your Business account. No hosting/tunnel is needed. Existing ReadMe plan
limits still apply. Reasoning runs in OpenAI's cloud, not on your CPU.

## Build
Use ordinary PowerShell, not the Codex chat input:

```powershell
Set-Location 'C:\Users\Administrator\Documents\FormsHub MAS\FormsHub_MAS_v0.3'
dotnet build .\FormsHub.MAS.sln --configuration Release --disable-build-servers -m:1
```
Expect zero errors. No new model SDK or new NuGet dependency was added to the runner.
The connector retains ModelContextProtocol.AspNetCore 2.2.0 and .NET 10.

## Self-tests (no model calls)
```powershell
dotnet run --project .\Coordinator\FormsHub.Coordinator.csproj --configuration Release --no-build -- --self-test
dotnet run --project .\Connector\tests\FormsHub.KbConnector.Checks\FormsHub.KbConnector.Checks.csproj --configuration Release --no-build
```
Expect 0 failed in each. The first checks gates with synthetic data. These are not
live agent tests and do not establish model compliance.

## Connector
If the v0.2 connector is still listening on 127.0.0.1:5080, KEEP IT RUNNING for
initial testing; the unchanged endpoint works with this coordinator.
To run the connector from this package instead, first stop the old instance with
Ctrl+C in its own window, then in a separate PowerShell window:

```powershell
Set-Location 'C:\Users\Administrator\Documents\FormsHub MAS\FormsHub_MAS_v0.3'
dotnet run --project .\Connector\src\FormsHub.KbConnector.Web\FormsHub.KbConnector.Web.csproj --configuration Release --no-build --launch-profile FormsHub.KbConnector.Web
```
Do not run both connectors on the same port. This uses the same User Secrets ID
as v0.2, so the ReadMe key does not need to be re-entered. Keep listener on loopback;
it is unauthenticated and must not be exposed publicly. Read-only operations in
this connector do not change the privileges of the upstream ReadMe key.

## Preflight: no agent model requests
In the available PowerShell window at the new root:
```powershell
dotnet run --project .\Coordinator\FormsHub.Coordinator.csproj --configuration Release --no-build -- --doctor
```
This checks the npm-installed Codex entry point, ChatGPT login status, CLI options,
and connector health. Health alone does not verify ReadMe authorization.
Expected Codex npm entry point is under %APPDATA%\npm\node_modules\@openai\codex\bin\codex.js.
If not found, run `npm.cmd root -g`; set CodexJsPath in settings.json to that directory
plus \@openai\codex\bin\codex.js. Settings contains NO secrets. NodePath defaults
to node.exe on PATH. Run under the same Windows user whose Codex login worked.

## Start the automatic chat
```powershell
dotnet run --project .\Coordinator\FormsHub.Coordinator.csproj --configuration Release --no-build
```
At You: type `How do i ad a new teem and giv them form permisions?` and press Enter.
Expect CustomerSupport, KnowledgeBase, then CustomerSupport progress messages,
a natural answer, and source URLs. One turn can take several minutes. Each Codex
run has a 180-second timeout. Ctrl+C stops the console; timeout kills its owned child.
Type /new for a separate case and /exit to quit. New runs have new IDs; the console
keeps history only while it remains open. Disk logs are review records, not an
implemented resume feature. Cases are capped at 12 user turns / 24k history characters,
user messages at 4k characters. No hidden truncation or automatic model retry loops.
Patch v0.3.2 permits exactly ONE extra KB recovery run when the model reports
UNAVAILABLE without any observed KB call. It preserves the first attempt and stops
if the second also makes no call. This recovery consumes one extra included model run.
Sources are checked against successful article-retrieval events before forwarding.

If a model/provider/permission/schema/transport error occurs, the runner stops with
a local diagnostic path. Preserve the error and ask for help. Do not disable the
sandbox or switch to API keys as a workaround. A live KB retrieval failure can be
returned as valid JSON and shown as a truthful support response. A process/setup
failure is NOT converted into a claimed product answer or an opened ticket.

## Ticket drafts
When you explicitly ask/agree to a ticket, Support can prepare a Protocol 1.0
TICKET_CREATION_REQUEST. The coordinator validates and saves it as *-ticket-draft.json.
There is NO runnable TicketCreation or TicketTriage specialist yet, no portal call,
no DB write, and no ticket number. Do not treat a saved draft as a submitted ticket.

## Controls and limits
The runner invokes Node directly with separate argument entries, not customer text
interpolated into cmd.exe. Input goes through stdin. Non-interactive Codex uses
read-only sandbox, shell tools disabled, web search disabled, ChatGPT login forced,
and ignores user config for each invocation without modifying it. Only the KB role
is explicitly given the local KB MCP server. Managed/global plugins/instructions
can still influence Codex; inspect saved events in your environment before claiming
strict tool isolation. A fresh empty working folder is used for each role invocation.
The coordinator validates the full bundled message schema vocabulary, request/response
IDs, sources' approved URL domain, and core evidence-state rules before forwarding.
This cannot prove that model prose is factually entailed by a citation or perfectly
redacted. Prompt injection/redaction and customer reply quality need further testing.
The output-schema files are intentionally a provider-supported shape subset; C#
checks the complete original contract afterwards. Unexpected output stops the flow.
Only text input is implemented; screenshot attachment loading is a future change.

## Visual Studio
Open FormsHub.MAS.sln. Choose FormsHub.Coordinator as startup project for chat.
The connector must already be running separately. To debug the connector, choose
FormsHub.KbConnector.Web; do not start a second listener on occupied port 5080.
All new runner files have purpose comments; settings and prompts remain easy to edit.

## Official references checked 19 October 2026
https://learn.chatgpt.com/docs/non-interactive-mode
https://learn.chatgpt.com/docs/cli/reference
https://learn.chatgpt.com/docs/config-file/config-reference

## Validation status
See VERIFICATION.txt for exact checks performed and limits. Authoring checks use
synthetic inputs. Your first live Windows automatic handoff is still a required test.
