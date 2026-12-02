using System.Text.Json.Serialization;
using Frontier.Platform.Abstractions;

namespace Frontier.Platform.Workflow.Model;

/// <summary>
/// The queryable projection of execution state at a checkpoint (doc 00 §3.4, doc 02 §2).
/// DTF's event-sourced history remains the authoritative record; this is what Artifact
/// State persists to Cosmos after each checkpoint so the UI and crash-recovery worker
/// can answer "what's running, what's approved, where is it paused" without replay.
/// </summary>
public sealed record ExecutionSnapshot : IVersionedContract
{
    /// <inheritdoc />
    [JsonPropertyOrder(0)]
    [JsonPropertyName("schema_version")]
    public string SchemaVersion { get; init; } = "2.0"; // S13.12a: the ADR-E3a D3 artifact rename is a wire break (ArtifactVocabularyMigration adapts 1.0 bytes).

    /// <summary>The DTF instance id — the opaque run token (ADR-PA20). The engagement, workflow and run are the typed fields beside it, never read out of this.</summary>
    [JsonPropertyOrder(1)]
    [JsonPropertyName("execution_id")]
    public required string ExecutionId { get; init; }

    /// <summary>The engagement this execution belongs to.</summary>
    [JsonPropertyOrder(2)]
    [JsonPropertyName("engagement_id")]
    public required string EngagementId { get; init; }

    /// <summary>The workflow's stable identity.</summary>
    [JsonPropertyOrder(3)]
    [JsonPropertyName("workflow_id")]
    public required string WorkflowId { get; init; }

    /// <summary>The <see cref="WorkflowDefinition.DefinitionVersion"/> this execution is pinned to (ADR-2).</summary>
    [JsonPropertyOrder(4)]
    [JsonPropertyName("definition_version")]
    public required int DefinitionVersion { get; init; }

    /// <summary>Monotonic checkpoint counter for this execution; one per checkpoint.</summary>
    [JsonPropertyOrder(5)]
    [JsonPropertyName("sequence")]
    public required int Sequence { get; init; }

    /// <summary>The execution's current lifecycle status.</summary>
    [JsonPropertyOrder(6)]
    [JsonPropertyName("status")]
    public required ExecutionStatus Status { get; init; }

    /// <summary>The node currently executing, if any.</summary>
    [JsonPropertyOrder(7)]
    [JsonPropertyName("current_node_id")]
    public string? CurrentNodeId { get; init; }

    /// <summary>The gate node id this execution is paused at, when <see cref="Status"/> is <see cref="ExecutionStatus.PausedAtGate"/>.</summary>
    [JsonPropertyOrder(8)]
    [JsonPropertyName("paused_at_gate_id")]
    public string? PausedAtGateId { get; init; }

    /// <summary>Status of every artifact this workflow produces, keyed by artifact key (ADR-E3a D3).</summary>
    [JsonPropertyOrder(9)]
    [JsonPropertyName("artifacts")]
    public required IReadOnlyDictionary<string, ArtifactStatus> Artifacts { get; init; }

    /// <summary>Completed steps in execution order.</summary>
    [JsonPropertyOrder(10)]
    [JsonPropertyName("completed_steps")]
    public required IReadOnlyList<StepCompletion> CompletedSteps { get; init; }

    /// <summary>Human gate decisions recorded so far.</summary>
    [JsonPropertyOrder(11)]
    [JsonPropertyName("decisions")]
    public required IReadOnlyList<HitlDecision> Decisions { get; init; }

    /// <summary>Artifact key → blob/document reference of its last-approved snapshot, for rollback.</summary>
    [JsonPropertyOrder(12)]
    [JsonPropertyName("approved_snapshot_refs")]
    public required IReadOnlyDictionary<string, string> ApprovedSnapshotRefs { get; init; }

    /// <summary>UTC timestamp at which this checkpoint was written.</summary>
    [JsonPropertyOrder(13)]
    [JsonPropertyName("checkpointed_at_utc")]
    public required DateTime CheckpointedAtUtc { get; init; }

    /// <summary>
    /// The reason code (doc 10 §3's taxonomy, e.g. <c>"contract_violation"</c>,
    /// <c>"guardrail"</c>, <c>"unclassified"</c>) for the permanent step failure this
    /// execution ended on. Required when <see cref="Status"/> is <see cref="ExecutionStatus.Failed"/>
    /// (ADR-PA47) or the legacy <c>paused_on_failure</c> (S9.45, doc 03 §9/§10, doc 19 §B3's alert band). Additive (canonical-serialization
    /// minor-change rule): absent on every snapshot written before this field existed.
    /// </summary>
    [JsonPropertyOrder(14)]
    [JsonPropertyName("failure_classification")]
    public string? FailureClassification { get; init; }

