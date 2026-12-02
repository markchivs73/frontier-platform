using Frontier.Platform.Abstractions;
using Frontier.Platform.Serialization;
using Frontier.TestSupport;

namespace Frontier.Platform.Workflow.Model.Tests.Serialization;

/// <summary>
/// S1.6 contract test suite (canonical-serialization skill, QG-1): every
/// <see cref="IVersionedContract"/> serializes to byte-identical canonical bytes across
/// cultures, matches its committed golden file, and round-trips without change.
/// </summary>
public sealed class ContractGoldenFileTests
{

    [Fact]
    public void ExecutionSnapshot_SerializesStablyAndRoundTrips() =>
        ContractRoundTripAssertions.AssertStableAndRoundTrips(ContractSamples.ExecutionSnapshot(), "execution_snapshot.json");

    /// <summary>S9.45: the new <c>failure_classification</c> field's wire shape, distinct from the paused-at-gate sample above.</summary>
    [Fact]
    public void ExecutionSnapshot_PausedOnFailure_SerializesStablyAndRoundTrips() =>
        ContractRoundTripAssertions.AssertStableAndRoundTrips(ContractSamples.ExecutionSnapshotPausedOnFailure(), "execution_snapshot_paused_on_failure.json");

    /// <summary>S13.120: the <c>failure_detail</c> wire shape — node, exception type, bounded message — appended after everything the paused-on-failure golden already pins.</summary>
    [Fact]
    public void ExecutionSnapshotWithFailureDetail_SerializesStablyAndRoundTrips() =>
        ContractRoundTripAssertions.AssertStableAndRoundTrips(ContractSamples.ExecutionSnapshotWithFailureDetail(), "execution_snapshot_failure_detail.json");

    /// <summary>ADR-PA47: a failed run's last checkpoint — the paused-on-failure shape above under the <c>failed</c> status.</summary>
    [Fact]
    public void ExecutionSnapshotFailed_SerializesStablyAndRoundTrips() =>
        ContractRoundTripAssertions.AssertStableAndRoundTrips(ContractSamples.ExecutionSnapshotFailed(), "execution_snapshot_failed.json");

    /// <summary>
    /// ADR-PA26: a dispatcher child's snapshot carries its mode and its work item. New golden —
    /// every existing snapshot golden above is untouched, which is the compatibility claim.
    /// </summary>
    [Fact]
    public void ExecutionSnapshotDispatcherChild_SerializesStablyAndRoundTrips() =>
        ContractRoundTripAssertions.AssertStableAndRoundTrips(ContractSamples.ExecutionSnapshotDispatcherChild(), "execution_snapshot_dispatcher_child.json");

    /// <summary>ADR-PA53: a recorded decision's <c>authority</c>, after its existing members. New golden; every older snapshot golden is unchanged.</summary>
    [Fact]
    public void ExecutionSnapshotWithDecisionAuthority_SerializesStablyAndRoundTrips() =>
        ContractRoundTripAssertions.AssertStableAndRoundTrips(ContractSamples.ExecutionSnapshotWithDecisionAuthority(), "execution_snapshot_decision_authority.json");

    /// <summary>S13.149: a terminated run's <c>terminated_by</c>, <c>termination_reason</c> and <c>terminated_at_utc</c>, after every existing member. New golden; every older snapshot golden is unchanged.</summary>
    [Fact]
    public void ExecutionSnapshotTerminated_SerializesStablyAndRoundTrips() =>
        ContractRoundTripAssertions.AssertStableAndRoundTrips(ContractSamples.ExecutionSnapshotTerminated(), "execution_snapshot_terminated.json");

    /// <summary>S13.147 (ADR-PA55): <c>contract_budgets_version</c> after every existing member. New golden; every older snapshot golden is unchanged.</summary>
    [Fact]
    public void ExecutionSnapshotWithContractBudgetsVersion_SerializesStablyAndRoundTrips() =>
        ContractRoundTripAssertions.AssertStableAndRoundTrips(ContractSamples.ExecutionSnapshot() with { ContractBudgetsVersion = 3 }, "execution_snapshot_contract_budgets_version.json");

    [Fact]
    public void WorkflowDefinition_SerializesStablyAndRoundTrips() =>
        ContractRoundTripAssertions.AssertStableAndRoundTrips(ContractSamples.WorkflowDefinition(), "workflow_definition.json");

    [Fact]
    public void WorkflowDefinitionDecisionBranches_SerializesStablyAndRoundTrips() =>
        ContractRoundTripAssertions.AssertStableAndRoundTrips(ContractSamples.WorkflowDefinitionDecisionBranches(), "workflow_definition_decision_branches.json");

