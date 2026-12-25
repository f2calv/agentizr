# Data Model: Instruction authoring

## Immutable definition argument declaration

Each row below names a field of `AgentConfig.instructionArgumentDefinitions[]` in the
schema-versioned definition snapshot. `AgentConfig` is the canonical agent entity.

| Field | Type | Rules |
| --- | --- | --- |
| `name` | String | Unique, case-sensitive ASCII identifier: first character is a letter, followed by letters, digits or underscores. |
| `description` | String | Author-provided description for authorized callers. |
| `required` | Boolean | Missing value is rejected unless a default exists or the argument is optional. |
| `defaultValue` | Nullable string | If present, must satisfy the same value validation and allowed-choice rules as a supplied value. |
| `choices` | String array | Entries are unique, nonblank, single-line strings of at most 256 Unicode code points, even with free text enabled. Without free text, require at least one entry and a listed value for every supplied value or default. |
| `allowFreeText` | Boolean | When false, non-empty choice lists constrain accepted values. |

The optional `instructionArgumentDefinitions` collection belongs to the immutable agent definition
in schema version 2. Schema version 1 loads as an empty collection. Every declaration is unique by
ordinal name. Only an omitted optional argument without a default resolves to an empty string.

## InstructionArguments

The optional `instructionArguments` request map is keyed by declared argument name.
`InstructionArguments.value` denotes each map entry's value, not a literal `value` property.

| Field | Type | Rules |
| --- | --- | --- |
| `value` | String | Non-null, nonblank, single-line text of at most 256 Unicode code points, subject to the declaration's choice rules. |

## Parameterized definition text

The template fields are `AgentConfig.instructions` and `AgentConfig.prompt`.

| Field | Meaning |
| --- | --- |
| `instructions` | System instruction template; references resolve only when argument declarations exist. |
| `prompt` | Default prompt template; uses the same binding map and substitution pass. |

`{{Name}}` references a declared name. `\{{` emits literal `{{`. Malformed or undeclared references
fail validation. Substitution occurs once, so inserted values are never parsed as templates. Existing
explicit user prompts and definitions without declarations remain literal.

## Resolved binding

Ephemeral request data containing the canonical argument-name/value map after declaration defaults
and supplied overrides have been resolved. It is never logged, placed in a URL, returned as a map,
or persisted. Preview responses may contain the resolved prompt and instructions for the authorized
caller.

The resolver produces text, not a modified execution configuration. Build the execution policy
from the authorized definition and server context, never from bindings, rendered text or model
output. Check each requested tool against that policy before invocation, including in realtime;
deny unauthorized requests without invoking the tool.

## DurableSessionPayload

Stored in the existing tenant-, agent-, definition-version- and session-qualified durable state
record. A versioned envelope holds the framework session JSON and an optional binding fingerprint,
so both are committed atomically. Pre-envelope session JSON and snapshots are not resumable,
regardless of definition schema. Return a new-session requirement without changing the old record.

| Field | Type | Meaning |
| --- | --- | --- |
| `schemaVersion` | Integer | Identifies the envelope format. |
| `sessionStateJson` | String | Existing serialized framework session state. |
| `definitionVersion` | String | Immutable definition whose declarations were resolved. |
| `binding.keyId` | String | Server-configured HMAC key identifier for rotation. |
| `binding.fingerprint` | String | HMAC-SHA-256 of canonical bindings and tenant/agent/version/session scope. |

The binding is absent for an unparameterized session. A parameterized session writes and verifies
the binding under the existing session lock. Resume with different bindings fails before inference
and leaves the original state intact. Reset removes the envelope; compaction retains its binding;
named session snapshots copy the matching envelope.

## InstructionPreview

| Field | Type | Meaning |
| --- | --- | --- |
| `definitionVersion` | Nullable string | Version inspected; null for an unpublished draft. |
| `prompt` | String | Resolved default prompt shown to the authorized caller. |
| `instructions` | String | Resolved system instructions shown to the authorized caller. |
| `instructionCodePoints` | Integer | Unicode code-point count of resolved instructions. |
| `tokenEstimate` | Nullable object | Optional count with explicit tokenizer/basis; null means unavailable. |

Preview is transient and never invokes inference, tools, publication, evaluation or activation.
