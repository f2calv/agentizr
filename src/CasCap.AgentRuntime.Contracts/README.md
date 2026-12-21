# CasCap.AgentRuntime.Contracts

Versioned request and response DTOs for .NET 10 and .NET 11 applications calling the CasCap multi-tenant Agent
Runtime HTTP API. The contracts carry execution, conversation-state and definition-administration
messages without trusting caller-supplied tenant or actor identity.

## Installation

```powershell
dotnet package add CasCap.AgentRuntime.Contracts
```

The source targets `net10.0` and `net11.0`. Applications using `CasCap.AgentRuntime.Client` receive it
transitively. Use a stable .NET 11 SDK for source development; installed packages use their selected
target's runtime.

The source also contains the browser-neutral
[`RuntimeLoggingControls`](https://github.com/f2calv/agentizr/blob/main/src/CasCap.AgentRuntime.Contracts/RuntimeConfiguration/RuntimeLoggingControls.cs) contract used by the
optional [logging editor](https://github.com/f2calv/agentizr/blob/main/docs/runtime-configuration-management.md), outside the
versioned execution API. Its minimum is a typed enum serialized with the existing string names;
it contains no credentials, provider configuration or Serilog/database dependency.

## Usage

Types live in `CasCap.AgentRuntime.Contracts.V1`. A minimal run request is:

```csharp
using CasCap.AgentRuntime.Contracts.V1;

var request = new RunAgentRequest
{
    SessionId = "conversation-example",
    Input = "Summarize the available capabilities.",
};
```

Send it to `POST /api/v1/agents/{agentName}/runs` through an authenticated HTTP client.

## Version 1

[`RunAgentRequest`](https://github.com/f2calv/agentizr/blob/13aa4a19180b9dbd0f14fa08fbf95f67039b69f0/src/CasCap.AgentRuntime.Contracts/V1/RunAgentRequest.cs)
carries a caller-owned session identifier, text, optional binary input with its
MIME type, and one-turn session bypass. The agent name is part of the route, and tenant identity
deliberately does not appear in the body: the server derives it from the authenticated request
context.

[`RunAgentResponse`](https://github.com/f2calv/agentizr/blob/13aa4a19180b9dbd0f14fa08fbf95f67039b69f0/src/CasCap.AgentRuntime.Contracts/V1/RunAgentResponse.cs)
returns output, definition/model identity, timing, provider usage, tool-call
names, tool-produced attachments, and structured delegation/compaction events. Tool arguments and
provider/host property bags are returned only when the authenticated caller explicitly enables
diagnostic details. Session summaries expose sizes and message counts without raw state.
`SessionId` accepts 1–200 characters and `Input` 1–100,000. `BinaryContent` is JSON Base64,
accepts at most 20 MiB decoded, and must be paired with `MimeType`.

[`RunAgentStreamItem`](https://github.com/f2calv/agentizr/blob/13aa4a19180b9dbd0f14fa08fbf95f67039b69f0/src/CasCap.AgentRuntime.Contracts/V1/RunAgentStreamItem.cs)
carries delegation and compaction events as they occur, followed by the final
`RunAgentResponse`, so callers can update progress indicators without owning runtime execution.
The streaming endpoint is `POST /api/v1/agents/{agentName}/runs/stream` and returns an incremental
JSON array rather than Server-Sent Events.

Session-control contracts inspect and reset active state, compact history, manage named snapshots,
and replace complete per-session model, instruction, and persistence overrides. They expose
structured summaries rather than raw Agent Framework session JSON.
[`AgentInstructionsResponse`](https://github.com/f2calv/agentizr/blob/13aa4a19180b9dbd0f14fa08fbf95f67039b69f0/src/CasCap.AgentRuntime.Contracts/V1/AgentInstructionsResponse.cs)
reports the effective instructions and whether an override supplies them.

Definition-management contracts publish immutable schema-versioned JSON documents, inspect snapshot
and activation history, and activate or roll back versions separately. Tenant and actor identity
never appear in request DTOs; the server derives both from authenticated claims.

[`EvaluateAgentDefinitionRequest`](https://github.com/f2calv/agentizr/blob/13aa4a19180b9dbd0f14fa08fbf95f67039b69f0/src/CasCap.AgentRuntime.Contracts/V1/EvaluateAgentDefinitionRequest.cs)
accepts 1–50 scenarios, 1–10 repetitions (default `1`), and a
`MinimumPassRate` from `0` to `1` (default `1`). Each scenario supplies answer expectations,
required/forbidden tool names and optional fixture responses. Activation can carry this request as
[`ActivateAgentDefinitionRequest.Evaluation`](https://github.com/f2calv/agentizr/blob/13aa4a19180b9dbd0f14fa08fbf95f67039b69f0/src/CasCap.AgentRuntime.Contracts/V1/ActivateAgentDefinitionRequest.cs);
deactivation is a separate reason-bearing request.

## Knowledge and Discovery

The contracts also define `SearchKnowledgeRequest`, `SearchKnowledgeResponse` and bounded
passage/source-span DTOs for the separate `agent.knowledge.search` surface. Search requests cannot
choose a tenant, collection or embedding profile. Matches contain reviewed text, document/generation/
chunk identities, a source hash and physical-page/Markdown-block spans, not Blob URLs.
These contracts support explicit retrieval; they do not automatically ground agent
runs or realtime calls.
Document metadata is bounded to 16,384 UTF-16 code units of compact, key-sorted,
Unicode-preserving canonical JSON, including required JSON/HTML-safe escapes. Equivalent wire
escaping and insignificant whitespace do not consume additional metadata allowance.

Discovery DTOs report active, explicitly discoverable agents and caller-specific text/voice
capabilities. Realtime capabilities report voice, knowledge tools and retention availability.
Opt-in realtime tool-activity DTOs contain bounded names, status and timing, never arguments or results.

## Migrating from 1.8

Version **1.9.0** adds optional lifecycle negotiation, deadline and interruption fields.
Retained calls require fresh consent to `retentionLifetime: "noAgeExpiry"`. Do not reuse
time-limited consent. Refresh the policy and request a new choice after a stale preview.
See the [voice protocol](https://github.com/f2calv/agentizr/blob/main/docs/realtime-conversations.md#negotiated-call-lifecycle).

## Migrating from 1.7

Version **1.8.0** uses minor numbering by an explicit, release-specific decision despite these
breaking DTO and HTTP JSON/filtering changes. It is not a drop-in compatible update.

`SearchKnowledgeRequest.MaximumCefrLevel` is replaced by `MetadataFilters`, an exact string-value
filter map intersected with definition-owned restrictions. `KnowledgePassageResponse.CefrLevel`
is replaced by the application-owned JSON `Metadata` object. Update serialized request/response
handling as well as compiled consumers; unchanged `/api/v1` routes do not preserve those old members.
Classification and level vocabulary belong to the consuming application, not the runtime.

## Documentation

- [Endpoint and permission reference](https://github.com/f2calv/agentizr/blob/main/src/CasCap.App.Server/README.md#public-surface)
- [Runtime source and project catalogue](https://github.com/f2calv/agentizr)
- [License](https://github.com/f2calv/agentizr/blob/main/LICENSE)