    /// <summary>ADR-E27: embedded contracts, MCP contract refs and an edge projection. New golden; every older definition golden is unchanged.</summary>
    [Fact]
    public void WorkflowDefinitionWithContracts_SerializesStablyAndRoundTrips() =>
        ContractRoundTripAssertions.AssertStableAndRoundTrips(ContractSamples.WorkflowDefinitionWithContracts(), "workflow_definition_contracts.json");

    /// <summary>ADR-PA40: an agent-backed node with no instructions_ref omits the field. New golden; every older definition golden is unchanged.</summary>
    [Fact]
    public void WorkflowDefinitionAgentBacked_SerializesStablyAndRoundTrips() =>
        ContractRoundTripAssertions.AssertStableAndRoundTrips(ContractSamples.WorkflowDefinitionAgentBacked(), "workflow_definition_agent_backed.json");

    /// <summary>ADR-PA42: an agent node's pinned <c>tool_contracts</c>, after <c>tool_refs</c>. New golden; every older definition golden is unchanged.</summary>
    [Fact]
    public void WorkflowDefinitionWithToolContracts_SerializesStablyAndRoundTrips() =>
        ContractRoundTripAssertions.AssertStableAndRoundTrips(ContractSamples.WorkflowDefinitionWithToolContracts(), "workflow_definition_tool_contracts.json");

    /// <summary>S13.238: an optional description and tags, after <c>mode</c>. New golden; every older definition golden is unchanged.</summary>
    [Fact]
    public void WorkflowDefinitionWithDescriptionAndTags_SerializesStablyAndRoundTrips() =>
        ContractRoundTripAssertions.AssertStableAndRoundTrips(ContractSamples.WorkflowDefinitionWithDescriptionAndTags(), "workflow_definition_description_tags.json");

    /// <summary>S13.238: null description and tags are absent from the bytes; an empty string and an empty list are written.</summary>
    [Fact]
    public void DescriptionAndTags_NullAreOmitted_EmptyAreWritten()
    {
        var none = System.Text.Encoding.UTF8.GetString(CanonicalProfile.SerializeCanonical(ContractSamples.WorkflowDefinitionWithPinnedWrites()));
        var empty = System.Text.Encoding.UTF8.GetString(CanonicalProfile.SerializeCanonical(ContractSamples.WorkflowDefinitionWithPinnedWrites() with { Description = "", Tags = [] }));

        Assert.DoesNotContain("\"description\"", none, StringComparison.Ordinal);
        Assert.DoesNotContain("\"tags\"", none, StringComparison.Ordinal);
        Assert.EndsWith("\"mode\":\"one_shot\",\"description\":\"\",\"tags\":[]}", empty, StringComparison.Ordinal);
    }

    /// <summary>ADR-PA41: an MCP node's pinned <c>writes</c>, both values. New golden; every older definition golden is unchanged.</summary>
    [Fact]
    public void WorkflowDefinitionWithPinnedWrites_SerializesStablyAndRoundTrips() =>
        ContractRoundTripAssertions.AssertStableAndRoundTrips(ContractSamples.WorkflowDefinitionWithPinnedWrites(), "workflow_definition_mcp_writes.json");

    /// <summary>ADR-E27 D15: a step's contract hashes. New golden; every older snapshot golden is unchanged.</summary>
    [Fact]
    public void ExecutionSnapshotWithContractHashes_SerializesStablyAndRoundTrips() =>
        ContractRoundTripAssertions.AssertStableAndRoundTrips(ContractSamples.ExecutionSnapshotWithContractHashes(), "execution_snapshot_contract_hashes.json");

    /// <summary>ADR-PA41: an MCP step's audit fields. New golden; every older snapshot golden is unchanged.</summary>
    [Fact]
    public void ExecutionSnapshotWithMcpStep_SerializesStablyAndRoundTrips() =>
        ContractRoundTripAssertions.AssertStableAndRoundTrips(ContractSamples.ExecutionSnapshotWithMcpStep(), "execution_snapshot_mcp_step.json");

    /// <summary>ADR-E27 D13: the gate-decision contract a decided gate emits.</summary>
    [Fact]
    public void GateDecision_SerializesStablyAndRoundTrips() =>
        ContractRoundTripAssertions.AssertStableAndRoundTrips(ContractSamples.GateDecision(), "gate_decision.json");

