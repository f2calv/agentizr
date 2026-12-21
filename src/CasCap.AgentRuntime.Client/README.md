# CasCap.AgentRuntime.Client

Typed HTTP execution and definition-administration clients for .NET 10 and .NET 11 applications using the
CasCap multi-tenant Agent Runtime. The application owns authentication, resilience and presentation;
the runtime owns agent execution and session state.

## Installation

```powershell
dotnet package add CasCap.AgentRuntime.Client
```

The source targets `net10.0` and `net11.0` and depends on `CasCap.AgentRuntime.Contracts`.
Use a stable .NET 11 SDK for source development; installed packages use their selected target's runtime.

## Usage

In an existing Generic Host application (with `Microsoft.Extensions.Hosting` referenced), use the
connection options below in the application's configuration:

```csharp
using CasCap.AgentRuntime.Client.Abstractions;
using CasCap.AgentRuntime.Contracts.V1;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddAgentRuntimeClient();
using var host = builder.Build();

var client = host.Services.GetRequiredService<IAgentRuntimeClient>();
var response = await client.RunAgentAsync(
    "assistant",
    new RunAgentRequest
    {
        SessionId = "conversation-example",
        Input = "Summarize the available capabilities.",
    },
    CancellationToken.None);
Console.WriteLine(response?.OutputText);
```

Add a caller-owned authentication handler to the returned `IHttpClientBuilder` for authenticated
deployments. The token needs `agent.execute` and its application identity must map to a runtime
tenant. The snippet does not acquire a token.

## Configuration Examples

Minimal connection settings:

```json
{
  "CasCap": {
    "AgentRuntimeClientOptions": {
      "BaseAddress": "https://runtime.example.com/"
    }
  }
}
```

With an explicit timeout:

```json
{
  "CasCap": {
    "AgentRuntimeClientOptions": {
      "BaseAddress": "https://runtime.example.com/",
      "TimeoutMinutes": 15
    }
  }
}
```

`BaseAddress` is required. `TimeoutMinutes` defaults to `10` and accepts `1`–`60`. Both client
registrations bind and validate these same options at startup.

## Execution and Sessions