    /// <summary>
    /// The directing human this execution runs for (ADR-E8, S13.19), threaded from the
    /// start threshold (API caller's claims, or the work item's <c>directed_by</c> for
    /// dispatcher children) — the root of the derived-attribution chain for every
    /// agent/tool action in the execution. Additive (canonical-serialization minor-change
    /// rule): absent on every snapshot written before this field existed.
    /// </summary>
    [JsonPropertyOrder(15)]
    [JsonPropertyName("initiated_by")]
    public string? InitiatedBy { get; init; }

    /// <summary>
    /// Nodes this execution skipped because every path to them was dead — i.e. they sat
    /// only on unselected <see cref="DecisionNode"/> branches (ADR-5 Decision 6, S13.7j).
    /// Additive (canonical-serialization minor-change rule): absent on every snapshot
    /// written before this field existed, and absent when nothing was skipped.
    /// </summary>
    [JsonPropertyOrder(16)]
    [JsonPropertyName("skipped_node_ids")]
    public IReadOnlyList<string>? SkippedNodeIds { get; init; }

    /// <summary>
    /// Discriminates this run from every other run of the same engagement-workflow (ADR-EX1).
    /// <b>Additive and optional</b> per the ADR-E15 compatibility floor: inputs and documents
    /// recorded before this field existed replay and read as <see langword="null"/>, which means
    /// "the single run of a pre-change execution" — never "unknown".
    /// </summary>
    [JsonPropertyOrder(17)]
    [JsonPropertyName("run_id")]
    public string? RunId { get; init; }

    /// <summary>
    /// When this execution actually started, as opposed to when this checkpoint was written
    /// (ADR-EX1). Captured once from <c>context.CurrentUtcDateTime</c> at the start of the walk, so
    /// it is deterministic under replay and identical on every checkpoint of the run.
    /// <para>
    /// It exists because <see cref="CheckpointedAtUtc"/> was standing in for it on the B3 surface.
    /// With one run per engagement-workflow that was merely imprecise; with several it orders a
    /// runs list by *last activity*, so a long first run appears to start after a quick second one.
    /// </para>
    /// <b>Additive and optional</b> per the ADR-E15 floor: snapshots written before this field
    /// read as <see langword="null"/>, and callers fall back to <see cref="CheckpointedAtUtc"/>.
    /// </summary>
    [JsonPropertyOrder(18)]
    [JsonPropertyName("started_at_utc")]
    public DateTime? StartedAtUtc { get; init; }

    /// <summary>
    /// The dynamic-context epoch this run was assembled from (S13.60, doc 04 §4 step 3 / §8) —
    /// the pin, so "which inputs produced this output" resolves to an epoch document in
    /// <c>engagement-context</c>. <b>Additive and optional</b> per the ADR-E15 floor: snapshots
    /// written before this field read as <see langword="null"/>, meaning the run read whatever
    /// was current, which is what it did.
    /// </summary>
    [JsonPropertyOrder(19)]
    [JsonPropertyName("dynamic_context_epoch")]
    public int? DynamicContextEpoch { get; init; }

    /// <summary>The store's content hash of that epoch, so the evidence is self-verifying without a store read.</summary>
    [JsonPropertyOrder(20)]
    [JsonPropertyName("dynamic_context_hash")]
    public string? DynamicContextHash { get; init; }

    /// <summary>
    /// The <see cref="WorkflowDefinition.Mode"/> this run's pinned definition declares (ADR-PA26) —
    /// the projection's answer to "what kind of run is this?", stored rather than derived.
    /// <para>
    /// A run's mode was previously invisible to every reader of the projection, and that gap is what
    /// let S13.62's status-only refresh fan-out raise <c>DynamicContextRefreshRequired</c> at
    /// dispatcher instances, which never wait on it — events that <c>ContinueAsNew</c>'s
    /// <c>preserveUnprocessedEvents</c> then carries into every later generation.
    /// </para>
    /// <para>
    /// <b>Read it together with <see cref="WorkItemId"/>.</b> A dispatcher child is handed its
    /// parent's own pinned definition unaltered (ADR-PA25 — rewriting it would move the
    /// <c>definition_hash</c>), so a child's mode is <c>dispatcher</c> too. The router itself is
    /// therefore <c>execution_mode == dispatcher &amp;&amp; work_item_id == null</c>; a child is
    /// <c>execution_mode == dispatcher</c> with a work item. Neither a boolean flag nor the mode
    /// alone can express that.
    /// </para>
    /// <b>Additive and optional</b> per the ADR-E15 floor: snapshots written before this field read
    /// as <see langword="null"/>, meaning "the mode was not recorded", never "one_shot".
    /// <para>
    /// Spelled <c>execution_mode</c> rather than the definition contract's <c>mode</c>: this is the
    /// established spelling at the boundary that actually consumes the projection.
    /// </para>
    /// </summary>
    [JsonPropertyOrder(21)]
    [JsonPropertyName("execution_mode")]
    public ExecutionMode? ExecutionMode { get; init; }

