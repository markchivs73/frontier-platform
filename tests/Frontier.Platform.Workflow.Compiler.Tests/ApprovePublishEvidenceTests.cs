using Frontier.Platform.Workflow.Compiler.Storage;
using Frontier.Platform.Workflow.Model;
using Moq;
using Xunit;

namespace Frontier.Platform.Workflow.Compiler.Tests;

/// <summary>
/// S13.316 (ADR-PA57; the S13.244 brief's D1–D7, decided by Mark 2026-12-16): <see cref="DefinitionLifecycleService.ApproveAsync"/>
/// refuses a revision with no passing sandbox run of its definition, beside the distinct-approver and revision
/// checks and before anything is validated, pinned or written.
/// </summary>
public sealed class ApprovePublishEvidenceTests
{
    private const string WorkflowId = "wf-evidence";
    private const string ProposalId = "prop-evidence";
    private const string Revision = "rev-1";

    private readonly Mock<IDefinitionStore> _store = new();
    private readonly Mock<IDefinitionCompiler> _compiler = new Mock<IDefinitionCompiler>().PassesValidation();
    private readonly DefinitionValidator _hasher = new([]);
    private readonly DefinitionDraftDocument _draft = new()
    {
        Id = $"{WorkflowId}:draft",
        WorkflowId = WorkflowId,
        State = "draft",
        BaseVersion = 0,
        DraftRevision = Revision,
        Definition = WorkflowDefinitionFixture.MinimalDefinition(),
        LastEditedBy = "user:proposer",
        LastEditedUtc = DateTime.UtcNow,
    };

