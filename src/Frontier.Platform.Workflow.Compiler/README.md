# Frontier.Platform.Workflow.Compiler

The **workflow compiler**: it decides whether a designed DAG may be published, describes the
design language the agent works from, and runs the publish lifecycle that follows.

Three things live here:

- **Structural validation.** A rule set — graph shape, data-edge contract agreement, HITL
  rollback targets, determinism of predicates, resilience overrides, versioning — evaluated in
  tiers, from pure structural checks to ones that need a catalogue lookup. Since v0.51.0 the
  set has no retention rule: `retention.fits-window` and `RetentionWindowConfig` are obsolete and
  unregistered (S13.139). The Durable Task Scheduler purges only finished runs, so no
  definition can outlast retention; whether retention outlasts the recovery sweep is a
  deployment check for your host.
- **The design language.** The schema handed to the design agent, generated from the model's
  own types and their XML documentation, so the thing the agent designs against cannot drift
  from the thing the interpreter executes.
- **The publish lifecycle.** Draft → validate → propose → approve → publish, with version
  pinning, proposal merge and diff, and test runs, over Cosmos. Publishing a version marks the
  versions it replaces `superseded` and leaves the draft open for the next edit. If that marking fails after the publish has landed, `ApproveAsync` throws
  `PublishedButNotSupersededException` (not an `InvalidOperationException`): the version is live, and the
  next publish retries the versions left. Retirement is a
  `workflow-admin` decision; ADR-DC4's evidence-based candidate query is **not built** (deferred at
  S13.223): since v0.51.0 the obsolete `IRetirementMonitor` is no longer registered, so resolving
  it fails, and calling it throws.
- **The design agent.** The conversational protocol that turns a designer's plain-language
  request into a proposed definition, validates it, and repairs it when validation fails.
  Its turns are kept with the draft. Approving a publish archives every turn no earlier version
  references: each is stamped `publishedVersion` and the version lists them in `designTurnIds`
  (ADR-PA59). A deployment that must not retain design conversations sets
  `ChatDesigner:HistoryEnabled` to `false`, and approving a publish then drops every turn but the
  welcome turn, before the version is written, and archives none. No turn carries a TTL.

## Install

```bash
dotnet add package Frontier.Platform.Workflow.Compiler
```