Register [`IAgentRuntimeClient`](https://github.com/f2calv/agentizr/blob/13aa4a19180b9dbd0f14fa08fbf95f67039b69f0/src/CasCap.AgentRuntime.Client/Abstractions/IAgentRuntimeClient.cs)
with `AddAgentRuntimeClient()` and configure
`CasCap:AgentRuntimeClientOptions:BaseAddress` and optional `TimeoutMinutes`. The registration returns
an `IHttpClientBuilder`; authentication and resilience belong to the consuming application and are
attached through that pipeline.

`RunAgentAsync` returns `null` when the named agent is unavailable to the authenticated tenant and
throws for other non-success responses. Session methods inspect/reset/compact active state, manage
named snapshots, and get or replace complete per-session runtime overrides without exposing raw
session JSON. `GetInstructionsAsync` returns the effective instructions, or `null` when the agent is
unavailable or its tenant has not enabled instructions disclosure.

`StreamAgentAsync` incrementally yields live delegation/compaction events and then the final response
using a streamed JSON response. Callers opt into tool arguments and property bags through
`RunAgentRequest.IncludeDiagnosticDetails` only when their diagnostic destination is operator-controlled.
Unlike `RunAgentAsync`, streaming throws on any non-success response, including 404. The stream
is a JSON array consumed incrementally, not Server-Sent Events.

Overlapping turns or mutations of the same session return HTTP 409, surfaced as
`HttpRequestException` with `StatusCode=Conflict`. Reads remain available during a turn.
Do not automatically retry interrupted runs or streams: a provider or tool may already have
performed work. A stream that fails after its HTTP headers are sent terminates without a final
response rather than changing its status code.

## Document Knowledge

Use `SearchKnowledgeAsync` and `GetKnowledgePassageAsync` on
[`IAgentRuntimeClient`](https://github.com/f2calv/agentizr/blob/main/src/CasCap.AgentRuntime.Client/Abstractions/IAgentRuntimeClient.cs). These require a caller-owned token
with `agent.knowledge.search`, not merely `agent.execute` or `agent.realtime`. They return null on
404 and throw for other non-success responses.

Search sends one short query to the server's existing Azure embedding deployment only when an
eligible corpus exists; it is not automatically invoked by `RunAgentAsync` or every prompt.
Source previews do not invoke a model. Do not configure automatic retries for search: an uncertain
embedding call may already have incurred usage. Tenant, collection and profile are server-owned.
Responses contain bounded untrusted passages with protected generation/chunk references.
The [retrieval contract](https://github.com/f2calv/agentizr/blob/main/docs/document-rag-lifecycle.md#protected-search-and-source-previews)
describes limits and pending rollout/consumer gates.

### Migrating from 1.7

Version **1.8.0** uses minor numbering by an explicit, release-specific decision despite the
source, binary and HTTP contract breaks below. It is not a drop-in compatible update.

Rebuild consumers against the updated client and contracts together. `IAgentRuntimeClient` adds
`GetAgentsAsync` and `GetRealtimeToolActivityAsync`; custom implementations and test doubles must
implement them. `CreateRealtimeCallAsync` adds the optional `toolActivityEnabled` argument, changing
its CLR signature even when existing source calls omit it.

Knowledge requests replace `MaximumCefrLevel` with `MetadataFilters`; passage responses replace
`CefrLevel` with a JSON `Metadata` object. Move any level policy to the agent definition's exact
metadata filters and update callers to the same vocabulary. An empty filter set does not impose
a level ceiling. The HTTP route prefix remains `/api/v1`; it does not imply the old DTO shape.

## Definition Administration

Register [`IAgentDefinitionAdminClient`](https://github.com/f2calv/agentizr/blob/13aa4a19180b9dbd0f14fa08fbf95f67039b69f0/src/CasCap.AgentRuntime.Client/Abstractions/IAgentDefinitionAdminClient.cs)
separately with `AddAgentDefinitionAdminClient()`. It publishes
inactive immutable snapshots, reads active/version/history state, activates or rolls back versions,
evaluates fixture scenarios, deactivates active definitions, and reads activation audit history.
Attach control-plane credentials carrying definition scopes to that client; execution workloads
need not receive those permissions.

| Operation | Permission |
| --- | --- |
| Snapshot and history reads | `agent.definition.read` |
| Publish | `agent.definition.publish` |
| Evaluate, activate, roll back or deactivate | `agent.definition.activate` |

The server can require a passing evaluation before activation. Deactivation requires a reason and
is refused while another active agent delegates to the target.

## Realtime Voice Calls

`GetAgentsAsync` pages active tenant agents explicitly marked discoverable. It reports text and voice
capabilities for the caller; follow `NextOffset` until it is null, including after an empty page.
Discovery requires `agent.execute` or `agent.realtime` and does not grant either permission.

`CreateRealtimeCallAsync` sends a WebRTC SDP offer and returns the SDP answer and a runtime call id;
`EndRealtimeCallAsync` ends the call and returns its `RealtimeCallSummaryResponse` (end reason, duration, token
usage and optional estimated cost), including for a call the runtime already ended. Audio flows directly between
the client and the provider, while the runtime applies the agent's instructions and executes its allowlisted tools.
Both require `agent.realtime`.

Pass `toolActivityEnabled: true` only for an authenticated delegated login, then use
`GetRealtimeToolActivityAsync` to poll bounded tool names, statuses and timing. Arguments, results
and provider identifiers are excluded; only the login that opted in can read the activity.

### Migrating from 1.8

Version **1.9.0** uses minor numbering despite a breaking interface addition. Upgrade both
packages together. Implementations and test doubles of `IAgentRuntimeClient` must add
`GetRealtimeCapabilitiesAsync`, `CheckRealtimeResumeAsync`, the request-based
`CreateRealtimeCallAsync` overload, `SendRealtimeLifecycleAsync`, `GetRealtimeSummaryAsync`
and `EndInactiveRealtimeCallAsync`.

Preview the current policy before starting a negotiated call. Obtain fresh consent before
retaining text. Read the summary without ending the call when settlement is pending.
See the [lifecycle protocol](https://github.com/f2calv/agentizr/blob/main/docs/realtime-conversations.md#negotiated-call-lifecycle).

## Documentation

- [Runtime source and project catalogue](https://github.com/f2calv/agentizr)
- [Host APIs and configuration](https://github.com/f2calv/agentizr/blob/main/src/CasCap.App.Server/README.md)
- [License](https://github.com/f2calv/agentizr/blob/main/LICENSE)
