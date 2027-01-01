# Resumable Voice Conversations

Realtime calls and resumable conversations have different lifetimes. A call owns a WebRTC audio
connection, tools, usage and a hard duration ceiling. An optional conversation retains only
bounded text context so a later call can continue the discussion with the same learner.
The [realtime architecture decision](adr-0002-realtime-voice-calls.md) owns call brokering.

## Contract

`GET /api/v1/agents/{agentName}/realtime/capabilities` uses the existing `agent.realtime`
policy. It reports `voiceEnabled`, `knowledgeToolsEnabled` and `retentionAllowed` for the
active definition in the caller's tenant, or 404 if there is no active definition. A known agent
without voice returns all three flags as false. The response is not cacheable and the check does
not start a call or invoke any provider or tool. For knowledge calls, the retention flag reads
current published documents and their saved retention settings within the caller's knowledge
access. It does not verify provider readiness or a specific conversation's eligibility.

The optional `realtime.learnerVoiceEnabled` setting controls new learner voice calls: `false` disables
them, while `true` enables them. An omitted or null value preserves legacy name-only voice access.
This setting does not affect text execution or existing calls. Realtime authentication and any
additional knowledge permission still apply.

`GET /api/v1/agents` lists active definitions in the caller's tenant whose version has
`isDiscoverable: true`. It requires either `agent.execute` or `agent.realtime`; discovery does not
grant either permission. Entries contain the agent name, display name, description and caller-specific
`textEnabled` and `voiceEnabled` capabilities. Voice also requires an enabled realtime configuration
and, for knowledge-enabled agents, a configured realtime binding and knowledge permission or an
available public reference. These flags do not guarantee provider readiness or capacity. Definitions
without the discovery flag remain accessible by name under their existing permissions. For
configuration-backed definitions, list the agent keys under `DiscoverableAgents`.
Responses are not cacheable. Each page scans at most 100 definitions, so `items` can be empty even
when `nextOffset` is present. Request subsequent pages using that offset until it is null; concurrent
definition changes can affect offset-based listings.

`POST /api/v1/agents/{agentName}/realtime/calls` accepts the existing `sdpOffer`, an opt-in
`retainConversation` boolean (default false) and an optional `conversationId` GUID from an earlier
response. A retained new call returns a new conversation reference; Resume submits that reference
with retention enabled. Both require fresh opt-in to `retentionLifetime: "noAgeExpiry"`.
Call IDs remain distinct and continue to identify hang-up requests.

`POST /api/v1/agents/{agentName}/realtime/resume-check` takes `conversationId` in the JSON body. It
returns the current capabilities with `resumeEligible`, without locking or updating the conversation.
Set `includeMessages` to also receive the retained text as ordered `role` and `text` pairs, so a client
can show it again. Messages are returned only to their owner and only while the conversation can be resumed.
A runtime without this option answers 400, so deploy it before clients that ask for messages. Creation checks access again and takes the exclusive lock.

Call creation returns an explicit 409 for stale terms, unavailable retention, missing/foreign history,
definition changes, overlapping use or a conversation reference submitted without retention.
Ordinary calls retain their existing contract, including 403 for a private knowledge call without
its additional search grant. Retention requires PostgreSQL plus authenticated issuer and user claims;
the in-memory development adapter does not pretend to provide durable resumption.

Retained setup waits up to twenty seconds for `session.updated` and acknowledgement of every
replayed item before returning SDP. Provider rejection, control loss or a readiness timeout ends
the new call and reports failure, never success with silently missing history.

Use the typed client's `CreateRealtimeCallRequest` overload to supply the accepted terms.
Older requests without them can still start non-retained calls. Real SDP offers must come
from the client's media engine; a standalone REST-client example is intentionally deferred rather
than documenting a synthetic offer as a successful call.

## Negotiated call lifecycle

For an identified caller and a reviewed voice definition, capabilities can include a
`lifecycle` preview. Confirm `maximumSeconds` and `limitReason` before capture. Submit
the preview's `version` as `lifecycleVersion` and its `policyRevision` on call creation.
A stale or incomplete negotiation returns 409: refresh the preview and ask again. Do not
silently replace Resume with a new conversation. Omitting negotiation does not remove limits.

