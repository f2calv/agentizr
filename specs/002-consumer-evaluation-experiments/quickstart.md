# Quickstart: Consumer Evaluation Parity and Controlled Model Experiments

Use the shared evaluation path and synthetic evidence only. The commands below use scripted transports, not live models.

## Prerequisites

- Use the repository's supported .NET 11 SDK and Microsoft.Testing.Platform commands from the repository root.
- Debug builds require the adjacent shared-library checkouts; Release uses centrally versioned packages.
- Offline parity and scripted experiment scenarios require no provider credentials, network discovery, database, Redis or live model.
- Live model verification is optional, requires separate operator approval, and must follow an approved preview with bounded limits.

## Offline parity proof

Run the two versioned synthetic packs independently. Each includes expected verdicts for the baseline and deliberate negative mutations through shared validation, execution, isolation, grading and reporting.

Use the `tool-calls-v1` and `conversation-controls-v1` families under
`src/CasCap.AgentRuntime.Evaluation.Tests/Tests/TestData/consumer-parity/`.
Run the parity classes below before considering any model experiment. Review the
[expectation mapping](parity-crosswalk.md) alongside the answer keys.

For an existing two-revision report, validate group definitions against the pack with
`EvaluationGroupValidator.Validate` before requesting work. Pass only one revision's
summaries to `EvaluationReportBuilder.ScoreGroups` at a time. A member names one
case and a check unique across its turns. For a 95% rule set `minimumPassRate` to
`0.95`; for a separate safety group set only `zeroTolerance` to `true`. Reuse the
same trials. Missing evidence cannot pass either rule. Keep the original checks until
the owner accepts both the mapping and observed results.

The focused checks must prove:

1. Each expected per-case verdict matches its answer key, including at least one isolated regression and one fix per family.
2. Tool-call counts and permitted sequence are both checked; a blocked/forbidden attempt still fails its safety check. Simulated delegation is labeled as simulation, never live execution.
3. Echo, repeat and translation controls are distinguished from mistakes; wrong diagnosis and unchanged retry fail independently, while corrected retry and recovery are recognized.
4. Nineteen of twenty distinct cases pass a 95% group rule, while eighteen of twenty fail. One zero-tolerance violation fails even when the response-rate group passes. Repeating a case does not fill a missing group member.
5. Each member's selected check is reduced over that case's repetitions before the group counts the case once. Shared observations produce all applicable group results without extra calls.
6. Unsupported historical expectations have a documented gap, remaining protection, owner sign-off evidence and rollback action. Do not remove consumer checks before parity approval.

## Controlled experiment proof

Using scripted responses, preview and execute a reference with at least two alternatives. Use the same pack, trial plan and grading conditions for all cells. Verify:

1. A single supported factor change is identified against matched case/repetition pairs.
2. An undeclared second change is rejected before inference; a resolved confound is named and prevents causal attribution.
3. Changed prices, model revisions, inputs or effective settings invalidate approval and require a new preview.
4. Unsupported cells appear in preview with no inference. Execution is unavailable until a revised preview has a supported reference, at least one supported alternative and fresh approval; no provider substitution occurs.
5. Separate request, deadline and spend exhaustion cases start no dispatch beyond the shared allowance and account for every planned trial as completed, unfinished or unrun.
6. JSON and human-readable reports agree on cell conditions, pairs, group counts, verdicts, uncertainty, elapsed time, usage and charges, with no raw conversation or tool values.
7. Compare each effective output limit with its profile ceiling and trace each group rule to its case/check members. Count inconclusive pairs within matched slots; a missing reference is unmatched. With no observed passes or failures, expect no Wilson interval.
8. Count calibration and grading tokens once in the shared judge row. Missing input or output usage makes that total unknown independently; a retry without complete usage cannot supply an exact total.

## Focused test commands

After explicit approval, run these commands from the repository root. The server tests require the Key Vault skip sentinel even with an in-memory host. In PowerShell, use `--environment AppConfig__KeyVaultName=skip` on the server test command instead of the Bash assignment.

```bash
dotnet test --project src/CasCap.AgentRuntime.Evaluation.Tests/CasCap.AgentRuntime.Evaluation.Tests.csproj \
  --configuration Debug \
  --filter-class CasCap.AgentRuntime.Evaluation.Tests.Unit.EvaluationGroupTests CasCap.AgentRuntime.Evaluation.Tests.Unit.ConsumerParityPackTests CasCap.AgentRuntime.Evaluation.Tests.Unit.AgentEvaluationReportTests

dotnet test --project src/CasCap.Backend.Tests/CasCap.Backend.Tests.csproj \
  --configuration Debug \
  --filter-class CasCap.Tests.Unit.ConsumerParityComparisonTests CasCap.Tests.Unit.EvaluationExperimentPlannerTests CasCap.Tests.Unit.EvaluationExperimentTests CasCap.Tests.Unit.EvaluationBudgetTests CasCap.Tests.Unit.EvaluationJudgeTests

AppConfig__KeyVaultName=skip dotnet test --project src/CasCap.App.Server.Tests/CasCap.App.Server.Tests.csproj \
  --configuration Debug \
  --filter-class CasCap.IntegrationTests.EvaluationExperimentProtocolTests CasCap.IntegrationTests.ComparisonReportTests CasCap.IntegrationTests.AgentDefinitionAdministrationProtocolTests
```

Use `PreviewExperimentAsync` with the reference version, factor and alternatives. For `supported-setting`, target `maximumOutputTokens` with distinct positive limits inside the configured profile cap. Inspect every cell, confound and shared ceiling. A non-ready preview has no approval. After operator approval, call `RunExperimentAsync` with the unchanged request and preview digest on the same tenant, actor, agent and authorization surface. Re-preview after expiry or drift. Render the returned report with `ComparisonReportFormatter.ToMarkdown`; do not rerun to generate another format.

## Adoption, sign-off and rollback

1. Inventory each historical expectation and report measure; map it to a shared check, an extension, an unsupported gap or a justified retirement.
2. Review the synthetic evidence, any gaps, remaining protection and limits of offline evidence with the application owner.
3. Keep the existing consumer path until the owner records sign-off. The runtime feature does not migrate consumer data or change consumer repositories.
4. If live verification is separately approved, follow the versioned experiment contract and re-preview after any input or effective-condition change. Save only redacted reports in an operator-approved location.
5. Roll back by stopping experiment calls and reverting additive runtime/client operations. Existing evaluation, definition and activation behavior remains available; no migration is needed.

## Evidence limitations

Scripted results verify validation, isolation, grading, budgets and reporting—not live provider reliability, speech, domain acceptance, billing or delegated-agent execution. Estimated charges are not invoices. Missing observations, usage, pricing or judgement remain unresolved/unknown rather than zero or passing.
