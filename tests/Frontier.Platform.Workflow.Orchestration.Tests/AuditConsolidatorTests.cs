
using Frontier.Platform.Abstractions;
using Frontier.Platform.Audit;
using Frontier.Platform.Workflow.Model;
using Frontier.Platform.Workflow.Orchestration;
using Frontier.TestSupport;

namespace Frontier.Platform.Workflow.Orchestration.Tests;

/// <summary>S5.4 tests for <see cref="AuditConsolidator"/> (doc 05 §4 step 4).</summary>
public sealed class AuditConsolidatorTests
{
    private static readonly ConsolidateAuditInput Input = new()
    {
        ExecutionId = "E2E::Acme::Admin-Website::wf-1",
        EngagementId = "E2E::Acme::Admin-Website",
        WorkflowId = "wf-1",
        DefinitionHash = "abcdef0123456789abcdef0123456789abcdef0123456789abcdef01234567",
        StartedAtUtc = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
    };

    [Fact]
    public async Task ConsolidateAsync_NullInput_ThrowsArgumentNullException()
    {
        var consolidator = new AuditConsolidator(new FakeExecutionSnapshotReader(null), new FakeAuditTelemetryStaging([]));

        await Assert.ThrowsAsync<ArgumentNullException>(() => consolidator.ConsolidateAsync(null!, CancellationToken.None));
    }

    [Fact]
    public async Task ConsolidateAsync_NoSnapshotFound_ThrowsInvalidOperationException()
    {
        var consolidator = new AuditConsolidator(new FakeExecutionSnapshotReader(null), new FakeAuditTelemetryStaging([]));

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => consolidator.ConsolidateAsync(Input, CancellationToken.None));

