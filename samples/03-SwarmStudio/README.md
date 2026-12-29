# Swarm Studio

This Blazor sample runs four real Microsoft Agent Framework agents (Coordinator, Researcher, Writer and Reviewer) on your Microsoft Foundry deployment and shows their collaboration as it happens. Aspire runs the Coordinator and authoritative Blackboard in Web, with Researcher, Writer and Reviewer as separate services. It has no simulation mode.

```powershell
dotnet .\setup.cs
aspire run
```

Run both commands from the repository root. On a new machine, press Enter at the optional key prompt for Azure CLI authentication (`az login` if needed). Aspire starts **swarmstudio**, **researcher**, **writer**, **reviewer** and a separate [observer](#independent-observer). When the four inference services are healthy, open **swarmstudio**. The embedded Dashboard works without an observer. See the [root prerequisites](https://github.com/elbruno/ElBruno.MAF.Swarm#run-swarm-studio).

| Tab | Use it to |
| --- | --- |
| Playground | Choose or write an objective, run it, and read, copy or expand the accepted result. |
| Presentation | Follow the bees around the live Blackboard. |
| Developer | Inspect messages, task ownership, agent state and the execution timeline. |

Technical article, Comparison and Talk abstract are editable starting objectives; they contain no predefined answers. **Restore template** brings back the original text, and **Custom** starts with a blank prompt. The submitted objective stays fixed for the run. The agents decide through the Blackboard who researches, writes and reviews, so the number of turns, direct messages and review cycles varies between runs.

The toolbar shows **Microsoft Foundry** and your deployment name. Without the endpoint and deployment, Studio still opens for exploring tabs and preparing objectives. **Run** is disabled and a setup panel shows the next steps. Studio never calls a model at startup or falls back to scripted responses.

Tabs and themes never restart a run or call a model. Stop retains the conversation; Reset clears it and its telemetry but keeps your prompt.

Use the sun, moon and monitor buttons in the toolbar to pick **Light**, **Dark** or **System**. The sample opens in Light for first-time visitors; System follows the operating system, including live changes. Your choice is stored in the browser (`localStorage`) and applies on reload. Switching themes never restarts a run or changes its telemetry, and works during a run and in full screen.

## Opt-in External Reviewer profile

The default remains the four-agent Studio. To inspect the five-agent External Reviewer profile, add this non-secret setting to the AppHost's local User Secrets store:

```powershell
dotnet user-secrets set "SwarmStudio:Profile" "ExternalReviewer" --project .\samples\03-SwarmStudio\SwarmStudio.AppHost\SwarmStudio.AppHost.csproj
```

Restart Aspire to select the profile. It displays the Coordinator, Researcher, Writer, Reviewer and External Reviewer, plus one fixed synthetic objective. **Run stays disabled in this phase**, even when Foundry is configured. This setting does not configure an external endpoint, create a credential, or authorize a request. Remove it with `dotnet user-secrets remove "SwarmStudio:Profile" --project .\samples\03-SwarmStudio\SwarmStudio.AppHost\SwarmStudio.AppHost.csproj` and restart to return to the default profile.

The public composition accepts only the exact synthetic objective and local External Reviewer task. Its outbound request code has one fixed synthetic project/agent route and sends only a fixed review objective, draft and checklist. It rejects edited or unrelated assignments before credential or transport dispatch. The response is limited to two approved finding classifications; arbitrary provider text, including instructions, is rejected before it can complete a local task. The local MAF participant receives only its owner-bound `swarm_complete_task` authority, and only the Coordinator can finish the run.

The HTTP client has bounded request, response and result sizes, a local deadline, no retry, no redirect, no cookie jar and no proxy. It preserves certificate validation and limits outbound trace propagation to `traceparent`; baggage and `tracestate` are removed. These controls are exercised against the public classes only by private tests with a fake credential and an in-memory handler. The selected UI profile does not construct that client or send a request. Live External Reviewer invocation, Hosted Agent selection, provider authentication and external data sharing require a separate approval and are not implemented by this profile.

## Run with Microsoft Foundry

`dotnet .\setup.cs` (equivalently `dotnet run --file .\setup.cs`) reports whether the **project endpoint** and **deployment name** (not a catalog model ID) are configured without displaying their values. It also shows the **optional Studio API key** status and **sensitive telemetry** value. Enter keeps each value. It stores console settings in shared .NET User Secrets and Studio settings as native Aspire parameters in the AppHost's existing User Secrets store. The deployment must support Responses and function calling. Setup does not contact Azure.

The console projects explicitly load User Secrets before environment variables. Aspire reads `Parameters:foundryEndpoint`, `Parameters:foundryDeployment` and the optional `Parameters:foundryApiKey` from the AppHost store; environment variables override the corresponding values. The `foundryApiKey` parameter is marked secret. User Secrets are for local development and are not encrypted or intended for production secret storage.

Studio selects authentication from the effective key. HelloSwarm and FoundrySwarm remain Azure CLI only.

| Effective Studio secret | Authentication | Responses scope |
| --- | --- | --- |
| Unset, empty or whitespace (default) | Run `az login` with project inference permissions. Studio uses `AzureCliCredential`. | The Foundry SDK uses the configured project endpoint. |
| Nonblank | The OpenAI SDK uses the resource API key. The resource must allow key access and expose the named deployment. A rejected key fails the run; there is no CLI retry. | Studio removes `/api/projects/<project>` and sends `model` set to the deployment name to `https://<resource>.services.ai.azure.com/openai/v1/responses`. |

The key path supports the standard public Azure project URL above. The [resource route](https://learn.microsoft.com/azure/foundry/openai/how-to/model-router-apis#choose-an-endpoint) does not imply access to [project-scoped data, tools or governance](https://learn.microsoft.com/azure/foundry/agents/quickstarts/responses-api#what-the-foundry-project-endpoint-adds-on-top-of-the-openai-responses-api). This sample invokes its own Blackboard functions locally via MCP.

### Manage the optional Studio key

The wizard shows whether the AppHost has a key, never its value. Type a resource key in the hidden local prompt to set or replace it. Enter or whitespace keeps the current setting. Type `REMOVE` to delete the stored key, or press Escape at the hidden prompt to cancel. The wizard waits for the telemetry answer before saving.

`Parameters__foundryApiKey` in the AppHost environment overrides the saved value. `Parameters__foundryEndpoint` and `Parameters__foundryDeployment` override the AppHost's stored parameters. A nonblank key override still selects API-key authentication after `REMOVE`. Clear it to return to CLI sign-in. The summary reports the effective mode without displaying the key.

Optional shortcuts: `dotnet run --file .\setup.cs -- --studio-key` opens only the key prompt. `dotnet run --file .\setup.cs -- --remove-studio-key` removes the stored key directly.

Never put a key in chat, command arguments, a settings file or a recording. Setup sends it to `dotnet user-secrets` over standard input, not the command line. `--migrate` imports recognized non-secret legacy settings from `appsettings.Local.json` or the previous User Secrets store, preserving existing target values and stopping if sources conflict. The legacy file remains a migration backup and is not read at runtime.

Aspire supplies the optional secret parameter `Parameters:foundryApiKey` as `Foundry__ApiKey` only to Web and the three workers, which all perform inference. Workers need no User Secrets stores. This optional behavior is for local run mode; the publish manifest requires the parameter.

Restart the AppHost after changes. `dotnet .\setup.cs --verify` checks both configuration stores, Azure CLI and project metadata, but not the key or inference authorization. Healthy services and an enabled **Run** button do not prove access. Edit an objective and press **Run** only when ready for Azure charges.

The Researcher uses the model's existing knowledge, not web search. Credentials stay on the server. Each run has its own sessions and Blackboard. Studio uses the console sample's limits: two concurrent agents, 30 turns, five minutes and eight tool iterations per turn.

Telemetry distinguishes Swarm turns, Blackboard tool invocations and logical model calls. Logical calls include tool follow-ups, not HTTP retries. Counts sum per-agent provider-reported input, output and total tokens independently. Missing values are N/A; partial totals sum only the values received, including calls from turns that may not have finished. The Inspector shows cumulative model-call time per agent, which can overlap and is not wall time.

## Where an agent runs

Playground and Presentation show the host-supplied origin. In Developer, select an agent to see its service, deployment, provider and usage. The Coordinator runs **in-process** in `swarmstudio`. Researcher, Writer and Reviewer run in separate services `researcher`, `writer` and `reviewer`, either as local .NET processes or, when explicitly enabled, Linux containers. All four call Microsoft Foundry. Agent location does not describe model location, and the configured deployment is not proof of a model revision.

When tracing is active, use **Copy trace ID** in the Inspector. Open **Traces** in your own Aspire dashboard and match the ID of the `Swarm run` activity. It is not the run GUID or the observer's HTTP trace. There's no generated dashboard link or login URL. Without a matching activity the action is absent.

Count `chat` spans for logical model calls. A single remote turn can include several calls. A Responses request to a worker is not another model call. MCP HTTP requests include setup and tool discovery, not just `tools/call`. Cached input is part of input, never an extra chargeable count to add to the total.

## Run Writer in a local Linux container

Normal `aspire run` uses a local .NET Writer process and does not require Docker. To opt in, use Docker Desktop in Linux mode and a trusted, exportable .NET development certificate valid for `localhost` and Aspire's local tunnel (`aspire.dev.internal`). Only Writer runs in Docker. Aspire discovers it as `writer` over HTTPS; Writer reaches only Web's configured HTTPS MCP endpoint through its Aspire reference. Web, Researcher, Reviewer and Observer remain local processes. This is not a Foundry Hosted Agent deployment.

From the repository root in a fresh PowerShell 7 terminal:

```powershell
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
dotnet dev-certs https --check --trust
$certs = [IO.Directory]::CreateTempSubdirectory('studio-writer-')
$env:WriterHosting = 'Container'
$env:WriterCertificateDirectory = $certs.FullName
$env:Parameters__writerCertificatePassword = [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
try {
    $pfx = Join-Path $certs.FullName 'writer.pfx'
    dotnet dev-certs https -ep $pfx -p $env:Parameters__writerCertificatePassword
    $cert = [Security.Cryptography.X509Certificates.X509CertificateLoader]::LoadPkcs12FromFile(
        $pfx, $env:Parameters__writerCertificatePassword,
        [Security.Cryptography.X509Certificates.X509KeyStorageFlags]::EphemeralKeySet)
    try { [IO.File]::WriteAllText((Join-Path $certs.FullName 'host.pem'), $cert.ExportCertificatePem()) }
    finally { $cert.Dispose() }
    aspire run
}
finally {
    Remove-Item Env:\WriterHosting, Env:\WriterCertificateDirectory, Env:\Parameters__writerCertificatePassword
    $certs.Delete($true)
}
```

Stop with Ctrl+C, or use `aspire stop` from another terminal before deleting the temporary certificates. Do not mount an Azure CLI cache. Writer does not inherit your host CLI session. For real inference it needs runtime model configuration and the existing optional resource API-key parameter; the certificate password is separate. The certificate mount is read-only and neither it nor the model key is a build input. Readiness only confirms that Writer started. If TLS fails, check the certificate and both hostnames instead of bypassing validation.

Aspire supplies the local OpenTelemetry endpoint to containerized Writer as well as the .NET processes. Use the same Inspector trace ID in the embedded Studio and independent Observer to find the Web run and Writer's `/responses`, agent, model and MCP spans. The Observer watches the run; disconnecting it does not stop execution. Runtime secrets are still visible to trusted local Docker administrators.

To build and inspect the same image without Aspire:

```powershell
docker build -t swarmstudio-writer:local -f .\samples\03-SwarmStudio\SwarmStudio.Writer\Dockerfile .
docker image inspect swarmstudio-writer:local --format '{{.Id}} {{.Size}} {{.Config.User}}'
```

## Run all three workers in local Linux containers

The default keeps all workers as local .NET processes. `WriterHosting=Container` remains the compatible Writer-only option above. To run Researcher, Writer and Reviewer in three distinct Linux containers, set `WorkersHosting=Container` instead; do not set `WriterHosting` at the same time. Web keeps the Swarm runtime and the single authoritative in-memory Blackboard, and Observer remains local. This is still a local Aspire topology, not a Foundry Hosted Agent deployment.

Use Docker Desktop in Linux mode and a trusted, exportable development certificate. Each worker uses the same restricted build context and a role-specific image. At runtime, each receives its own service identity, Foundry configuration, read-only certificate mount, and OTLP endpoint. Its HTTPS callback is pinned to Web's configured HTTPS MCP origin and continues to use the existing per-turn capability. No worker receives monitor credentials.

From the repository root in a fresh PowerShell 7 terminal:

```powershell
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
dotnet dev-certs https --check --trust
$certs = [IO.Directory]::CreateTempSubdirectory('studio-workers-').FullName
$env:WorkersHosting = 'Container'
$env:WorkerCertificateDirectory = $certs
$env:Parameters__workerCertificatePassword = [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))
try {
    $pfx = Join-Path $certs 'worker.pfx'
    dotnet dev-certs https -ep $pfx -p $env:Parameters__workerCertificatePassword
    $cert = [Security.Cryptography.X509Certificates.X509CertificateLoader]::LoadPkcs12FromFile(
        $pfx, $env:Parameters__workerCertificatePassword,
        [Security.Cryptography.X509Certificates.X509KeyStorageFlags]::EphemeralKeySet)
    try { [IO.File]::WriteAllText((Join-Path $certs 'host.pem'), $cert.ExportCertificatePem()) }
    finally { $cert.Dispose() }
    aspire run
}
finally {
    Remove-Item Env:\WorkersHosting, Env:\WorkerCertificateDirectory, Env:\Parameters__workerCertificatePassword
    Remove-Item -LiteralPath $certs -Recurse -Force
}
```

Stop with Ctrl+C, or use `aspire stop` from another terminal before removing the temporary certificate. Do not mount an Azure CLI cache. For real inference, the workers need the same runtime model configuration as their process-mode counterparts; certificate and model credentials are runtime inputs and never build arguments. `WorkerCertificateDirectory` and `Parameters__workerCertificatePassword` are separate from the legacy Writer-only settings.

## Experimental Hosted Writer contract

This opt-in profile validates the local Writer contract for a future [Microsoft Foundry Hosted Agent](https://learn.microsoft.com/en-us/azure/foundry/agents/concepts/hosted-agent-contract). It does not change how Studio or Aspire starts its workers and is **not a deployment configuration**. Do not expose the listener or callback publicly.

| Setting | Purpose |
| --- | --- |
| `SwarmStudio__HostedWriter=true` | Enables the profile only in Writer. The profile rejects simultaneous Aspire worker/container configuration. |
| `SwarmStudio__HostedBlackboard` | Fixed HTTPS MCP URL on `127.0.0.1` or `localhost`, with path `/mcp` and a trusted certificate. No redirects or caller-supplied destination. |
| `SwarmStudio__HostedModelEndpoint`, `SwarmStudio__HostedModelDeployment` | Explicit project endpoint and deployment for the Hosted model client. Without an injected test model, the profile requires the [platform token service](https://learn.microsoft.com/en-us/azure/foundry/agents/concepts/hosted-agent-token-service) and uses only `ManagedIdentityCredential`. Local CLI and API-key settings are not fallbacks. |

The profile listens on `127.0.0.1:8088` over HTTP/1.1. `GET /readiness` does not invoke a model or touch the Blackboard. `POST /responses` accepts one `x-client-swarm-capability` value and uses it only to authorize Writer's turn-scoped MCP callback. The worker removes the caller authorization, capability, platform identity and other `x-client-*` headers before handing the request to the pinned Responses adapter. Existing local workers use trusted HTTPS and `X-Swarm-Capability` instead.

The local contract was validated with deterministic models, foreground JSON and SSE, and a two-minute production request deadline. It uses the existing `Microsoft.Agents.AI.Foundry.Hosting.Responses` `1.29.0-preview.261207.1` and `Azure.AI.AgentServer.Responses` `1.0.0-beta.9` adapters, not a new protocol implementation. Web still owns the Blackboard, task ownership and Coordinator-only final acceptance. The separate Hosted caller is not selected by Studio; network placement, gateway header handling, model identity and cloud session behavior still require deployment-specific validation. The loopback worker does not reuse conversation state across turns. No changes to the published 0.2.0 packages are required.

## Independent observer

To watch the same execution in a separate process, use a trusted local machine, a trusted HTTPS development certificate and a strong, unique viewer password. After the usual setup, launch from the repository root with PowerShell 7:

```powershell
$env:Parameters__observerPassword = Read-Host 'Separate viewer password (16+ characters)' -MaskInput
try { aspire run } finally { Remove-Item Env:\Parameters__observerPassword }
```

Open **observer** over HTTPS in Aspire. Sign in as `viewer` using that password, **never** a model key. This local Basic authentication challenge protects the page and interactive circuit. The browser may remember the login for the session. Use a private window and close it afterwards. Without this optional Aspire secret the app can be healthy but the viewer stays locked.

Open **swarmstudio** separately. Only its embedded Dashboard has Run, Stop, Reset, provider settings and editable templates. Each application owns its agents, model clients, credentials, scheduler, authoritative per-run Blackboard and execution lifetime. The observer reuses Playground, Presentation and Developer without running agents. It needs no Foundry settings, Azure CLI login or worker permissions.

Choose **Application**, then **Run**. The observer waits for the first execution or initially selects the newest retained run. Run labels show a short ID, status, agent count and UTC start time. Use **Refresh** for new runs. A selection stays pinned even when a newer run appears. An evicted run stays unavailable until you choose another. **Disconnect** and **Reconnect** only affect this viewer. Switching clears the previous view, including selected agents and messages. Each browser circuit follows one stream.

**Live** and **Final snapshot** describe the selected projection, not the connection. Check the last observation time. A disconnected or reconnecting view can retain a visibly stale snapshot while the producer keeps running. A lost authorization clears protected data.

The observer receives approved service and provider labels. Deployment is **Unavailable** by default. To share a nonconfidential alias, set `Monitor__ApprovedDeployment` in the AppHost process to the exact configured deployment before launch. This applies to that producer's runs, independently of text approval. Remove it before restarting to withhold it again. Never approve endpoints, IDs, credentials or configuration blobs. Only bounded display labels pass the sample filter; it cannot identify every secret.

### Observe multiple applications

Aspire configures `studio` with Web's HTTPS origin and, by default, a fresh read credential shared only by Web and the observer. To connect other applications, run a separate instance of this same observer executable against compatible producers. This is **sample-local code**, not a monitoring API installed by either NuGet package.

For an authorized server-side client on the same machine, optionally set `Parameters__monitorToken` before starting Aspire. Generate 32 bytes with a cryptographic random number generator and encode them as 64 hexadecimal characters. Give that exact value to the client through its runtime secret configuration. If unset, Aspire uses a fresh random token each launch; an invalid override stops startup. Keep the token out of browser code, command-line arguments, logs, and settings files. The monitor still requires trusted HTTPS on loopback and a separate bearer credential, not the Observer viewer password or model key.

1. In each producer, use [Web's integration](SwarmStudio.Web/Program.cs) as the pattern: link [the contract](Monitoring/MonitorContract.cs), create one [MonitorFeed](SwarmStudio.Web/MonitorFeed.cs) for the application, call `Map` and wrap each real execution with `ObserveAsync` and its roster. Set `Monitor__Application` to a stable ID such as `articles` or `support`. Set `Monitor__Token` in that producer's server-side secret configuration to a unique random 256-bit read credential (64 hex characters). Use trusted loopback HTTPS.
2. In a **fresh PowerShell 7 terminal** at the repository root, configure the observer only. Replace the example ports with those producers' ports. Enter the two corresponding monitoring credentials and a separate strong viewer password at the masked prompts. Never use model keys or worker capabilities. Do not pass these variables to other processes.

```powershell
pwsh -NoProfile -Command {
    $env:Monitor__Applications__articles__DisplayName = 'Technical Articles'
    $env:Monitor__Applications__articles__Origin = 'https://localhost:7101'
    $env:Monitor__Applications__articles__Token = Read-Host 'Articles read credential' -MaskInput
    $env:Monitor__Applications__support__DisplayName = 'Customer Support'
    $env:Monitor__Applications__support__Origin = 'https://localhost:7102'
    $env:Monitor__Applications__support__Token = Read-Host 'Support read credential' -MaskInput
    $env:Monitor__ViewerPassword = Read-Host 'Viewer password (16+ characters)' -MaskInput
    $env:ASPNETCORE_ENVIRONMENT = 'Development'
    dotnet run --project .\samples\03-SwarmStudio\SwarmStudio.Observer --no-launch-profile -- --urls https://localhost:7103
}
```

Open `https://localhost:7103` as `viewer`. The server, not the browser, pins each credential to its configured origin. No redirects, discovery or arbitrary URLs. All authorized local viewers see the same application list and can access all retained runs. This is for trusted single-machine development, not public ingress or per-user tenant isolation. Restart after changing environment settings. If a reloadable producer setting revokes access, streams recheck before sending updates and on the five-second heartbeat cycle. A 401 or 403 clears the view and stops retries. Other applications remain selectable.

### Observation limits

The observer requests `GET /monitor/runs?catalog=2` for authorized summaries (application, run and projection IDs, lifecycle, timestamps and agent counts). An empty producer returns 204. The unversioned GET still returns just the latest identity for older readers. Update both sides for selection: the new reader rejects an unversioned identity as a catalog. For a single standalone producer, the previous `Monitor__Origin` and `Monitor__Token` configuration still works with the default `Swarm Studio` ID.

`GET /monitor/runs/{id}/events?instance={instance}` pins the retained projection even if a restarted producer reuses an ID. The V1 Server-Sent Events stream begins with a snapshot followed by ordered events, cumulative metric replacements and the host's final decision. Duplicates are ignored. A gap or dropped connection marks the view stale until a fresh snapshot arrives. No replay or persistence.

Execution labels and the trace ID are optional snapshot fields, not a new stream or catalog version. A producer with the V2 catalog but no metadata still works. Readers that ignore unknown JSON properties can skip the additions. Unsupported execution labels or missing trace IDs do not require discarding the run.

By default, only structural data such as agent profiles, states, message routes, task owners and usage is shared. Text is withheld. For a reviewed **synthetic** test only, a process-local `Monitor__ApprovedObjectiveHash` (uppercase SHA-256 of the exact UTF-8 objective) opts in the first matching run per producer lifetime to share objective, board text, task titles and accepted output. Remove this override before restarting. Text filtering is not a general secret detector. Never opt in confidential workloads.

Each producer retains up to **four** run projections in memory, evicting the oldest terminal run first. If all four are active, a new execution continues without monitoring. Refresh to see the latest unavailable ID. Each run allows up to 32 agents, 256 messages, 128 tasks, 256 activity spans and 96,000 exported text characters (16,000 per field). Oversized runs become unavailable. Frames are limited to 1 MiB. Across the producer, up to eight streams queue 64 updates each and renew after six minutes. A slow viewer disconnects rather than blocking the Swarm.

## One Blackboard, four services

Researcher, Writer and Reviewer run separately so you can follow real agents across service boundaries without moving the scheduler, duplicating the Blackboard or changing the Dashboard. This is a **source sample**, not part of the published NuGet 0.1.0 packages.

```mermaid
flowchart LR
    Aspire[SwarmStudio.AppHost] -. discovery .-> Web
    Aspire -. discovery .-> Researcher
    Aspire -. discovery .-> Writer
    Aspire -. discovery .-> Reviewer
    Aspire -. pinned origin .-> Observer
    Observer[Read-only observer] -->|HTTPS GET / SSE| Web
    subgraph Web[swarmstudio: Blazor and Swarm runtime]
        Coordinator[Coordinator] --> Board[Authoritative in-memory Blackboard]
        Adapter[Remote agent adapters]
        MCP[MCP server] --> Board
    end
    subgraph Researcher[researcher: ASP.NET Core .NET 11]
        ResearcherAgent[MAF Researcher] --> ResearcherMcp[MCP client]
    end
    subgraph Writer[writer: ASP.NET Core .NET 11]
        WriterAgent[MAF Writer] --> WriterMcp[MCP client]
    end
    subgraph Reviewer[reviewer: ASP.NET Core .NET 11]
        ReviewerAgent[MAF Reviewer] --> ReviewerMcp[MCP client]
    end
    Adapter -->|POST /responses| ResearcherAgent
    Adapter -->|POST /responses| WriterAgent
    Adapter -->|POST /responses| ReviewerAgent
    ResearcherMcp -->|POST /mcp| MCP
    WriterMcp -->|POST /mcp| MCP
    ReviewerMcp -->|POST /mcp| MCP
    Coordinator --> Foundry[Microsoft Foundry]
    ResearcherAgent --> Foundry
    WriterAgent --> Foundry
    ReviewerAgent --> Foundry
```

Web sends each remote turn via the OpenAI Responses protocol. Each worker hosts its role with the preview MAF Responses hosting package, runs its own model and returns the result. The model deployment is selected explicitly in every process. Web never falls back to in-process worker inference.

Web issues a random bearer capability for one remote turn and binds it to the worker's fixed role. The worker must discover the tools from Web before inference. Every stateless MCP request checks that capability. It selects the runtime's original functions for that run and agent: read, publish, create, claim and complete. Only the Coordinator can finish. Cancellation, expiry or the end of the turn invalidates access. The capability stays in HTTPS headers, not prompts or URLs.

This is a trusted local development setup. The discovery clients accept loopback HTTPS only, without redirects or application retries. The board is not durable. Do not expose the apps publicly. Production identity, ingress, containers and Foundry Hosted Agents are outside this sample.

Each worker reports metrics at the end of its turn, not while inference is in flight. Responses usage carries token totals. The sample adds `X-Swarm-Model-Calls` and `X-Swarm-Model-Ticks` (cumulative model time for that turn in .NET ticks). When the hosting adapter would turn missing values into zero, `X-Swarm-Partial-Usage` preserves nullable counts and completeness flags instead. If the connection is interrupted, unreturned usage cannot be included. A Responses request can contain several model calls.

### Prompt caching metrics

When the provider reports it, Studio shows **cached input**: input tokens the provider served from its prompt cache. The telemetry bar shows total tokens and the cached input percentage; **Token details** opens the full breakdown with each agent's share, and the Developer Inspector shows the same breakdown per agent.

- Cached tokens are part of input tokens. Uncached input is input minus cached, and cached tokens are never added to the total.
- The percentage is cached input divided by input, computed from summed token counts, never by averaging percentages.
- If the provider does not report cached tokens, Studio shows N/A rather than zero. If only some calls report them, the value is marked partial and no percentage is shown.

Cached input describes reuse of a repeated prompt prefix, such as agent instructions and tool definitions. It is not the share of requests served from cache and not a cost saving. Pricing, eligibility and cache lifetime depend on the provider and model, so check your provider's billing for actual charges.

## Inspect Gen AI traces in Aspire

In the trace waterfall, follow a remote turn from Web to **researcher**, **writer** or **reviewer** (`POST /responses`). Look for the worker's `invoke_agent` span, individual `chat` calls and `execute_tool`. Follow the callbacks to **swarmstudio** (`POST /mcp` and `tools/call`). Each worker discovers its MCP tools before invoking the model. Transport spans are not additional model or tool calls.

1. Launch the AppHost with the command above. Open the Aspire Dashboard and confirm that `swarmstudio`, `researcher`, `writer` and `reviewer` are healthy under **Resources**.
2. In Studio, run an objective from **Playground**, for example with the **Custom** template.
3. In Aspire, open **Traces**, set **Type** to **Gen AI**, and open the trace containing **Swarm run**. Expand **Swarm turn** and its `invoke_agent` span. The `chat` and `execute_tool` spans show each model request and each executed function, respectively. Follow-up model calls have their own spans.
4. Select an individual `chat` span to inspect the requested deployment, provider-reported response model, token usage (including `gen_ai.usage.cache_read.input_tokens` when reported) and finish reason when returned. The response model is what the provider reports; it is not proof of a particular underlying revision. Metadata also includes agent and tool names, timings and error types. Parallel turns are siblings, so their durations can overlap.

The Studio Inspector counts logical requests and sums provider-reported usage separately from OpenTelemetry. Compare it with the leaf `chat` spans, not the parent `invoke_agent` spans, which can carry aggregate usage. Neither the Studio count nor the number of inference spans is a count of physical HTTP attempts.

Telemetry is metadata-only by default: it omits prompts, completions, tool arguments and results, and hides private provider addresses and provider error descriptions.

If the filter is empty, confirm that you opened the dashboard for the current AppHost, that ordinary Studio spans arrive, and that your selected time range includes a real Foundry run. Check that the toolbar shows your deployment rather than **Not configured**, and that the deployment supports the Responses API and function calling.

If a worker is unavailable, check all four resources and their health in Aspire. Launching Web alone does not supply service discovery. For HTTPS errors, check `dotnet dev-certs https --check --trust`. If settings changed, restart the whole AppHost. A direct anonymous request to a worker or MCP is expected to fail. Inspect the resource logs rather than retrying a paid run automatically.

### Capture prompts and responses (Development only)

To capture content in a local Development session, run `dotnet .\setup.cs` from the repository root and answer **Y** at the final telemetry prompt (Enter keeps the current value; N disables it). This stores `Observability:EnableSensitiveData` in the AppHost's User Secrets. Restart Studio for the change to take effect. While capture is active, Studio shows an amber **Sensitive telemetry enabled** indicator in every tab. To try it once without changing the store, set the variable only for one session instead:

```powershell
$env:Observability__EnableSensitiveData = 'true'
try {
    aspire run --apphost '.\samples\03-SwarmStudio\SwarmStudio.AppHost\SwarmStudio.AppHost.csproj'
}
finally {
    Remove-Item Env:\Observability__EnableSensitiveData
}
```

This opt-in can expose user prompts, agent instructions, model responses and tool arguments/results to the configured exporter. Use only synthetic data and a trusted local collector, and never enter credentials or private data. Do not retain or share raw traces. The setting is ignored outside Development, and the indicator reflects that effective state. Run `setup.cs` again and answer **N** to turn it off.
