# Quickstart: Consumer Evaluation Parity and Controlled Model Experiments

Use the shared evaluation path and synthetic evidence only. This guide describes validation to run after implementation; no tests, provider calls, or services are started by planning.

## Prerequisites

- Use the repository's supported .NET 11 SDK and Microsoft.Testing.Platform commands from the repository root.
- Debug builds require the adjacent shared-library checkouts; Release uses centrally versioned packages.
- Offline parity and scripted experiment scenarios require no provider credentials, network discovery, database, Redis or live model.
- Live model verification is optional, requires separate operator approval, and must follow an approved preview with bounded limits.

## Offline parity proof

Add two independently usable, versioned synthetic packs: one exercising direct and simulated delegated tool behavior, and one exercising conversation controls, recall, feedback and retries. Keep reviewed expected verdicts alongside each fixture. For each family, execute the baseline and deliberate negative mutations through the same pack validation, runner, fixture isolation, grader, budget and report path.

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

## Focused test commands

After implementation and explicit approval to run tests, use the existing MTP-native runner from the repository root. Add focused cases to the existing test projects; keep these selections offline and verify that the runner discovers a non-zero number of tests.

```bash
dotnet test --project src/CasCap.AgentRuntime.Evaluation.Tests/CasCap.AgentRuntime.Evaluation.Tests.csproj \
  --configuration Debug \
  --filter-class CasCap.AgentRuntime.Evaluation.Tests.Unit.EvaluationGroupTests CasCap.AgentRuntime.Evaluation.Tests.Unit.ConsumerParityPackTests

dotnet test --project src/CasCap.Backend.Tests/CasCap.Backend.Tests.csproj \
  --configuration Debug \
  --filter-class CasCap.Tests.Unit.ConsumerParityComparisonTests CasCap.Tests.Unit.EvaluationExperimentPlannerTests CasCap.Tests.Unit.EvaluationExperimentTests CasCap.Tests.Unit.EvaluationBudgetTests

dotnet test --project src/CasCap.App.Server.Tests/CasCap.App.Server.Tests.csproj \
  --configuration Debug \
  --filter-class CasCap.IntegrationTests.EvaluationExperimentProtocolTests CasCap.IntegrationTests.ComparisonReportTests
```

Use the actual fully qualified test class names established during implementation. Protocol tests must verify machine bearer authorization, app-administrator cookie assignment, antiforgery, approval expiry and unchanged legacy comparison/activation behavior. Do not broaden to live tests or start services without separate approval.

## Adoption, sign-off and rollback

1. Inventory each historical expectation and report measure; map it to a shared check, an extension, an unsupported gap or a justified retirement.
2. Review the synthetic evidence, any gaps, remaining protection and limits of offline evidence with the application owner.
3. Keep the existing consumer path until the owner records sign-off. The runtime feature does not migrate consumer data or change consumer repositories.
4. If live verification is separately approved, follow the versioned experiment contract and re-preview after any input or effective-condition change. Save only redacted reports in an operator-approved location.
5. Roll back by stopping experiment calls and reverting additive runtime/client operations. Existing evaluation, definition and activation behavior remains available; no migration is needed.

## Evidence limitations

Scripted results verify validation, isolation, grading, budgets and reporting—not live provider reliability, speech, domain acceptance, billing or delegated-agent execution. Estimated charges are not invoices. Missing observations, usage, pricing or judgement remain unresolved/unknown rather than zero or passing.
