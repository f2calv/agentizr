# agentizr

agentizr is a multi-tenant AI agent runtime with a typed client for .NET 10 and .NET 11 applications. It hosts agents backed by
OpenAI-compatible servers including llama.cpp, Azure OpenAI or optional Ollama, with a versioned HTTP API and typed client for
execution, conversation state and controlled definition publication.

[![CI status](https://github.com/f2calv/agentizr/actions/workflows/ci.yml/badge.svg?branch=main)](https://github.com/f2calv/agentizr/actions/workflows/ci.yml)

## Packages

| Package | Purpose | NuGet |
| --- | --- | --- |
| [CasCap.AgentRuntime.Client](src/CasCap.AgentRuntime.Client/README.md) | Typed execution and definition-administration clients | [![NuGet version](https://img.shields.io/nuget/v/CasCap.AgentRuntime.Client)](https://www.nuget.org/packages/CasCap.AgentRuntime.Client) |
| [CasCap.AgentRuntime.Contracts](src/CasCap.AgentRuntime.Contracts/README.md) | Versioned request and response DTOs | [![NuGet version](https://img.shields.io/nuget/v/CasCap.AgentRuntime.Contracts)](https://www.nuget.org/packages/CasCap.AgentRuntime.Contracts) |

Version **1.9.0** adds [negotiated voice controls](docs/realtime-conversations.md#negotiated-call-lifecycle).
Despite the minor version, custom [client implementations](src/CasCap.AgentRuntime.Client/README.md#migrating-from-18)
must implement new methods. Retained calls require fresh consent to text storage without automatic expiry.

Version **1.8.0** deliberately uses minor numbering despite breaking DTO, client binary and HTTP
JSON/filtering compatibility with 1.7. This release-specific versioning exception does not make
the changes nonbreaking. Upgrade consumers together and follow the
[client](src/CasCap.AgentRuntime.Client/README.md#migrating-from-17) and
[contracts](src/CasCap.AgentRuntime.Contracts/README.md#migrating-from-17) migration notes;
unchanged `/api/v1` routes do not preserve the removed members.

## Quick Start

### Connect an Application

Use an existing configured runtime and an identity mapped to its tenant. The
[typed client](src/CasCap.AgentRuntime.Client/README.md) registers
[`IAgentRuntimeClient`](https://github.com/f2calv/agentizr/blob/13aa4a19180b9dbd0f14fa08fbf95f67039b69f0/src/CasCap.AgentRuntime.Client/Abstractions/IAgentRuntimeClient.cs)
through `AddAgentRuntimeClient()`; authentication handlers belong to your application. Install it
with `dotnet package add CasCap.AgentRuntime.Client`.

The smallest execution request is:

```http
POST https://runtime.example.com/api/v1/agents/assistant/runs
Content-Type: application/json

{
  "sessionId": "conversation-example",
  "input": "Summarize the available capabilities."
}
```

Authenticated deployments require a caller-supplied bearer token with `agent.execute`. The response
contains output text, model and definition identity, usage, timing, tool calls and execution events.
Use `/runs/stream` for live events followed by the final response.

### Run from Source

Use a stable .NET 11 SDK and the test runner selected by [global.json](global.json). Release builds
use published dependencies and need no adjacent checkouts. EF Core, its PostgreSQL provider and
the EF command-line tool use the compatible 11.x family:

```powershell
dotnet build agentizr.Release.slnx --configuration Release
$env:ASPNETCORE_ENVIRONMENT = 'Development'
$env:ASPNETCORE_URLS = 'http://localhost:5090'
dotnet run --project src\CasCap.App.Server\CasCap.App.Server.csproj --configuration Release --no-launch-profile
```

The tracked defaults start an empty host: `/status` identifies it and `/healthz` reports host health.
In Development, `/` opens the [administration frontend](docs/administration-frontend.md) without
sign-in.
Both build configurations can embed the [typed runtime logging editor](docs/runtime-configuration-management.md)
behind explicitly configured host-wide operator permissions.
The opt-in document-ingestion/review pipeline is also available in Release using published Common
5.3.0 and Azure 2.1.1 dependencies. Processing and indexing remain disabled by default; this build
support does not complete live GPU acceptance or live RAG acceptance. Protected search and a bounded,
opt-in [A1 realtime knowledge pilot](docs/document-rag-lifecycle.md#bounded-a1-realtime-pilot)
are deployed and explicitly enabled for one A1 pilot. One delegated retrieval and an
operator-reported phone lesson succeeded; broader grounding, abstention, revocation and
cost/latency acceptance remain incomplete. Tracked defaults remain disabled.
Before running an agent, add the [Development configuration](src/CasCap.Backend/README.md#configuration-examples)
and start its model provider. A health response does not verify provider, database or Redis readiness.
Outside Development, PostgreSQL and JWT tenancy are mandatory; Redis is an optional cache.

For local persistence debugging and integration-test infrastructure, use the
[Compose dependencies](docker-compose.yml) and [persistence setup](docs/persistence.md#local-development-and-tests). They do not
require a GPU or model downloads.

### Provider Terminology

llama.cpp is the preferred self-hosted runtime; Ollama remains an optional self-hosted alternative,
not another name for the same server. Keep runtime, protocol and connector names distinct:

| Runtime | Interface used by Agentizr | Chat connector/configuration |
| --- | --- | --- |
| llama.cpp | OpenAI-compatible `/v1/...` | OpenAI client with `Type=OpenAI` |
| Ollama | Ollama-native `/api/...` | OllamaSharp with `Type=Ollama` |

[`Microsoft.Extensions.AI`](https://learn.microsoft.com/en-us/dotnet/ai/microsoft-extensions-ai)
provides provider-neutral abstractions; its
[OpenAI client adapter](https://learn.microsoft.com/en-us/dotnet/ai/ichatclient#implementation-examples)
does not require the OpenAI cloud service. The
[llama.cpp server](https://github.com/ggml-org/llama.cpp/blob/master/tools/server/README.md)
exposes OpenAI-compatible routes. [Ollama also supports a subset of that API](https://docs.ollama.com/api/openai-compatibility),
but Agentizr's native Ollama adapter is not interchangeable with its llama.cpp adapter.

Use `llama.cpp` in prose, `LlamaCpp` in C# names and `llama-cpp` in deployment identifiers.
Keep valid `Ollama` classes, files and configuration values for the actual native integration.
Compatibility is capability-specific: chat support does not prove embedding, vision or structured
response support. The [RAG lifecycle](docs/document-rag-lifecycle.md) distinguishes offline adapter
coverage from deployed Azure acceptance and pending live GPU embedding acceptance.

### Local AI Provider Profiles

Docker Compose runs one Agent Runtime with multiple configuration-backed providers and
provider-specific agent definitions. Both provider profiles request an NVIDIA GPU; use a Docker
host with NVIDIA container GPU support. Profiles choose which local provider containers start:

```powershell
# llama.cpp model router: Qwen3.5 4B Q5 text plus 0.8B vision on demand
docker compose --profile llama-cpp up

# Ollama: Qwen3.5 4B
docker compose --profile ollama up

# Both providers (requires enough GPU capacity for both servers)
docker compose --profile all up
```

See the [Compose header](docker-compose.yml) for endpoints and startup behavior. Run
`llamacpp` or `ollama` to select a provider through the existing agent route. The runtime waits
for the selected model provider; Ollama also completes model initialization first. On small
GPUs, run only one provider profile at a time. Debug project references require adjacent
`CasCap.Common` and `CasCap.Api.Azure` checkouts; Compose mounts them read-only and builds in its
container-local workspace.

Agent definitions currently select one provider. Runtime overrides may change model and instructions,
but the run API does not accept an arbitrary provider selector. Switching providers for one logical
agent therefore means invoking a provider-specific agent name or publishing and activating a new
definition version. The execution factory and publication policy accept `Ollama`, `AzureOpenAI`
and `OpenAI`; there is no dedicated Azure AI Foundry provider implementation.

## Projects

| Component | Purpose | Delivery |
| --- | --- | --- |
| [CasCap.App.Server](src/CasCap.App.Server/README.md) | Runtime lifecycle, role composition and administration frontend shell | ASP.NET Core application |
| [CasCap.Backend](src/CasCap.Backend/README.md) | Execution orchestration, administration, HTTP/MCP adapters, document processing and persistence policy | Internal .NET 11 library |
| [CasCap.Data](src/CasCap.Data/README.md) | EF Core context, entities, migrations and shared Data Protection key model | Internal .NET 11 persistence library |
| [CasCap.App.Client](src/CasCap.App.Client/README.md) | Browser administration frontend and its API contracts | Blazor WebAssembly client served by the server |
| [CasCap.AgentRuntime.Client](src/CasCap.AgentRuntime.Client/README.md) | Typed execution and administration clients | Packable .NET 10/.NET 11 library |
| [CasCap.AgentRuntime.Contracts](src/CasCap.AgentRuntime.Contracts/README.md) | Version 1 wire DTOs | Packable .NET 10/.NET 11 library |
| [CasCap.AgentRuntime.Execution](src/CasCap.AgentRuntime.Execution/README.md) | Model clients, tools, delegation and history reduction | Internal project |
| [CasCap.AgentRuntime.Evaluation](src/CasCap.AgentRuntime.Evaluation/README.md) | Fixture tools, grading and recording for definition evaluation | Internal project |
| [CasCap.App.Server.Tests](src/CasCap.App.Server.Tests/README.md) | Protocol, tenancy, state and persistence coverage | Contributor tests; external cases need opt-in/setup |
| [CasCap.Backend.Tests](src/CasCap.Backend.Tests/README.md) | Application unit tests and offline migration/model discovery | Contributor tests; retained-document review is opt-in |
| [CasCap.AgentRuntime.Execution.Tests](src/CasCap.AgentRuntime.Execution.Tests/README.md) | Provider, tool and compaction coverage | Contributor tests; local model cases are opt-in |
| [CasCap.AgentRuntime.Evaluation.Tests](src/CasCap.AgentRuntime.Evaluation.Tests/README.md) | Offline grading, sandbox and synthetic report coverage | Credential-free contributor tests |
| [agentizr chart](charts/agentizr/README.md) | Runtime and external migration workloads | Helm umbrella chart |
| [agentizr-dashboards](charts/agentizr-dashboards/README.md) | Execution health dashboard | Bundled Helm subchart |

## Configuration

Configuration uses the shared hosting configuration chain, including optional local JSON,
user secrets, environment variables and optional Key Vault. See the
[host configuration reference](src/CasCap.Backend/README.md#configuration) for names and examples.
`AppConfig` supplies public-safe telemetry defaults in code.

`AgentRuntimeConfig` provides a read-only Development bootstrap adapter. Outside Development,
PostgreSQL owns immutable schema-versioned JSONB definition snapshots and an active-version pointer;
Redis caches immutable definition contents and briefly caches active pointers with bounded expiry.
Provider API keys remain separate from stored `AgentDefinition` values
and must arrive through a private configuration provider.

Outside Development, `TenantAuthenticationConfig` must enable JWT validation with a trusted
authority and audience. Validated caller application identifiers (the `azp` claim by default) map
to logical tenants through an explicit allowlist. Execution requires the `agent.execute` permission;
definition administration uses separate read, publish and activate permissions. Permissions may
arrive through delegated `scope`/`scp` claims or application `roles`. Optional Redis is configured
through `CasCap:CachingConfig:RemoteCacheConnectionString`. PostgreSQL owns sessions, snapshots and
overrides; a durable revision check selects Redis-cached payloads when available. Provider and logical MCP
credentials remain in the final private configuration provider.

Development bootstrap definitions and credentials use immutable startup options. Every state key
includes the definition version, so activating a different PostgreSQL version selects a fresh
namespace while the previous version's durable state remains available for rollback.

Definition publication appends an inactive immutable snapshot. Activation alone advances the active
pointer and appends actor/reason audit history.

Remote MCP tool definitions carry only a logical credential name. The runtime resolves its
tenant-scoped Authorization header from private configuration and creates/disposes the authenticated
MCP client per run.

Development may omit JWT and PostgreSQL. It then uses the configured default tenant and process-local
state for single-process work. Production requires JWT and PostgreSQL. See
[high availability](docs/high-availability.md) for multi-replica coordination and
[persistence](docs/persistence.md) for opt-in PostgreSQL conversation/tool history.

Set `AppConfig__OtlpExporterEndpoint` to an OTLP gRPC endpoint to enable OpenTelemetry export. When it is unset, the shared hosting library skips OpenTelemetry registration.

## System Context

agentizr is one runtime that applications call to execute tenant-scoped agents, and that operators
use to publish agent definitions. The [architecture drilldown](docs/architecture.md) opens this box
into its containers and components.

```mermaid
flowchart LR
    classDef system fill:#dbeafe,stroke:#1d4ed8,color:#1e3a8a
    classDef person fill:#ede9fe,stroke:#6d28d9,color:#2e1065
    classDef external fill:#fef3c7,stroke:#d97706,color:#78350f

    app([Consuming application]):::person -->|"run API, JWT"| agentizr[agentizr<br/>multi-tenant agent runtime]:::system
    operator([Operator]):::person -->|"administration UI and API"| agentizr
    idp[Identity provider]:::external -.->|"issues tokens"| app
    agentizr -->|"chat completions"| models[Model providers<br/>OpenAI-compatible, Azure OpenAI, Ollama]:::external
    agentizr -->|"tool calls"| mcp[Remote MCP servers]:::external
    blob[Azure Blob Storage<br/>and event queue]:::external -->|"document events"| agentizr
    agentizr -->|"embeddings, preparation"| ai[Embedding and document AI providers]:::external
    agentizr -->|"OTLP"| otel[Telemetry backend]:::external
    agentizr -->|"provider and MCP credentials"| secrets[Private configuration provider]:::external
```

Execution callers and definition administrators use separate permissions. PostgreSQL owns
definitions, runtime state and optional debugging history; Redis caches payloads, not credentials.

## Runtime Boundaries

The host serves its administration frontend but does not acquire tokens for API callers. Deployments supply
tenant mappings, allowed provider/tool authorities, credentials and initial definitions.

The version 1 HTTP routes accept optional binary content and session bypass, and return model identity,
finish reason, timing, token usage, tool-call names, attachments, and structured delegation and
compaction events. Chat-channel delivery and presentation remain the consuming application's
responsibility.

Agent discovery is explicitly enabled per definition and reports caller-specific text and voice
capabilities. Document retrieval uses definition-owned exact metadata filters; applications own
their classification vocabulary. Current document access and answer-retention policy are editable
separately from immutable review and embedding generations.

Tools resolve from the current tenant's agent definition. In-process service tools are resolved from
the request scope, remote MCP clients are owned and disposed per run, and sub-agent tools recursively
resolve definitions and credentials through the same tenant-scoped stores.

## Development

The central [spec-driven development guide](https://github.com/f2calv/.github/blob/main/docs/spec-driven-development.md)
explains when to fix directly and when to write a specification first.

For substantial changes, the optional [Spec Kit](https://github.github.io/spec-kit/installation.html)
setup uses Copilot skills and Bash helpers. In Linux or WSL with Git and `uv`, run
`uv tool install --python 3.15 'specify-cli==1.5.1'` and `export PATH="$(uv tool dir --bin):$PATH"`.
From the repository root, check `specify version`, `specify integration status` and
`specify workflow list`. The scaffold is already included; do not rerun initialization.
Review the [project constitution](.specify/memory/constitution.md) before `/speckit-specify`.
Small fixes can use Copilot directly. For CLI planning, use a Linux-native Copilot CLI.
Set `COPILOT_SKILLS_DIRS` to the absolute path of the shared skills directory in that shell
and verify both project and shared skills with `copilot skill list`.

For Debug builds, place `CasCap.Common` and `CasCap.Api.Azure` checkouts beside this repository:

```powershell
dotnet build agentizr.Debug.slnx --configuration Debug
```

The test project READMEs above describe categories, source-declared counts, prerequisites and
explicit execution commands. The server suite includes Docker-backed PostgreSQL cases and an
opt-in live-runtime case; it is not entirely credential-free.

The container build/deploy wrappers additionally require PowerShell 7.4+, Docker and the shared
`containers-workflows` scripts, installed as a Copilot skill or available in the adjacent central
`.github` checkout. Build the Debug image with adjacent project references:

```powershell
.\build.ps1
```

Copy `deploy.local.psd1.example` to the gitignored `deploy.local.psd1` and set the private GitOps
repository and Application path. The example enables the EF model-drift preflight and leaves
GitOps changes uncommitted. Preview before an explicitly authorized deployment:

```powershell
.\deploy.ps1 -WhatIf
.\deploy.ps1 -Chart -NoCommit
```

The second command publishes a Debug image and chart and patches the Application; it is not a
dry run. `-NoCommit` prevents GitOps commit/push, not publication or manifest edits.
Do not pass a live database connection merely to check model drift: the design-time factory
can use a non-routable connection because this check does not apply schema.

The chart's `migrate` alias runs `agentizr --migrate` as an external Job; the
[chart example](charts/agentizr/README.md#usage) shows Argo CD PreSync annotations.

Releases from `main` build the Release `Dockerfile` and publish the image and chart to GHCR under
the release version. The Debug wrappers above remain for testing changes to adjacent libraries
before they are published.
The runtime never applies migrations during normal startup.

## Observability

Agent execution metrics use the `agentizr` meter by default and export through the configured OTLP
endpoint. They cover run outcomes and latency, time to first token, provider-reported tokens,
tool calls, and runs whose answer leaked reasoning markup (`<think>` tags) that the runtime removed.
Every series is partitionable by tenant and active definition; bounded provider and
model names are included when a definition resolves. Prompt text, output text, session identifiers,
tool arguments, caller identifiers, and credentials are never metric labels.

HA persistence instruments cover session ownership/contention, cache hits and PostgreSQL fallback,
durable write latency/failures, session continuation and opt-in archive outcomes. These use tenant
and bounded operation/outcome dimensions, not definition/provider/model labels.
See [HA observability](docs/high-availability.md#observability) and the
[Agentizr dashboard](charts/agentizr-dashboards/README.md).

The [`agentizr-dashboards`](charts/agentizr-dashboards/README.md) subchart ships the
`Agentizr` Grafana dashboard with tenant, agent, provider, and model selectors inside the
application chart. It is enabled by default and can be disabled with `dashboards.enabled=false`.

## Documentation

- [Architecture](docs/architecture.md): containers, runtime host components, the code map and the
  execute-run scenario.
- [Authentication](docs/authentication.md): caller identities, token-to-tenant mapping,
  permissions, realtime call sign-in and the runtime's outbound credentials.
- [Administration Frontend](docs/administration-frontend.md): how the browser client, the host and
  the administration API fit together, sign-in, and publish versus activate.
- [High Availability](docs/high-availability.md): session ownership, definition freshness, failure
  semantics and the prerequisites for a multi-replica rollout.
- [Session Compaction](docs/session-compaction.md): per-provider compaction settings, and the
  measurements of how history size affects local and hosted model latency.

## License

This project is released under the [MIT License](LICENSE).