        Assert.Contains(Input.ExecutionId, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ConsolidateAsync_BuildsAuditRecordFromSnapshotAndTelemetry()
    {
        // The snapshot an execution writes carries the same identity its input did; the fixture
        // says so explicitly now that the record's identity comes from the input rather than from
        // parsing the id (ADR-PA15), so a divergence here would be a fixture bug, not a behaviour.
        var snapshot = WorkflowEventProjectorTests.Snapshot() with
        {
            ExecutionId = Input.ExecutionId,
            EngagementId = Input.EngagementId,
            WorkflowId = Input.WorkflowId,
        };
        var telemetry = TelemetrySamples.Record() with { ExecutionId = snapshot.ExecutionId };
        var consolidator = new AuditConsolidator(new FakeExecutionSnapshotReader(snapshot), new FakeAuditTelemetryStaging([telemetry]));

        var record = await consolidator.ConsolidateAsync(Input, CancellationToken.None);

        // Identity is asserted against the *input*: that is where ADR-PA15 says it comes from.
        Assert.Equal(Input.ExecutionId, record.ExecutionId);
        Assert.Equal(Input.EngagementId, record.EngagementId);
        Assert.Equal(Input.WorkflowId, record.WorkflowId);
        Assert.Equal(snapshot.DefinitionVersion, record.DefinitionVersion);
        Assert.Equal(Input.DefinitionHash, record.DefinitionHash);
        Assert.Equal(Input.StartedAtUtc, record.StartedAtUtc);
        Assert.Equal(snapshot.CheckpointedAtUtc, record.ClosedAtUtc);
        Assert.Equal(snapshot.Status, record.FinalStatus);
        Assert.Equal(WorkflowEventProjector.Project(snapshot, Input.StartedAtUtc), record.OrchestrationEvents);
        Assert.Equal(AgentInvocationProjector.Project([telemetry]), record.AgentInvocations);
        Assert.Empty(record.ValidatorOutcomes);
        Assert.Equal(HumanDecisionProjector.Project(snapshot.Decisions), record.HumanDecisions);
        Assert.Equal(CacheMetricsAggregator.Aggregate([telemetry]), record.CacheMetrics);
    }

    /// <summary>ADR-PA41: the record names each MCP step and the contract hashes that validated it (ADR-E27 D15).</summary>
    [Fact]
    public void BuildAuditRecord_McpStep_IsRecordedWithItsContractHashes()
    {
        var snapshot = WorkflowEventProjectorTests.Snapshot();
        snapshot = snapshot with { CompletedSteps = [.. snapshot.CompletedSteps, McpToolInvocationProjectorTests.McpStep()] };

        var record = AuditConsolidator.BuildAuditRecord(Input, snapshot.EngagementId, snapshot.WorkflowId, snapshot, []);

        var invocation = Assert.Single(record.McpToolInvocations!);
        Assert.Equal(McpToolInvocationProjector.ToMcpToolInvocation(McpToolInvocationProjectorTests.McpStep()), invocation);
    }

    /// <summary>An execution with no MCP step leaves the field out, so its record keeps the bytes it had.</summary>
    [Fact]
    public void BuildAuditRecord_NoMcpStep_LeavesMcpToolInvocationsNull()
    {
        var snapshot = WorkflowEventProjectorTests.Snapshot();

        Assert.Null(AuditConsolidator.BuildAuditRecord(Input, snapshot.EngagementId, snapshot.WorkflowId, snapshot, []).McpToolInvocations);
    }

    [Fact]
    public void BuildAuditRecord_AlwaysSetsEmptyValidatorOutcomes()
    {
        var snapshot = WorkflowEventProjectorTests.Snapshot();

        var record = AuditConsolidator.BuildAuditRecord(Input, snapshot.EngagementId, snapshot.WorkflowId, snapshot, []);

        Assert.Empty(record.ValidatorOutcomes);
    }

    [Fact]
    public void BuildAuditRecord_SandboxEngagementId_SetsSandboxTrue()
    {
        var snapshot = WorkflowEventProjectorTests.Snapshot();

        var record = AuditConsolidator.BuildAuditRecord(Input, "SANDBOX-abc123", snapshot.WorkflowId, snapshot, []);

        Assert.True(record.Sandbox);
    }

    [Fact]
    public void BuildAuditRecord_RealEngagementId_LeavesSandboxNull()
    {
        var snapshot = WorkflowEventProjectorTests.Snapshot();

        var record = AuditConsolidator.BuildAuditRecord(Input, snapshot.EngagementId, snapshot.WorkflowId, snapshot, []);

        Assert.Null(record.Sandbox);
    }

    [Fact]
    public void BuildAuditRecord_CopiesDynamicContextPinFromSnapshot()
    {
        // S13.60: the input-side half of "traceability of results to inputs", beside definition_hash.
        var snapshot = WorkflowEventProjectorTests.Snapshot() with { DynamicContextEpoch = 2, DynamicContextHash = "deadbeef" };

        var record = AuditConsolidator.BuildAuditRecord(Input, Input.EngagementId, Input.WorkflowId, snapshot, []);

        Assert.Equal(2, record.DynamicContextEpoch);
        Assert.Equal("deadbeef", record.DynamicContextHash);
    }

    [Fact]
    public void BuildAuditRecord_CopiesTheContractBudgetsVersionFromSnapshot()
    {
        // S13.147 (ADR-PA55): the signed record names the governed budgets version, not only the values the run carried.
        var snapshot = WorkflowEventProjectorTests.Snapshot() with { ContractBudgetsVersion = 7 };

        var record = AuditConsolidator.BuildAuditRecord(Input, Input.EngagementId, Input.WorkflowId, snapshot, []);

        Assert.Equal(7, record.ContractBudgetsVersion);
    }

    [Fact]
    public void BuildAuditRecord_SnapshotWithoutABudgetsVersion_OmitsIt()
    {
        var record = AuditConsolidator.BuildAuditRecord(Input, Input.EngagementId, Input.WorkflowId, WorkflowEventProjectorTests.Snapshot(), []);

        Assert.Null(record.ContractBudgetsVersion);
    }
}