    public ApprovePublishEvidenceTests()
    {
        _store.Setup(s => s.GetProposalAsync(ProposalId, It.IsAny<CancellationToken>())).ReturnsAsync(new PublishProposalDocument
        {
            Id = ProposalId,
            WorkflowId = WorkflowId,
            DraftRevision = Revision,
            ProposerId = "user:proposer",
            ProposedAtUtc = DateTime.UtcNow,
            ValidationReportRef = new ValidationReportRef { DocumentId = "report-1" },
            State = ProposalState.InReview,
        });
        _store.Setup(s => s.GetDraftAsync(WorkflowId, It.IsAny<CancellationToken>())).ReturnsAsync(_draft);
        _store.Setup(s => s.GetValidationReportAsync(WorkflowId, Revision, It.IsAny<CancellationToken>())).ReturnsAsync(new ValidationReportDocument
        {
            Id = "report-1",
            WorkflowId = WorkflowId,
            DraftRevision = Revision,
            ValidatedAtUtc = DateTime.UtcNow,
            Outcome = ValidationOutcome.Pass,
            Findings = [],
            ResourceVersions = new Dictionary<string, string>(),
        });
        _store.Setup(s => s.GetAllVersionsAsync(WorkflowId, It.IsAny<CancellationToken>())).ReturnsAsync([]);
        _store.Setup(s => s.ApproveAndPublishAsync(It.IsAny<PublishProposalDocument>(), It.IsAny<DefinitionVersionDocument>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        _compiler.Setup(c => c.ComputeDefinitionHash(It.IsAny<WorkflowDefinition>())).Returns((WorkflowDefinition d) => _hasher.ComputeDefinitionHash(d));
    }

    private string DraftHash => _hasher.ComputeDefinitionHash(_draft.Definition);

    private DefinitionLifecycleService Service(PublishGovernanceConfig? governance = null) =>
        new(_store.Object, _compiler.Object, NoRegistryContracts.Embedder, governance);

    private void ArrangeRuns(params TestRunDocument[] runs) =>
        _store.Setup(s => s.ListTestRunsAsync(WorkflowId, It.IsAny<CancellationToken>())).ReturnsAsync(runs);

    private Task<PublishedVersion> ApproveAsync() => Service().ApproveAsync(ProposalId, "user:approver", CancellationToken.None);

    private void VerifyNothingValidatedOrWritten()
    {
        _compiler.Verify(c => c.ValidateAsync(It.IsAny<WorkflowDefinition>(), It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
        _store.Verify(s => s.ApproveAndPublishAsync(It.IsAny<PublishProposalDocument>(), It.IsAny<DefinitionVersionDocument>(), It.IsAny<CancellationToken>()), Times.Never);
        _store.Verify(s => s.DeleteDesignConversationAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ApproveAsync_NoTestRuns_IsRefusedWithEvidenceMissing_AndValidatesAndWritesNothing()
    {
        ArrangeRuns();

        var ex = await Assert.ThrowsAsync<PublishEvidenceMissingException>(ApproveAsync);

        Assert.Equal(ProposalId, ex.ProposalId);
        Assert.Equal(DraftHash, ex.DefinitionHash);
        VerifyNothingValidatedOrWritten();
    }

    [Fact]
    public async Task ApproveAsync_PassingRunOfTheDraftsDefinitionHash_Publishes()
    {
        ArrangeRuns(PassingTestRun.Of(WorkflowId, Revision, DraftHash));

        var published = await ApproveAsync();

        Assert.Equal(1, published.DefinitionVersion);
    }

    /// <summary>D1·B: the hash binds, so a run of the same bytes under an earlier revision stands as evidence.</summary>
    [Fact]
    public async Task ApproveAsync_PassingRunOfTheSameDefinitionUnderAnotherRevision_Publishes()
    {
        ArrangeRuns(PassingTestRun.Of(WorkflowId, "rev-earlier", DraftHash));

        var published = await ApproveAsync();

        Assert.Equal(1, published.DefinitionVersion);
    }

    /// <summary>A stamped hash outranks the revision: a run of other bytes never binds.</summary>
    [Fact]
    public async Task ApproveAsync_HashedRunOfAnotherDefinition_IsRefusedEvenAtTheSameRevision()
    {
        ArrangeRuns(PassingTestRun.Of(WorkflowId, Revision, "sha256:other"));

        await Assert.ThrowsAsync<PublishEvidenceMissingException>(ApproveAsync);
        VerifyNothingValidatedOrWritten();
    }

    /// <summary>A run started before the hash was stamped binds by its draft revision (7-day TTL).</summary>
    [Fact]
    public async Task ApproveAsync_UnhashedRunOfTheRevision_Publishes_AndOfAnotherRevision_IsRefused()
    {
        ArrangeRuns(PassingTestRun.Of(WorkflowId, Revision));
        Assert.Equal(1, (await ApproveAsync()).DefinitionVersion);

        ArrangeRuns(PassingTestRun.Of(WorkflowId, "rev-other"));
        await Assert.ThrowsAsync<PublishEvidenceMissingException>(ApproveAsync);
    }

    /// <summary>D3: only completed-and-succeeded passes; a failed, running or null-status run never does.</summary>
    [Theory]
    [InlineData(TestRunStatus.Failed, false)]
    [InlineData(TestRunStatus.Completed, false)]
    [InlineData(TestRunStatus.Running, true)]
    [InlineData(TestRunStatus.PausedAtGate, true)]
    [InlineData(null, true)]
    public async Task ApproveAsync_RunThatDidNotCompleteAndSucceed_IsRefused(string? status, bool success)
    {
        ArrangeRuns(PassingTestRun.Of(WorkflowId, Revision, DraftHash) with { Status = status, Success = success });

        await Assert.ThrowsAsync<PublishEvidenceMissingException>(ApproveAsync);
        VerifyNothingValidatedOrWritten();
    }

    /// <summary>D3: either gate mode counts.</summary>
    [Fact]
    public async Task ApproveAsync_PassingInteractiveRun_Publishes()
    {
        ArrangeRuns(PassingTestRun.Of(WorkflowId, Revision, DraftHash) with { GateMode = nameof(TestRunGateMode.Interactive) });

        Assert.Equal(1, (await ApproveAsync()).DefinitionVersion);
    }

    /// <summary>D4: a run that completed more than 7 days ago is not evidence, even if Cosmos has not yet removed it.</summary>
    [Fact]
    public async Task ApproveAsync_PassingRunOlderThanTheRetentionWindow_IsRefused()
    {
        ArrangeRuns(PassingTestRun.Of(WorkflowId, Revision, DraftHash) with { CompletedAtUtc = DateTime.UtcNow.AddDays(-8) });

        await Assert.ThrowsAsync<PublishEvidenceMissingException>(ApproveAsync);
    }

    /// <summary>The distinct-approver refusal comes first and reads no runs.</summary>
    [Fact]
    public async Task ApproveAsync_ProposerApprovingUnderDistinctApprover_IsRefusedBeforeTheRunsAreRead()
    {
        ArrangeRuns(PassingTestRun.Of(WorkflowId, Revision, DraftHash));
        var service = Service(new PublishGovernanceConfig(RequireDistinctApprover: true));

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => service.ApproveAsync(ProposalId, "user:proposer", CancellationToken.None));

        Assert.IsNotType<PublishEvidenceMissingException>(ex);
        _store.Verify(s => s.ListTestRunsAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>The hash the sandbox stamps at start is the hash approval checks, for the same stored draft.</summary>
    [Fact]
    public async Task ApproveAsync_RunStampedByTheTestRunService_IsTheEvidenceForTheSameDraft()
    {
        TestRunDocument? stamped = null;
        _store.Setup(s => s.PersistTestRunAsync(It.IsAny<TestRunDocument>(), It.IsAny<CancellationToken>()))
            .Callback<TestRunDocument, CancellationToken>((d, _) => stamped = d)
            .ReturnsAsync((TestRunDocument d, CancellationToken _) => d);
        _compiler.Setup(c => c.ValidateStructural(It.IsAny<WorkflowDefinition>())).Returns([]);
        var executor = new Mock<ITestRunExecutor>();
        executor.Setup(e => e.StartAsync(It.IsAny<string>(), It.IsAny<WorkflowDefinition>(), It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync("run-1");
        var telemetry = new Mock<ITestRunTelemetryReader>();
        telemetry.Setup(t => t.GetCostMetricsAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(new TestRunCostMetrics
        {
            TotalTokens = 0, InputTokens = 0, OutputTokens = 0, CacheReadTokens = 0, CacheWriteTokens = 0, EstimatedCost = 0m, BudgetExceeded = false,
        });
        var sandbox = new TestRunService(_store.Object, _compiler.Object, executor.Object, telemetry.Object, Mock.Of<ITestRunArtifactReader>(), NoRegistryContracts.Embedder);

        await sandbox.StartAsync(WorkflowId, new TestRunRequest { SampleInputs = new { }, GateMode = TestRunGateMode.AutoApprove }, CancellationToken.None);
        ArrangeRuns(stamped! with { Status = TestRunStatus.Completed, Success = true, CompletedAtUtc = DateTime.UtcNow, DraftRevision = "rev-elsewhere" });

        Assert.Equal(1, (await ApproveAsync()).DefinitionVersion);
    }
}
