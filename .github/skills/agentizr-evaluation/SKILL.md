---
name: agentizr-evaluation
description: Debug Agentizr agent definitions using synthetic fixtures, transient instruction drafts, model profiles, preview approvals, cost limits and check-level regression evidence. Use for comparing teaching or tool behaviour before publishing, or investigating a discrepancy between text and realtime voice.
---

# Agentizr definition evaluation

## Establish the baseline

1. Read the consumer's acceptance criteria and freeze the active version, settings and tool
   declarations. Never edit a published snapshot. Distinguish released, deployed and active.
2. Keep synthetic histories, independent answers, conforming examples and deliberately broken
   examples in the consumer. Include multi-turn retries, a successful recovery and negative
   controls. Test disclosure separately from acknowledgement and tool calls. Use separate
   named forbidden checks when the offending tool matters; never expose tool arguments.
3. With test approval, set `CASCAP_EVALUATION_SUITE` to the absolute generated suite path,
   `AppConfig__KeyVaultName` to `skip`, and run from the runtime checkout:

   ```powershell
   dotnet test --project src/CasCap.Backend.Tests -c Release --filter-class CasCap.Tests.Unit.ConsumerEvaluationFixtureTests
   ```

   Require actual execution with matching `.examples.json`. Do not implement another grader.

## Choose one variable

- Use [transient experiments](../../../docs/administration-frontend.md#testing-draft-instructions-without-publication)
  for unpublished drafts. Use the wrapper's `pack`, not the wrapper. Pin `toolSurfaces` for
  the reference; no discovery. Only synthetic read-only queries receive scripted replies,
  one result per invocation. A missing fixture is not a pass. Apply an exact, single-match
  patch in memory. Send full inline text, not the patch. Record the server's instruction
  digests, not raw text or a plain string hash.
- For the same published instructions across providers use `factor.kind = model-profile`
  with an alternative `value` naming an operator-approved profile (`AllowOverride`).
  Check model revision, endpoint, credentials, tool support, output limit and pricing.
  Azure OpenAI, OpenAI and Ollama profiles are supported. Never take URLs from a case.
  Do not vary model and draft together. For two published revisions on the same alternate
  profile use `ComparisonRequest.CommonProfile` instead. A model-profile experiment
  still runs the original provider and can incur cloud charges.
- For [Edge-only comparisons](../../../docs/administration-frontend.md#comparing-published-revisions-on-llamacpp),
  confirm residency before dispatch on shared routers. Pin both tool surfaces, omit
  discovery and exclude cloud judges. Check `plan.conditions` for both revisions and
  the intended model, then POST the original comparison fields plus `previewDigest`
  **flat**, not in the experiment envelope. Inspect `summaries` even on `complete`:
  missing fixtures can leave checks inconclusive. The comparison report omits request
  counts; correlate bounded server metrics separately, allowing for concurrent users.
- For retained evidence use operational evaluations with approved registered suites, an
  inactive candidate, history enabled and explicit retention. A transient report does not
  appear in that history or satisfy an activation policy.
  Machine callers use the same runner without the admin site: POST an `EvaluationRequest`
  to `/api/v1/agents/{agent}/definitions/operational-evaluations/preview`, then send
  `{ request, previewDigest }` to the same path without `/preview`. The response streams
  events; the last one carries the report. A run stops after 300 seconds, so split suites
  beyond about 45 single-turn cases. A profile such as Edge works only when the registered
  suite lists it in `profileIds`.

## Preview and dispatch

Prefer the typed `AgentDefinitionAdminClient` or [PowerShell helper](scripts/Invoke-AgentExperiment.ps1).
Use an existing mapped publisher with read, publish and activate permissions and machine
draft opt-in. No browser credentials. If using the [temporary publisher](../onboard-agent-runtime-app/scripts/Publish-AgentDefinition.ps1),
obtain explicit approval for the temporary certificate, verify the trusted HTTPS origin,
review the local operation and confirm key removal. Never pass untrusted code or data as code.
The following preview example assumes a reviewed `ExperimentRequest` in `$request`.

```powershell
$skills = Resolve-Path .github/skills
$helper = Join-Path $skills 'agentizr-evaluation/scripts/Invoke-AgentExperiment.ps1'
& "$skills/onboard-agent-runtime-app/scripts/Publish-AgentDefinition.ps1" `
    -EntraTenantId $directory -Tenant $app -ApiBaseAddress $origin -Experiment {
        param($agentsUri, $token)
        & $helper -DefinitionsUri "$agentsUri/$agent/definitions" -AccessToken $token -Request $request
    }
```

1. Check preview readiness, supported cells, differences, digests and budgets. For one
   alternative, minimum chat calls are twice total user turns times repetitions; allow for
   tool continuations and judges. Split at case boundaries. Confirm aggregate requests,
   currency, maximum reservation and estimated token spend with the operator before execution.
2. For an approved draft pair add `-Execute -ReferenceDigest $baseHash -DraftDigest $draftHash
   -ReportPath $newFile` to the helper invocation. Use a fresh ignored path per batch.
   The helper previews again and dispatches once. A started file without a report signals
   uncertain expenditure: reconcile server completion and billing before any rerun.
3. Inspect `cells[].checkSummaries` by case, turn and check, not just `pairCounts`. An
   unchanged failing case can hide a new failure. Repeat the focused gate, then run controls
   and full thresholds. Block promotion on incomplete evidence or regressions. Keep diagnostic
   repeats separate from the original score; compare matched phrasings across several trials.
   An answer mismatch proves a matcher failure, not the model's intent. Estimate uncached cost
   from actual input and output tokens times the applicable per-million rates divided by
   one million. Report reservations separately. Never infer zero cost from a lost report.
4. Text does not verify speech recognition, timing or playback. Scripted realtime replay
   verifies grading, not model behaviour. Require separate voice acceptance.
   When a voice lesson goes silent, read the last retained turn's role and the gap after its last speech first.
   An assistant turn means the model stopped without a question; a user turn means the reply was lost.
   The text model can pass a case the voice model fails.
   For prompt wording, replay short synthetic moments on the realtime deployment itself over its WebSocket, text in and
   audio out. A few runs per moment are cheap and judge the model that callers hear. They still do not reproduce long calls.
5. Only with approval, recheck the active reference, publish one inactive snapshot, compare
   readback against the tested text and all unchanged fields, then use guarded activation
   with the observed active version. Verify active and prior versions. Never retry blindly.
6. To publish a copy of a stored version, remove the server-added `name` and `version` from its
   `definition` and send `schemaVersion` 1, even when the source reports 2. Definitions with
   arguments need an instruction binding key on the server before saved sessions can start.
