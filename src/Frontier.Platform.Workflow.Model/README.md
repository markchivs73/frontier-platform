# Frontier.Platform.Workflow.Model

The workflow **definition and execution model**: the typed DAG a conversationally-designed
workflow compiles to, and the vocabulary its execution is recorded in.

This package is deliberately inert. It declares shape — nodes, edges, modes, predicates, the
snapshot — and executes nothing. The interpreter that walks it, the compiler that validates it
and the stores that persist it all live elsewhere and depend on this.

**It carries no domain contracts of its own.** A workflow's actual payload types belong to the
workload that runs it; this package never names one. That is the property that lets a second
workload adopt the engine without inheriting the first one's vocabulary, and it is enforced in
the consuming solution by an architecture test rather than left to good intentions.

## Install

```bash
dotnet add package Frontier.Platform.Workflow.Model
```

Requires a GitHub Packages source with a `read:packages` token — see the
[repository README](https://github.com/markchivs73/frontier-platform).

There is no `AddFrontier…()` call: this package is types only, with nothing to register.

### If you read the XML documentation at runtime, opt in

```xml
<CopyDocumentationFilesFromPackages>true</CopyDocumentationFilesFromPackages>
```

NuGet does not copy a package's XML documentation into the output directory — it leaves it in
the package folder for the IDE. That is fine for most packages and **not** fine for this one:
the design-language schema generator reads these summaries at runtime and turns them into the
node and field descriptions handed to the design agent.

Getting it wrong fails silently. The assembly still loads, nothing throws, and every
description is simply empty. If you consume the model for that purpose, set the property and
keep a test that asserts the doc file resolves — the consumer smoke test in this repo does
exactly that.

## What it contains

**The definition**

- `WorkflowDefinition` — the published, immutable DAG. An edit is a new version; running
  executions stay pinned to the one they started on. It may carry an optional `description` and
  `tags` (kebab-case, checked at publish by the compiler's `structure.required-fields`); both are
  inside the hash when present, and a definition without them hashes as before.
- `WorkflowNode` and its eight subtypes (`AgentTaskNode`, `HumanGateNode`, `DecisionNode`,
  `McpToolNode`, `ParallelNode`, `LoopNode`, `CascadeCheckNode`, `ContextInjectionNode`),
  discriminated on `NodeType`.
- `WorkflowEdge` and `EdgeKind` — control edges drive scheduling, data edges carry typed
  payloads between nodes. A data edge may declare a projection (`ProjectionField`): each field
  of the consumer's input is a JSON Pointer into the producer's output or a literal, with no
  logic. The consumer receives exactly the projected fields.
- **Contracts as data (consumer ADR-E27, ADR-PA39).** A node or edge names a contract by its
  CLR type name or by a registry ref (`{namespace}/{name}/{major}.{minor}`); `McpToolNode`
  carries optional input and output refs like an agent node. At publish, the definition embeds
  every registry contract it names in `Contracts`, sorted by ref, so a run never fetches one.
  All three additions are optional, so every older definition keeps its bytes. `McpToolNode`
  also pins `writes`, whether its tool mutates state, copied from the registry (ADR-PA41); it too
  is optional, and a node without it is classified by the consumer's write classifier.
- **An agent node pins its tools (ADR-PA42).** `AgentTaskNode.ToolContracts` (`tool_contracts`,
  after `tool_refs`) holds one `AgentToolContract` per tool: its `tool_ref`, the registry's
  `input_contract_type` and `output_contract_type` for it, and its `writes` flag, each null when the
  registry holds none. The designer copies them from the registry and publish embeds the contracts
  they name. The field is optional and omitted when null, so every older definition keeps its bytes
  and its hash.
- An MCP step's `StepCompletion` also names its `tool_ref`, `input_contract_type`, the arguments'
  `input_hash` and, for a write-fenced call, `simulated`, so the signed audit can record the step
  (ADR-PA41). Every one is optional and null on every other node type, so older snapshots keep
  their bytes.
- **`AgentTaskNode.InstructionsRef` is optional (ADR-PA40, v0.45.0).** A node on an agent-backed
  role may omit it, because the agent brings its own instructions. Null is left off the wire, so a
  definition stored with a ref keeps its bytes and its hash. Reading it is now a nullable read.
- `GateDecision` — what a decided `HumanGateNode` emits, the engine-owned contract
  `frontier/gate-decision/1.0`. `EngineContracts` holds its registry snapshot, whose schema is
  checked by the same registration check and validator as any registry contract.
- `ConditionalPredicate` with `ComparisonOp`/`LogicalOp` — the branch conditions a decision
  node evaluates.
- `RetryPolicySpec` — retry behaviour as **data**, not code, so a policy change is a
  definition change rather than a deployment.
- `ExecutionMode` — how an execution is driven.

**The execution record**

- `ExecutionSnapshot` — the read-optimised projection of an execution's state, with
  `ArtifactStatus` per artifact. The durable history remains the source of truth; a snapshot
  that disagrees with it is rebuilt, never trusted.
- `ExecutionFailureDetail` — why a run failed: the first faulting node, the
  exception's type and a bounded, secret-free message, beside the snapshot's reason code.
  Optional and additive — absent on snapshots written before it existed.
- A terminated run (`status: terminated`, S13.149) carries `terminated_by`, `termination_reason`
  and `terminated_at_utc`: who ended it through the governed terminate, why and when. All three
  are optional and additive, and `Validate()` requires them only on a terminated snapshot. A
  machine-originated terminate records an explicit `system:*` actor (for example `system:recovery`),
  as ADR-E8 requires of every machine action. That is a convention the consumer's writer keeps:
  `Validate()` cannot check it, because a human principal id has no fixed format.
- `TypedPayload` and `PayloadRef` — a payload travels inline or by reference, so large
  outputs never inflate orchestration state. Since ADR-E17 decision 5 both types are compiled into
  `Frontier.Platform.Abstractions` (same namespace; ADR-PA30 had put them in Serialization) and
  forwarded from this assembly, so every tier can carry the envelope; nothing a consumer writes changes.
- `StepCompletion`, `ExternalEvent`, `WorkItem` — the units a run advances through. A
  `WorkItem` carries external input across the durable history boundary, so its content is a
  validated `TypedPayload` envelope rather than an untyped blob.
- `WorkflowActivityNames` — the activity names the durable substrate matches replay against.
  These are **identity, not labels**: renaming one is a breaking change to in-flight
  executions, because the orchestrator schedules by name from code and the substrate matches
  that against recorded history. No worker-side alias can soften it.

**Registration and migration**

- `IContractTypeSet` / `ContractTypeSet` — the workload's contract types, supplied by the
  consumer's composition root. The engine consumes the set; it never discovers it, because a
  package cannot know which assembly holds its consumer's contracts.
- `ArtifactVocabularyMigration` — the 1.0 → 2.0 adapters for the artifact vocabulary rename.
  Migration keys on the stored `schema_version` string, never on a CLR type name, which is why
  this model could move assemblies without touching a single stored byte.

## Versioning

Published in lockstep with the rest of the platform under one `FrontierPlatformVersion`.
Every public member here is tracked in `PublicAPI.Shipped.txt`, so a compatibility break is a
reviewable text diff rather than a surprise at a consumer's build.