Requires a GitHub Packages source with a `read:packages` token — see the
[repository README](https://github.com/markchivs73/frontier-platform).

```csharp
services.AddFrontierWorkflowCompiler(configuration);
```

Since v0.48.0 the compiler binds `CosmosOptions` from the `Cosmos` section, so the definition store
uses `Cosmos:Database` (default `frontier-workflow`). Before that the name
was hard-coded, so a consumer or test that set a different database still read and wrote definitions
in `frontier-workflow`. The parameterless overload is obsolete: it keeps the default database whatever
the configuration says, and goes at the next phase boundary.

That registers the compiler's own internals — the validator, the structural rules, schema
generation and the lifecycle. It does **not** register any catalogue, because every catalogue
is a statement about a particular deployment.

## What the consumer supplies

| Port | The question it answers |
|---|---|
| `IAgentRoleCatalog` / `IApproverRoleCatalog` | Which agent and approver roles exist here. Since v0.45.0 an agent role also says its `Backing` (ADR-PA40): a node on an agent-backed role may omit `instructions_ref`, and `agent.instructions-resolve` reads this catalogue to know which |
| `IInstructionCatalog` | Which agent instructions exist, and does this ref resolve |
| `IContextComponentCatalog` | Which baseline components and dynamic fields exist |
| `IRetryProfileCatalog` | Which named retry profiles are configured |
| `IDesignerToolCatalog` | Which tools the design agent may offer |
| `IExecutableNodeTypeCatalog` | Which node types this runtime will actually run |
| `IContractTypeCatalog` | Which CLR data contracts this deployment declares |
| `IContractSnapshotCatalog` | Which registry contracts exist, whether each is retired (ADR-E27), and which a new publish may name (ADR-PA41). In `Frontier.Platform.Abstractions` since v0.45.0 (ADR-PA40) |
| `ICascadeGraphChecker` | Cascade-graph checks at publish |
| `ITestRunExecutor` and friends | How a test run is executed and read back |
| `IEntryContractCatalog` | What the entry node is handed, and from which dynamic field |
| `IChatClient` / `IDesignerModelProvider` | Which model the design agent runs on, and how to call it. A selection that sets `ChatClient` is called on that client; otherwise the registered `IChatClient` is used, so set it whenever the resolved entry's provider is not the one the registered client serves |

**Workload rule packs register alongside the structural set.** A rule is just an
`IDefinitionValidationRule` registration, so a deployment adds its own policy without forking
anything. The set shipped here is deliberately structural only — it encodes what makes a
workflow *executable*, never what makes one *acceptable to a particular business*.

## The design agent names no contract of yours

`IEntryContractCatalog` exists because the agent's system prompt used to state one deployment's
entry contract and dynamic field **as string literals**. That is invisible to any architecture
test working at the type level, and it would have shipped a workload's vocabulary inside this
package.

The engine now states the rule — the entry node is handed context rather than an upstream data
payload — and you supply the nouns.

Whatever answers `IEntryContractCatalog` **must agree with whatever builds the entry payload at
runtime** (`IEntryPayloadBuilder`, in the orchestration package). The agent is told to request a
field the runtime then reads; if they ever name different things, every workflow the agent
designs will validate and then fail live. Derive both from one constant rather than stating it
twice.

## A key the agent invents is an error, not a silent drop

The canonical profile ignores a JSON key the target type does not define, so a field the design
agent misspelled or made up would vanish on parse. The chat designer instead reports every such key
(`proposal.unknown-key`, with the key's path such as `$.definition.nodes[0].timout`) as an Error
finding. The finding sends the proposal through the one repair pass like any other error, and if the
key is still there after the repair, the turn's `ProposalBlockReason` names it. Disabling Apply on a
non-null block reason is the consumer's job (its diff card does). The merge path cannot catch this:
it re-validates the re-serialized definition, which no longer holds the key. The repair prompt shows
that re-serialized proposal too, so the finding text itself names the key and says it was dropped.
The check reads the profile's own type metadata, so the profile itself is unchanged (K10).

## The designer copies what the registry holds for an MCP tool

An `mcp_tool` node's `input_contract_type`, `output_contract_type` and `writes` are the registry's
values for its tool, never the designer's or the agent's (ADR-PA41). `McpToolRegistryStamp.Apply`
overwrites them from the tool's `DesignerToolDescriptor`, nulls included, and leaves a node whose
`tool_ref` does not resolve for `mcp.tool-resolves` to report. The chat designer applies it to
every proposal the agent returns, the first attempt and the repair alike, before the proposal is
validated, diffed or merged.

The same function pins an `agent_task` node's tools (ADR-PA42). It rebuilds `tool_contracts` as
one entry per `tool_refs` entry, in order, with the registry's contract refs and `writes` for each
tool, nulls included. A tool the catalogue does not resolve keeps the node's own entry, an entry for
a tool the node no longer lists is dropped, and a node with no tools is left untouched.
`mcp.tool-resolves` then requires exactly one matching entry per resolvable tool, and refuses an
entry for a tool the node does not list. Publish embeds the pinned contracts with the rest
(`DefinitionContractRefs.Collect` names them). A stored draft that lists tools needs a design turn,
or your own call to `Apply`, before it publishes.

Publish does not apply it. Publish validates, and a registry change after review shows up as an
`mcp.tool-resolves` finding rather than a silent edit. A plain draft save does not apply it
either. The function is public so you can apply the same rule wherever else you build or rewrite
a definition, such as a migration of existing definitions.

## The design agent reads what each contract says

The design agent's system prompt lists every contract `IContractSnapshotCatalog.ListAsync` returns
(the registered contracts that are not retired) beside the CLR contract names, and for each one
shows its ref, its contract-level description, each property's location and description, its
examples, and each rule's field path and message (ADR-PA41). That is the text your contract panel
shows, so the agent and the human read the same annotations. Contracts are listed in ordinal ref
order, so the block changes only when a contract version is registered or retired. Nothing is
capped: a catalogue too large for the prompt would need a cap or retrieval, which is not built.

A contract an MCP server supplied may lack descriptions or examples, because registration only
warns for it. The prompt marks such a contract with each gap `ContractLegibility.Gaps` reports,
which is the registration lint itself, so the prompt and registration never disagree about what
a gap is. The prompt also says what the tool and role lists' contract refs mean: a tool with no
`output_contract_ref` returns any JSON and is named as such, an `agent_task` bound to a
contract-bearing role names that role's refs (`model-role.contracts-match`), and an `mcp_tool`
node's refs and `writes` are copied by the designer, so the agent need not author them.

`ListAsync` is new in v0.45.0: your adapter over the registry must implement it.

## Publish pins the contracts

Publish and test runs both call `IDefinitionContractEmbedder`, which embeds every registry
contract the definition names into `WorkflowDefinition.Contracts` (ADR-E27 D15). An engine-owned
contract, such as `frontier/gate-decision/1.0`, comes from the engine; everything else comes from
`IContractSnapshotCatalog`. A ref that is not registered, is retired, or comes back under a
different ref stops the publish before the proposal is approved. A definition that names only CLR
contracts embeds nothing.

## Approval needs a passing test run

Every sandbox run records `definitionHash` on its `TestRunDocument`: the hash of the draft it
started from, computed by `IDefinitionCompiler.ComputeDefinitionHash` over the stored draft, before
contract embedding and the version stamp (so it differs from the published hash whenever publishing stamps a new version number or embeds a contract; ADR-PA58).
`ApproveAsync` refuses a revision that has no passing run with `PublishEvidenceMissingException`,
an `InvalidOperationException` naming the proposal and the hash a run had to carry. Nothing is
written. A run passes when its status is `completed` and it succeeded, in either gate mode, and it
completed in the last 7 days (the sandbox retention). It binds by hash, or by draft revision if it
was started before the hash was stamped. The check runs after the distinct-approver, revision and
report checks and before re-validation (ADR-PA58). It is unconditional: there is no setting.

## Approval validates again, and writes once

`ApproveAsync` runs `IDefinitionCompiler.ValidateAsync` over the proposed revision again, so the
resourced rules read the registries as they are now, not as the stored report saw them (doc 13
§3). A tool retired since submission fails `mcp.tool-resolves`; one whose server drifted fails
`mcp.server-not-drifted`. Either refuses the approval with `PublishRevalidationException`, an
`InvalidOperationException` whose `Findings` lists the error findings. Nothing is written.

The approval, the new version and the current-version pointer are then written by
`IDefinitionStore.ApproveAndPublishAsync`. `CosmosDefinitionStore` writes them as one
transactional batch in the workflow's partition, so either all three land or none does, and a
failed approve can be re-run. The interface's default implementation calls
`ApproveProposalAsync`, `PublishVersionAsync` and `SetCurrentVersionAsync` in turn, which is not
atomic: if the second or third call fails, the proposal is already approved. A store you write
yourself that is used in production should override it; nothing checks that it does.

Superseding the versions the new one replaces runs after that write. If it fails, `ApproveAsync`
throws although the new version is already current. The fresh report is used only to decide; it is
not stored, so the stored report is still the one from proposal.

## A proposal can carry a title and a change summary

The `ProposePublishAsync` overload that takes `title` and `changeSummary` stores both on the
`PublishProposalDocument`, for the approver to read, and `ApproveAsync` copies them onto the
`DefinitionVersionDocument` it publishes. Both are optional: a null or blank value is stored as
absent, and the overload without them stores neither. They sit on the documents, not on the
definition, so the definition hash does not change. The interface's default implementation of the
new overload throws `NotSupportedException`, so if you implement `IDefinitionLifecycleService`
yourself, implement it before you call it.

## A note on the definition hash

The hash is SHA-256 over the RFC 8785 (JCS) form of the definition's canonical-profile bytes,
with its own `definition_hash` field blank. The profile fixes the typed shell's order, and JCS
fixes the order of what the profile cannot: the embedded contract schemas. Nothing recomputes a
stored hash, so versions published before the switch keep the hash they were recorded with.

Approval stamps the version it allocates onto the definition's own `definition_version` before
hashing it, then stamps the hash, so the definition a run carries inline names both and hashes
back to the version document's `definition_hash`. Through v0.56.0 only the version document
carried the number: the definition kept its draft's, `0` for a new workflow, and runs recorded
that. Versions published then are immutable and keep the number and hash they were stored with.

`ComputeDefinitionHash` produces lower-case hex. The hash is stored on every published
definition, pinned by running executions and used as a cache key. Changing its case would
silently invalidate every stored hash and every pin.

## Versioning

Published in lockstep with the rest of the platform under one `FrontierPlatformVersion`. Every
public member is tracked in `PublicAPI.Shipped.txt`.
