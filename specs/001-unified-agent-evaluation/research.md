# Research: Unified Agent Evaluation Engine

## Current repository findings

- `CasCap.Backend/Services/AgentDefinitionEvaluator.cs` already runs one user question over an
  immutable definition, composes its real model-facing tools, substitutes fixtures for query and
  delegation tools, blocks actuating tools, and grades answer/tool outcomes.
- `AgentDefinitionAdministrationService` owns both standalone evaluation and optional
  activation-time evaluation. `AgentDefinitionsController` and
  `AdministrationDefinitionsController` expose separate machine and same-origin routes.
- The existing evaluator creates a fresh agent run for each scenario repetition. The execution
  extension creates a fresh `AgentSession` when none is supplied, so multi-turn replay can retain a
  session only within one trial and must create a new one for every case, repetition, tenant, and
  definition revision.
- `CasCap.AgentRuntime.Evaluation` owns fixture tool wrappers, deterministic grading, and tool-call
  observations. The Evaluation.Tests project separately owns synthetic provider summaries,
  temporary-file output, and a Wilson interval implementation.
- Existing result DTOs include answer text and an optional exception message. They remain unchanged
  for compatibility; the new comparison result must be separately versioned and redacted.
- Current reports are returned to the caller, not persisted. The existing typed client and HTTP
  protocol tests provide the consumer and compatibility boundaries.

## Decisions

### One shared trial engine, additive wire contracts

**Decision**: Adapt the existing single-question request internally into the common case/trial
model. Keep all existing request/response DTOs, endpoints, validation limits, defaults and
activation outcomes unchanged. Add separate versioned comparison preview and execute contracts,
routes and typed-client methods.

**Rationale**: This gives single questions, conversations and tool checks one grading path without
breaking current callers or changing the inactive-definition/activation boundary.

**Alternatives considered**: Replacing the existing request with a generalized pack would change
the public V1 shape; creating a separate runner or service would duplicate provider construction,
tool discovery and authorization.

### Trial isolation and replay

**Decision**: Each case/repetition/revision receives a new agent session and a clean run scope.
Within that trial only, seeded user/assistant messages are supplied as context and ordered follow-up
user turns continue the same session. Seeded messages are never submitted as new tool calls.
Accept only supported message roles and validate the complete pack before inference.

**Rationale**: The framework treats a session as provider/agent-specific continuation state.
Reusing it across cases or revisions would contaminate paired evidence. Explicit orchestration is
required for per-turn observations; query-only evaluation helpers do not model scripted histories.

**Alternatives considered**: Replaying all prior messages as new independent prompts loses
continuation behavior; sharing a session between trials invalidates clean comparisons.

### Offline and live tool surfaces

**Decision**: A versioned pack carries a pinned tool-surface manifest for offline replay. Live
preview may resolve dynamic MCP declarations only when the request explicitly permits discovery;
it lists the required capabilities but never credential values before approval. In every mode, actual writes and
delegation are intercepted, unknown tools fail closed, and only explicitly permitted runtime-owned
read-only built-ins may execute.

**Rationale**: Production function middleware can simulate calls while preserving tool declarations,
but interception guarantees are implementation-specific. Offline replay cannot depend on MCP
network discovery or credentials.

**Alternatives considered**: Discovering tools during offline replay violates its independence;
omitting schemas makes model-facing tool selection incomparable to production.

### Preview, approval, and bounded execution

**Decision**: Preview is a no-inference operation that resolves both immutable revisions, validates
the pack and tool capabilities, and returns a canonical plan digest, assumptions, capability gaps,
worst-case model request count, elapsed-time bound, spend bound, pricing/model revisions, and an
expiry. Execution requires the operator to submit that exact digest with the unchanged comparison
inputs. Execute sequentially: complete baseline trials before candidate trials, preserving
completed results if cancelled. Enforce request, wall-clock and spend reservations before every
provider, calibration, retry and judge request. Reserve at a conservative maximum per call rather
than treating missing usage as zero.

For paid providers, a run is refused unless pinned pricing and a conservative input/output upper
bound are available. Any automatic provider retry must be visible to the budget guard; if the
provider adapter cannot expose/limit retries, paid comparison is unsupported for that configuration.
No provider substitution is allowed.

**Rationale**: Request counts alone cannot bound expense when one agent turn includes tool loops,
automatic retries, follow-ups, and independent judging. A preview digest binds consent to the exact
inputs and limits without persisting previews or results.

