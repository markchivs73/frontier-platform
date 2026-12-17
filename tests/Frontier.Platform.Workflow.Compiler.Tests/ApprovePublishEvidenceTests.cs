using Frontier.Platform.Workflow.Compiler.Storage;
using Frontier.Platform.Workflow.Model;
using Moq;
using Xunit;

namespace Frontier.Platform.Workflow.Compiler.Tests;

/// <summary>
/// S13.316 (ADR-PA58; the S13.244 brief's D1–D7, decided by Mark 2026-12-16): <see cref="DefinitionLifecycleService.ApproveAsync"/>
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
        _store.Setup(s => s.GetAllDesignTurnsAsync(WorkflowId, It.IsAny<CancellationToken>())).ReturnsAsync([]);
        _store.Setup(s => s.ApproveAndPublishAsync(It.IsAny<PublishProposalDocument>(), It.IsAny<DefinitionVersionDocument>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        _compiler.Setup(c => c.ComputeDefinitionHash(It.IsAny<WorkflowDefinition>())).Returns((WorkflowDefinition d) => _hasher.ComputeDefinitionHash(d));
    }

    private string DraftHash => _hasher.ComputeDefinitionHash(_draft.Definition);

    private DefinitionLifecycleService Service(PublishGovernanceConfig? governance = null, IDefinitionContractEmbedder? embedder = null) =>
        new(_store.Object, _compiler.Object, embedder ?? NoRegistryContracts.Embedder, governance);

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

    /// <summary>The revision check comes before the gate: a stale draft is refused as edited, and no run is read.</summary>
    [Fact]
    public async Task ApproveAsync_DraftEditedSinceProposal_IsRefusedBeforeTheRunsAreRead()
    {
        _store.Setup(s => s.GetDraftAsync(WorkflowId, It.IsAny<CancellationToken>())).ReturnsAsync(_draft with { DraftRevision = "rev-2" });
        ArrangeRuns();

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(ApproveAsync);

        Assert.IsNotType<PublishEvidenceMissingException>(ex);
        _store.Verify(s => s.ListTestRunsAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>The gate comes before embedding: a refused approval pins no contract.</summary>
    [Fact]
    public async Task ApproveAsync_NoPassingRun_EmbedsNothing()
    {
        var embedder = new Mock<IDefinitionContractEmbedder>();
        ArrangeRuns();

        await Assert.ThrowsAsync<PublishEvidenceMissingException>(() => Service(embedder: embedder.Object).ApproveAsync(ProposalId, "user:approver", CancellationToken.None));

        embedder.Verify(e => e.EmbedAsync(It.IsAny<WorkflowDefinition>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// The gate comes before the S13.294 drop: with history off, where an approval would drop the conversation,
    /// a refused one drops nothing.
    /// </summary>
    [Fact]
    public async Task ApproveAsync_NoPassingRunWithHistoryOff_DropsNoConversation()
    {
        ArrangeRuns();
        var service = new DefinitionLifecycleService(_store.Object, _compiler.Object, NoRegistryContracts.Embedder, null, new ChatDesignerHistoryOptions { HistoryEnabled = false });

        await Assert.ThrowsAsync<PublishEvidenceMissingException>(() => service.ApproveAsync(ProposalId, "user:approver", CancellationToken.None));

        _store.Verify(s => s.DeleteDesignConversationAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>Control for the test above: the same approval with a passing run does drop the conversation.</summary>
    [Fact]
    public async Task ApproveAsync_PassingRunWithHistoryOff_DropsTheConversation()
    {
        ArrangeRuns(PassingTestRun.Of(WorkflowId, Revision, DraftHash));
        var service = new DefinitionLifecycleService(_store.Object, _compiler.Object, NoRegistryContracts.Embedder, null, new ChatDesignerHistoryOptions { HistoryEnabled = false });

        await service.ApproveAsync(ProposalId, "user:approver", CancellationToken.None);

        _store.Verify(s => s.DeleteDesignConversationAsync(WorkflowId, It.IsAny<CancellationToken>()), Times.Once);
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
        var stamped = await StampRunAsync(NoRegistryContracts.Embedder);
        ArrangeRuns(Passed(stamped));

        Assert.Equal(1, (await ApproveAsync()).DefinitionVersion);
    }

    /// <summary>
    /// ADR-PA58 (proposed form): the stamp and the gate both hash the stored draft before contract embedding, so a
    /// run still binds when embedding changes the definition, and approval publishes the embedded form.
    /// </summary>
    [Fact]
    public async Task ApproveAsync_WithContractsPinnedByEmbedding_TheStampAndTheGateBothHashTheDraftBeforeEmbedding()
    {
        var embedder = PinningEmbedder();
        var embeddedHash = _hasher.ComputeDefinitionHash(await embedder.EmbedAsync(_draft.Definition, CancellationToken.None));
        Assert.NotEqual(DraftHash, embeddedHash);

        var stamped = await StampRunAsync(embedder);
        ArrangeRuns(Passed(stamped));
        var published = await Service(embedder: embedder).ApproveAsync(ProposalId, "user:approver", CancellationToken.None);

        Assert.Equal(DraftHash, stamped.DefinitionHash);
        Assert.Equal(1, published.DefinitionVersion);
    }

    /// <summary>A run hashed over the embedded form is not evidence: the gate hashes the draft before embedding.</summary>
    [Fact]
    public async Task ApproveAsync_RunHashedOverTheEmbeddedForm_IsRefused()
    {
        var embedder = PinningEmbedder();
        var embeddedHash = _hasher.ComputeDefinitionHash(await embedder.EmbedAsync(_draft.Definition, CancellationToken.None));
        ArrangeRuns(PassingTestRun.Of(WorkflowId, "rev-elsewhere", embeddedHash));

        await Assert.ThrowsAsync<PublishEvidenceMissingException>(
            () => Service(embedder: embedder).ApproveAsync(ProposalId, "user:approver", CancellationToken.None));
        VerifyNothingValidatedOrWritten();
    }

    /// <summary>A proposal no longer in review is refused as such, before the runs are read.</summary>
    [Fact]
    public async Task ApproveAsync_ProposalNotInReview_IsRefusedBeforeTheRunsAreRead()
    {
        var proposal = await _store.Object.GetProposalAsync(ProposalId, CancellationToken.None);
        _store.Setup(s => s.GetProposalAsync(ProposalId, It.IsAny<CancellationToken>())).ReturnsAsync(proposal! with { State = ProposalState.Approved });

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(ApproveAsync);

        Assert.IsNotType<PublishEvidenceMissingException>(ex);
        _store.Verify(s => s.ListTestRunsAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>A missing validation report is refused as such, before the runs are read.</summary>
    [Fact]
    public async Task ApproveAsync_MissingValidationReport_IsRefusedBeforeTheRunsAreRead()
    {
        _store.Setup(s => s.GetValidationReportAsync(WorkflowId, Revision, It.IsAny<CancellationToken>())).ReturnsAsync((ValidationReportDocument?)null);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(ApproveAsync);

        Assert.IsNotType<PublishEvidenceMissingException>(ex);
        _store.Verify(s => s.ListTestRunsAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    private static IDefinitionContractEmbedder PinningEmbedder()
    {
        IReadOnlyList<Frontier.Platform.Abstractions.ContractSnapshot> pinned = [EngineContracts.GateDecision];
        var embedder = new Mock<IDefinitionContractEmbedder>();
        embedder.Setup(e => e.EmbedAsync(It.IsAny<WorkflowDefinition>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((WorkflowDefinition d, CancellationToken _) => d with { Contracts = pinned });
        return embedder.Object;
    }

    private static TestRunDocument Passed(TestRunDocument stamped) =>
        stamped with { Status = TestRunStatus.Completed, Success = true, CompletedAtUtc = DateTime.UtcNow, DraftRevision = "rev-elsewhere" };

    /// <summary>Starts a sandbox run of the stored draft through <see cref="TestRunService"/> and returns the document it persisted.</summary>
    private async Task<TestRunDocument> StampRunAsync(IDefinitionContractEmbedder embedder)
    {
        TestRunDocument? stamped = null;
        _store.Setup(s => s.PersistTestRunAsync(It.IsAny<TestRunDocument>(), It.IsAny<CancellationToken>()))
            .Callback<TestRunDocument, CancellationToken>((d, _) => stamped = d)
            .ReturnsAsync((TestRunDocument d, CancellationToken _) => d);
        _compiler.Setup(c => c.ValidateStructural(It.IsAny<WorkflowDefinition>())).Returns([]);
        var executor = new Mock<ITestRunExecutor>();
        executor.Setup(e => e.StartAsync(It.IsAny<string>(), It.IsAny<WorkflowDefinition>(), It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync("run-1");
        var sandbox = new TestRunService(_store.Object, _compiler.Object, executor.Object, ZeroCostTelemetry(), Mock.Of<ITestRunArtifactReader>(), embedder);

        await sandbox.StartAsync(WorkflowId, new TestRunRequest { SampleInputs = new { }, GateMode = TestRunGateMode.AutoApprove }, CancellationToken.None);
        return stamped!;
    }

    private static ITestRunTelemetryReader ZeroCostTelemetry()
    {
        var telemetry = new Mock<ITestRunTelemetryReader>();
        telemetry.Setup(t => t.GetCostMetricsAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(new TestRunCostMetrics
        {
            TotalTokens = 0, InputTokens = 0, OutputTokens = 0, CacheReadTokens = 0, CacheWriteTokens = 0, EstimatedCost = 0m, BudgetExceeded = false,
        });
        return telemetry.Object;
    }
}
