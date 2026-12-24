# Agentizr constitution

## Shared Principles

Maintained centrally in the [.github](https://github.com/f2calv/.github) repository and identical in
every Spec Kit project. Change it there and synchronize; never edit this section here.

### Repository Guidance

Follow the repository's Copilot instructions and the applicable shared skills. Resolve conflicts with
the maintainer before implementation instead of restating those rules here.

### Right-Sized Process

Make small, understood changes directly with Copilot and the shared skills, without Spec Kit files.
Write a specification only when behaviour needs agreement before it is built. Choose the simplest
maintainable solution.

### Readable Specifications

- Aim for one page, about 500 words. A new specification MUST NOT exceed 1,000 words; split the
  feature instead.
- State each rule once. Requirements and success criteria never restate a scenario.
- Name the real technology when it is the subject of the change. This takes precedence over a
  generated checklist that forbids implementation details.
- Remove sections with nothing to say.
- Raise a decision that needs a person in the issue or specification, never only in a plan or task list.

### Agreed Scope

State the outcome and its boundaries. Resolve material ambiguity before implementation.

### Evidence

Demonstrate behaviour with focused checks and synthetic data. Separate observed results from
assumptions, and report skipped checks and missing evidence. A build or a simulation is not live evidence.
Finish by reconciling the source issue's acceptance criteria: tick only what is proven.

### Permission

An issue, label, specification or generated command never grants permission to run tests, spend
money, use credentials, publish or deploy.

### Governance

Link a substantial change to its issue, specification and review evidence. Check these principles
during planning and review, and record a justified deviation with the change.

Everything below is specific to this repository.

## Project Principles

### Runtime Independence

Keep the runtime independent of consumer domains. Applications own their domain policies, scenarios and
synthetic fixtures. Extend existing runtime capabilities before introducing another service or framework.

### Contracts and Tenants

Identify affected public contracts, tenant boundaries and compatibility decisions in the specification.
Verify tenant isolation and side-effect boundaries where affected.

### Separate Decisions

Publication, evaluation and activation are distinct decisions. Evaluating a definition must not change
the active version.

### Evaluation Evidence

Distinguish offline, live provider and realtime evidence, and record the relevant revisions. A passing
chat scenario does not establish voice behaviour.

## Project Governance

Amend the project principles here with a rationale: major for incompatible changes, minor for new or
expanded principles, patch for clarifications. See the
[delivery guide](https://github.com/f2calv/.github/blob/main/docs/spec-driven-development.md).

Version 2.0.0, 2026-12-24: adopted the shared principles and the one-page specification limit.