**Alternatives considered**: A single unpreviewed request cannot satisfy explicit approval;
post-call-only usage accounting can exceed a limit before it is detected; persisting report history
is explicitly outside this delivery.

### Deterministic checks and independent judgement

**Decision**: Deterministic per-turn checks are evaluated regardless of judge availability.
Optional rubric judgments use a separately configured judge, isolated from candidate identity and
production tools. Before each rubric is used, it must agree with all pinned manually reviewed
calibration examples, including positive and negative examples. A disagreement, malformed result,
or unavailable judge marks only that rubric inconclusive; other rubrics and known deterministic
failures remain intact. Rubric, judge model revision, calibration set, and result format are pinned.

**Rationale**: Independent semantic review can assess fluent but false answers while remaining
separate from candidate behavior; calibration failures must not erase reliable mechanical evidence.

**Alternatives considered**: Reusing the candidate model leaks treatment identity and invalidates
independence; averaging rubric failures with deterministic failures can hide mandatory violations.

### Canonical redacted report and no persistence

**Decision**: Return one versioned report containing paired evidence, conditions, per-check
verdicts, mandatory violations, incomplete/unrun counts, provider/revision usage and estimated
cost, and elapsed time. Serialize that same object as local machine-readable output; add a
Markdown formatter to the existing typed-client boundary. Exclude transcripts, tool arguments,
credentials, headers and raw provider/tool payloads. Keep common provider grouping and Wilson
interval logic shared with existing evaluation report examples.

**Rationale**: One canonical result prevents disagreement between JSON and human-readable exports.
Existing definition storage remains authoritative only for definitions; transient comparisons need
no schema migration or history retention.

**Alternatives considered**: Separate JSON and Markdown aggregation can disagree; server-side
history would add retention/privacy requirements and contradict the feature boundary.

## External technical references

- Microsoft Agent Framework [agent sessions and conversations](https://learn.microsoft.com/en-us/agent-framework/concepts/agents/conversations/session):
  create independent sessions and reuse only for continuation within one conversation.
- Microsoft Agent Framework [middleware](https://learn.microsoft.com/en-us/agent-framework/concepts/agents/middleware/)
  and [defining middleware](https://learn.microsoft.com/en-us/agent-framework/concepts/agents/middleware/defining-middleware):
  middleware can intercept invocation and return a fixture without calling the next handler; verify
  support for the exact configured agent/provider path rather than assuming universal interception.
- Microsoft Agent Framework [.NET evaluation](https://learn.microsoft.com/en-us/agent-framework/agents/evaluation):
  supports custom/deterministic evaluators and existing responses; scripted multi-turn replay still
  requires explicit orchestration.
- Microsoft Foundry [rubric evaluators](https://learn.microsoft.com/en-us/azure/foundry/concepts/evaluation-evaluators/rubric-evaluators)
  and [Agent Framework integration](https://learn.microsoft.com/en-us/agent-framework/integrations/by-component/evaluation/microsoft-foundry):
  use pinned evaluator/rubric versions and expert-reviewed examples; do not make a cloud service a
  prerequisite for deterministic evaluation.
- Microsoft [.NET agent usage API](https://learn.microsoft.com/en-us/dotnet/api/microsoft.agents.ai.agentresponse.usage?view=agent-framework-dotnet-latest):
  usage may be absent. Existing repository execution tests establish aggregate usage for its current
  tool loop, but provider-level retry accounting still needs to be verified at the outbound
  transport boundary.
- Microsoft [agent monitoring](https://learn.microsoft.com/en-us/azure/app-service/tutorial-ai-agent-monitoring-dotnet):
  OpenTelemetry can observe model calls; message content is sensitive and should remain disabled
  from exported telemetry for this feature.

## Research follow-up constraints

- Use the `AgentSession` APIs already compiled against the repository-pinned
  `Microsoft.Agents.AI` 1.29.0 package. Avoid adopting newer middleware APIs unless an implementation
  change demonstrates they are needed.
- Confirm each supported provider can enforce output limits and expose retries at the actual outbound
  request boundary. Unsupported combinations must be rejected before inference, not silently
  downgraded.
- Provider cost is an estimate based on a pinned price schedule and conservative token bounds, not
  an invoice. Report unknown usage or cost as unknown.