`providerMaximumSeconds` is the verified upper bound. A shorter `serviceMaximumSeconds`
also applies. Unless `mandatoryLimitsOnly` is true, the agent's `maximumDurationMinutes`
can shorten that bound. Without a reviewed provider ceiling, ordinary definitions still
use their configured minute limit. Document access adds no time limit. Setup consumes
the allowance: use the confirmed `serverNowUtc` and `deadlineUtc`, accounting for transit.
Provider expiry can shorten the deadline; reconnecting cannot extend it.

Send ordered `POST /calls/{callId}/lifecycle` updates under the same realtime base path.
Start with `connected`, then report mute and connection transitions with increasing sequence
numbers. The owner confirms application (200), unknown delivery (202), conflict (409) or
confirmed rejection (422). Reconcile a pending mute using the same sequence, never by
inventing a second transition. Keep capture off until an explicit Unmute is confirmed.
Private notices, replay and reconnect alone do not request a tutor response.

At the mandatory deadline stop local media and read `GET /calls/{callId}/summary` within
the hang-up budget. A 202 is pending, not a final reason. Use `DELETE /calls/{callId}` for
explicit End or append `?reason=Inactivity` for a negotiated quiet stop. Only the owner
settles `MaximumDuration`, which takes precedence when the deadline is already due.

### Replies that leave both sides waiting

A model sometimes ends its turn with a comment such as "Well done" and asks nothing. Set
`realtime.continueStalledTurnSeconds` (1 to 30, off by default) on a definition with a
`providerMaximumSeconds` ceiling to recover from this:

1. When a reply finishes without a question mark at its end, the runtime asks the voice model for a one-word
   verdict outside the conversation: did the reply give the caller anything to do? No phrase list is involved,
   so it works in any language. The check is text only and counts towards the call's usage.
2. If not, and the caller stays silent for that many seconds after hearing the whole reply, the runtime adds a
   private notice and requests one more reply.

Each caller turn gets at most one check and one continuation. New speech, mute, a lost connection, a tool call
and the final minute all cancel it. Missing playback never triggers it. A wrong verdict makes the model repeat
the open question, because the notice asks for that first.

The provider can also refuse a reply request while another reply is active. The runtime repeats the request when
that reply ends, unless the caller has spoken again.

## Optional Tool Activity

Set `toolActivityEnabled` on call creation to request runtime-confirmed tool metadata; it defaults
to false and requires an authenticated delegated caller identity. The response acknowledges the
choice. `GET /api/v1/agents/{agentName}/realtime/calls/{callId}/tool-activity` requires the same
tenant, agent and caller, returns 404 for an unavailable or foreign call, and is not cacheable.
It contains only sequence, invocation, allowlisted tool name, outcome, call-relative time and duration:
never arguments, results, transcripts or provider call IDs.

The runtime retains at most 100 events per call. Other replicas see updates on the five-second
lease renewal; the controlling replica can respond immediately. Ended records are purged after
approximately ten minutes, subject to maintenance and storage availability. An ended call without
the owner's final snapshot is explicitly marked incomplete. Activity is independent of conversation
retention. Apply the additive database migration before deploying a runtime with this feature;
publish the updated client and contracts before building Release consumers.

## Storage And Isolation

Voice projections reuse `agent_runtime.agent_states`, its revision mechanism and its exact
connection-bound PostgreSQL session lock. They use a separate `voice` key namespace and schema
version, never the text-session codec, snapshots or text history.

- Tenant and caller identity come from validated authentication claims, not request DTOs.
- The opaque reference is further qualified by issuer, subject and agent. Possession of another
  user's reference does not authorize reading or resuming their conversation.
- One call holds the conversation lock for its lifetime, preventing two replicas from extending
  the same conversation concurrently. This uses one database connection per retained active call;
  include those connections in runtime capacity and pool sizing.
- A call-owned scope captures the tenant before the HTTP setup request ends.
- Replay is refused after a definition version change; current instructions and allowlists cannot
  accidentally inherit incompatible previous context.
- Voice reads bypass Redis and check the durable projection directly.

