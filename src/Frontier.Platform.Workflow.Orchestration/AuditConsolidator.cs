
using Frontier.Platform.Abstractions;
using Frontier.Platform.Audit;
using Frontier.Platform.Workflow.Model;

namespace Frontier.Platform.Workflow.Orchestration;

/// <summary>
/// <see cref="IAuditConsolidator"/> implementing doc 05 §4's consolidation algorithm:
/// joins the final <see cref="ExecutionSnapshot"/> (DTF-side evidence — completed steps,
/// human decisions, status) with staged <see cref="AuditTelemetryRecord"/>s (MAF-side
/// evidence — agent invocations, cache metrics, C-15) into one unsigned
/// <see cref="AuditRecord"/>. <see cref="AuditRecord.ValidatorOutcomes"/> is always
/// <c>[]</c> — no validators exist until Stage 6. Since S13.240 it closes failed and terminated runs
/// too: <see cref="ConsolidateAuditInput.FinalStatus"/> names the status attested, and the snapshot's
/// failure or termination fields ride on the record (<see cref="AuditOutcomeProjector"/>).
/// </summary>
internal sealed class AuditConsolidator(IExecutionSnapshotReader snapshotReader, IAuditTelemetryStaging telemetryStaging) : IAuditConsolidator
{
    /// <inheritdoc />
    public async Task<AuditRecord> ConsolidateAsync(ConsolidateAuditInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);

        var snapshot = await snapshotReader.GetLatestAsync(input.ExecutionId, input.EngagementId, cancellationToken)
            ?? throw new InvalidOperationException($"No execution snapshot found for '{input.ExecutionId}' (doc 05 §4 step 4 requires the final checkpoint).");
        var telemetry = await telemetryStaging.GetForExecutionAsync(input.ExecutionId, cancellationToken);

        return AuditOutcomeProjector.EnsureEvidenced(BuildAuditRecord(input, input.EngagementId, input.WorkflowId, snapshot, telemetry));
    }

    private const string SandboxEngagementIdPrefix = "SANDBOX-";

    /// <summary>Assembles the unsigned <see cref="AuditRecord"/> from its consolidated parts (doc 05 §4 step 4).</summary>
    internal static AuditRecord BuildAuditRecord(
        ConsolidateAuditInput input,
        string engagementId,
        string workflowId,
        ExecutionSnapshot snapshot,
        IReadOnlyList<AuditTelemetryRecord> telemetry) => new()
    {
        ExecutionId = input.ExecutionId,
        EngagementId = engagementId,
        WorkflowId = workflowId,
        DefinitionVersion = snapshot.DefinitionVersion,
        DefinitionHash = input.DefinitionHash,
        StartedAtUtc = input.StartedAtUtc,
        ClosedAtUtc = snapshot.CheckpointedAtUtc,
        // S13.240: the status the caller attests (the failure path's failed) over the checkpoint's own.
        FinalStatus = input.FinalStatus ?? snapshot.Status,
        OrchestrationEvents = WorkflowEventProjector.Project(snapshot, input.StartedAtUtc, input.FinalStatus),
        AgentInvocations = AgentInvocationProjector.Project(telemetry),
        ValidatorOutcomes = [],
        HumanDecisions = HumanDecisionProjector.Project(snapshot.Decisions),
        CacheMetrics = CacheMetricsAggregator.Aggregate(telemetry),
        // S13.60: the context the run was assembled from, copied from the snapshot (which carries the
        // final pin), beside the definition hash it has always carried.
        DynamicContextEpoch = snapshot.DynamicContextEpoch,
        DynamicContextHash = snapshot.DynamicContextHash,
        // ADR-PA41: each mcp_tool step and the contract hashes that validated it (ADR-E27 D15).
        McpToolInvocations = McpToolInvocationProjector.Project(snapshot.CompletedSteps),
        // S9.38e: SANDBOX-{guid} engagement ids are minted only by S9.38a's TestRunExecutorAdapter.
        Sandbox = engagementId.StartsWith(SandboxEngagementIdPrefix, StringComparison.Ordinal) ? true : null,
        Failure = AuditOutcomeProjector.Failure(snapshot),
        Termination = AuditOutcomeProjector.Termination(snapshot),
        // S13.147 (ADR-PA55): which governed budgets version the run's validator budgets came from.
        ContractBudgetsVersion = snapshot.ContractBudgetsVersion,
    };
}