    [Fact]
    public void ExecutionSnapshotSkipped_SerializesStablyAndRoundTrips() =>
        ContractRoundTripAssertions.AssertStableAndRoundTrips(ContractSamples.ExecutionSnapshotSkipped(), "execution_snapshot_skipped.json");


    [Fact]
    public void ConsolidateAuditInput_SerializesStablyAndRoundTrips() =>
        ContractRoundTripAssertions.AssertByteStableAndRoundTrips(ContractSamples.ConsolidateAuditInput());

    /// <summary>
    /// S13.240 (ADR-PA46): the failure path's input names the status it attests as <c>final_status</c>, last;
    /// the completed path's leaves it null and omitted, so the input it has always recorded is byte-identical.
    /// </summary>
    [Fact]
    public void ConsolidateAuditInput_FinalStatus_IsLastWhenSetAndOmittedWhenNull()
    {
        var withStatus = ContractSamples.ConsolidateAuditInput() with { FinalStatus = ExecutionStatus.Failed };

        ContractRoundTripAssertions.AssertByteStableAndRoundTrips(withStatus);
        Assert.EndsWith(",\"final_status\":\"failed\"}", System.Text.Encoding.UTF8.GetString(Frontier.Platform.Serialization.CanonicalProfile.SerializeCanonical(withStatus)), StringComparison.Ordinal);
        Assert.DoesNotContain("final_status", System.Text.Encoding.UTF8.GetString(Frontier.Platform.Serialization.CanonicalProfile.SerializeCanonical(ContractSamples.ConsolidateAuditInput())), StringComparison.Ordinal);
    }

    [Fact]
    public void PayloadRef_SerializesStablyAndRoundTrips() =>
        ContractRoundTripAssertions.AssertStableAndRoundTrips(ContractSamples.PayloadRef(), "payload_ref.json");

    [Fact]
    public void ExecutionSnapshotInitiated_SerializesStablyAndRoundTrips() =>
        ContractRoundTripAssertions.AssertStableAndRoundTrips(ContractSamples.ExecutionSnapshotInitiated(), "execution_snapshot_initiated.json");

    [Fact]
    public void ExecutionSnapshotWithContextPin_IsByteStableAndRoundTrips() =>
        ContractRoundTripAssertions.AssertStableAndRoundTrips(ContractSamples.ExecutionSnapshotWithContextPin(), "execution_snapshot_context_pin.json");

    [Fact]
    public void ExecutionSnapshotWithHostBuild_SerializesStablyAndRoundTrips() =>
        ContractRoundTripAssertions.AssertStableAndRoundTrips(ContractSamples.ExecutionSnapshotWithHostBuild(), "execution_snapshot_host_build.json");

    [Fact]
    public void TypedPayloadByRef_SerializesStablyAndRoundTrips() =>
        ContractRoundTripAssertions.AssertStableAndRoundTrips(ContractSamples.TypedPayloadByRef(), "typed_payload.json");

    [Fact]
    public void TypedPayloadInline_SerializesStablyAndRoundTrips() =>
        ContractRoundTripAssertions.AssertByteStableAndRoundTrips(ContractSamples.TypedPayloadInline());

    /// <summary>
    /// S13.22 — <see cref="WorkItem"/> is a <b>live wire contract</b> and gets the full treatment.
    /// <para>
    /// It carried <c>required object Payload</c>, which is not a contract at all: <c>object</c>
    /// deserializes as a <c>JsonElement</c>, so every consumer re-inspects an untyped blob and the
    /// ADR-E1 tonnage path (a large payload staged by reference) has nowhere to live. That is K4
    /// erosion in the one place it matters most — this is <em>external</em> input crossing into DTF
    /// history, where the bytes are evidential and permanent. ADR-E2's <see cref="TypedPayload"/>
    /// is the engine's one generic carriage for exactly this, inline or by reference, naming the
    /// schema its content conforms to.
    /// </para>
    /// <para>
    /// A golden file is therefore not ceremony here: a work item's bytes sit in the durable history
    /// of an eternal instance and are replayed for as long as it lives.
    /// </para>
    /// </summary>
    [Fact]
    public void WorkItem_SerializesStablyAndRoundTrips() =>
        ContractRoundTripAssertions.AssertStableAndRoundTrips(ContractSamples.WorkItem(), "work_item.json");

    /// <summary>The inline-envelope, no-directing-human variant: <c>directed_by</c> is omitted, not null.</summary>
    [Fact]
    public void WorkItemInline_SerializesStablyAndRoundTrips() =>
        ContractRoundTripAssertions.AssertByteStableAndRoundTrips(ContractSamples.WorkItemInline());
}