Conversation text uses the existing state schema. The document-policy migration adds only
access/retention fields to document metadata. Existing call records continue to store usage and
summaries, not conversation text.

## Retention And Replay

Retention is opt-in. The projection holds at most 40 utterances and 32,768 text characters, removing
oldest whole utterances when either bound is exceeded. A single utterance over 16,384 characters
fails the retained call rather than silently splitting it. Input/output transcription is text
context, not an exact representation of all audio.

Message creation events preserve order even when learner transcription completes after a tutor
answer. Repeated item IDs update the same utterance. Interrupted assistant utterances are
discarded, including later transcript events for the same item. Replay creates only user and
assistant messages; functions, tool results and credentials are never replayed or re-executed.
GA assistant text uses `output_text`, as specified by the
[Azure migration guide](https://learn.microsoft.com/en-us/azure/foundry/openai/how-to/realtime-audio-preview-api-migration-guide).

Retained text has no age-based expiry. The previous speech end and call end let a negotiated
Resume convey time away privately, falling back to call end when speech timing is unavailable.
Neither private lifecycle notices nor local prompts are replayed. The final-minute notice asks
the tutor to wrap up silently without delaying the hard stop. Call leases and ended-summary
cleanup remain independent. Backups follow the operator's separate backup retention.
Do not treat this feature as an unlimited transcript archive.

## Knowledge Boundary

In the app's **Documents** page, save two independent choices for each document:

- **Public reference** lets authenticated realtime callers use that document without
  `agent.knowledge.search`. Private documents still require that scope. This does not make Blob
  Storage or the original file anonymously accessible, or grant access across tenants.
- **Allow conversation retention** permits saving tutor answers incorporating that document.
  Private documents may also allow retention for callers with the private-search scope.

Both choices default to off. Saving them changes only document metadata, not sources, review
snapshots, index manifests, published pointers or vectors. No ingestion, embedding, reindexing,
deployment YAML edit or restart is needed. Normal review/publication is still required for search.
For the A1 wordlist, enable both choices, save, and start a new retained call; its conversation
reference can then be used for Resume.

Retention requires a nonempty eligible corpus with retention enabled for every document available
to that call. Callers without private-search permission search only public references, including
when reauthorizing citations. Raw passages and tool payloads are never retained.

The conversation identity includes the tenant/agent binding, available published generations and
their document-policy revisions. The runtime reads current policy before replay and at conversation
events. Changing a participating document's policy, withdrawing it or republishing it prevents old
history from being replayed and ends a retained call at the next checked event boundary. Reallowing
retention does not resurrect old conversations. These checks cannot recall text already sent to
the voice provider.

Policy changes can prevent replay but do not delete stored text.
Conversations created under the previous collection-only retention identity
cannot be resumed. Existing indexed documents remain usable through the protected search path.

## Rollout and rollback

1. Apply the additive lifecycle migration before starting the updated runtime. Stop every
   old worker capable of purging voice text by age before accepting non-expiring retention.
   Keep call lease recovery and ended-summary cleanup running; these are separate concerns.
2. Remove [obsolete document limits](document-rag-lifecycle.md#bounded-a1-realtime-pilot).
   Verify all replicas support the contract, then publish matching contracts and client
   packages. Check both non-retained older clients and rejection of stale retention terms.
3. Review provider and service ceilings and the impact on version-bound Resume before
   activating a definition. On rollback, stop new negotiation, restore the approved pointer
   and drain active calls before removing support. Do not restore an age-based purge or
   remove the additive schema while any replica depends on it.

## Verification

- `RealtimeConversationTests`: offline order, deduplication, bounded context, interruption removal,
  serialization and authenticated-caller key separation.
- `RealtimeConversationStoreTests`: isolated PostgreSQL persistence across scopes, tenant/agent/
  user isolation, connection-bound overlap refusal, definition mismatch and resumption after seven days;
  a scripted WebSocket verifies provider acknowledgement and history rejection.
- `RealtimeCallProtocolTests`: HTTP 409 before provider contact for unavailable retention, plus
  existing ordinary-call and knowledge-permission behaviour.

These are not live-model recall or mobile background-audio acceptance. Publish the changed
contracts/client and deploy the matching runtime before upgrading a Release consumer.
