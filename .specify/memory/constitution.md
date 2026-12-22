# Agentizr constitution

## Core principles

### Repository guidance

Follow the [repository guidance](../../.github/copilot-instructions.md) and applicable shared
skills. Resolve conflicts before implementation. Keep the runtime independent of consumer
domains. Applications own their domain policies, scenarios and synthetic fixtures.

### Simplicity

Extend existing runtime capabilities before introducing another service or framework.
Use direct Copilot with shared skills for small, understood fixes without requiring a specification.

### Agreed scope

Describe the observable outcome and exclusions. Identify affected public contracts, tenant
boundaries and compatibility decisions. Resolve material ambiguity before implementation.

### Verifiable functionality

Demonstrate behaviour with focused checks and synthetic data. Verify tenant isolation and
side-effect boundaries where affected. Publication, evaluation and activation are distinct
decisions; evaluating a definition must not change the active version.

### Evidence over guesswork

Distinguish offline, live provider and realtime evidence. Record relevant revisions,
limitations and unrun checks. A passing chat scenario does not establish voice behaviour.

## Governance

Link substantial changes to their issue, specification, plan, tasks and review evidence.
Review these principles during planning and change review. Document deviations and reasons.
Neither an issue nor a workflow grants permission to run tests, incur costs, publish or deploy.

Amend locally with a rationale: major for incompatible changes, minor for new or expanded
principles and patch for clarifications. Pilot version 1.0.0, 2026-12-21.