    /// <summary>
    /// The work item this run is serving, for a dispatcher child (ADR-E8, ADR-PA26); <see langword="null"/>
    /// for every run that is not one. Without it every child of an engagement is indistinguishable
    /// in the projection and in the engagement timeline — nobody can say which ticket a given run
    /// is serving. It is a field, never a component of the instance id (ADR-PA20).
    /// <para>
    /// <b>Additive and optional</b> per the ADR-E15 floor: snapshots written before this field read
    /// as <see langword="null"/>, which is what they were.
    /// </para>
    /// </summary>
    [JsonPropertyOrder(22)]
    [JsonPropertyName("work_item_id")]
    public string? WorkItemId { get; init; }

    /// <summary>
    /// Why this execution failed (S13.120) — the first faulting node, the exception's
    /// type and its bounded, secret-free message — beside <see cref="FailureClassification"/>'s
    /// reason code. Written by the orchestrator from the failure it observed. Absent on snapshots
    /// written before this field existed, and on those a consumer's recovery sweep heals: the sweep
    /// sees the orchestration's fault rather than the node's, and saying nothing is better than
    /// naming the wrong node.
    /// <para>
    /// <b>Additive and optional</b> per the ADR-E15 floor: snapshots and activity inputs recorded
    /// before this field read as <see langword="null"/>, and <see cref="Validate"/> does not require it.
    /// </para>
    /// </summary>
    [JsonPropertyOrder(23)]
    [JsonPropertyName("failure_detail")]
    public ExecutionFailureDetail? FailureDetail { get; init; }

    /// <summary>
    /// Who ended this run through the governed terminate (S13.149, doc 20), when <see cref="Status"/>
    /// is <see cref="ExecutionStatus.Terminated"/>: the terminating principal, attributed as
    /// <see cref="InitiatedBy"/> is (ADR-E8) — an explicit <c>system:*</c> actor when a machine terminated it.
    /// <para>
    /// <b>Additive and optional</b> per the ADR-E15 floor: snapshots written before this field read as
    /// <see langword="null"/>, and it is omitted on every snapshot that is not terminated.
    /// <see cref="Validate"/> requires it, with <see cref="TerminationReason"/> and
    /// <see cref="TerminatedAtUtc"/>, only when the status is terminated.
    /// </para>
    /// </summary>
    [JsonPropertyOrder(24)]
    [JsonPropertyName("terminated_by")]
    public string? TerminatedBy { get; init; }

    /// <summary>The reason the terminating person gave (doc 20 makes it mandatory). Additive and optional, as <see cref="TerminatedBy"/>.</summary>
    [JsonPropertyOrder(25)]
    [JsonPropertyName("termination_reason")]
    public string? TerminationReason { get; init; }

    /// <summary>When the run was terminated, in UTC. Additive and optional, as <see cref="TerminatedBy"/>.</summary>
    [JsonPropertyOrder(26)]
    [JsonPropertyName("terminated_at_utc")]
    public DateTime? TerminatedAtUtc { get; init; }

    /// <summary>
    /// The version of the governed contract-budgets record the run's validator budgets came from (consumer
    /// S13.147, ADR-PA55), copied from the orchestration input's <c>contract_budgets_version</c> at every
    /// checkpoint so the audit consolidator can sign it into the run's record.
    /// <para>
    /// <b>Additive and optional</b> per the ADR-E15 floor: <see langword="null"/> (omitted on the wire) when the
    /// run pinned no budgets record, and on snapshots written before this field existed.
    /// </para>
    /// </summary>
    [JsonPropertyOrder(27)]
    [JsonPropertyName("contract_budgets_version")]
    public int? ContractBudgetsVersion { get; init; }

    /// <inheritdoc />
    public void Validate()
    {
        var violations = new List<string>();

        if (DefinitionVersion < 1)
        {
            violations.Add("definition_version must be at least 1.");
        }

        if (Sequence < 0)
        {
            violations.Add("sequence must not be negative.");
        }

        if (Status == ExecutionStatus.PausedAtGate && string.IsNullOrWhiteSpace(PausedAtGateId))
        {
            violations.Add("paused_at_gate_id is required when status is paused_at_gate.");
        }

        if (ExecutionFailureRule.RequiresClassification(Status) && string.IsNullOrWhiteSpace(FailureClassification))
        {
            violations.Add($"failure_classification is required when status is {Status.Name}.");
        }

        if (FailureDetail is not null)
        {
            violations.AddRange(FailureDetail.Violations());
        }

        violations.AddRange(ExecutionTerminationRule.Violations(this));

        if (violations.Count > 0)
        {
            throw new ContractViolationException(nameof(ExecutionSnapshot), violations);
        }
    }
}
