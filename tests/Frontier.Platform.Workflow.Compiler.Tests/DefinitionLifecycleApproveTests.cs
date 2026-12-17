using Frontier.Platform.Workflow.Model;
using Frontier.Platform.Workflow.Compiler.Storage;
using Moq;
using Xunit;

namespace Frontier.Platform.Workflow.Compiler.Tests;

/// <summary>
/// S9.24: <see cref="DefinitionLifecycleService.ApproveAsync"/> happy path and guards —
/// the publish moment itself (doc 13 §3) had no coverage beyond the distinct-approver check.
/// </summary>
public sealed class DefinitionLifecycleApproveTests
{
    private const string WorkflowId = "wf-test";
    private const string ProposalId = "prop-1";
    private const string Revision = "rev-1";

    private readonly Mock<IDefinitionStore> _store = new();
    private readonly Mock<IDefinitionCompiler> _compiler = new();
    private readonly DefinitionLifecycleService _service;

    public DefinitionLifecycleApproveTests() =>
        _service = new DefinitionLifecycleService(_store.Object, _compiler.Object, NoRegistryContracts.Embedder);

    private static PublishProposalDocument Proposal(ProposalState? state = null) => new()
    {
        Id = ProposalId,
        WorkflowId = WorkflowId,
        DraftRevision = Revision,
        ProposerId = "user:proposer",
        ProposedAtUtc = DateTime.UtcNow,
        ValidationReportRef = new ValidationReportRef { DocumentId = "report-1" },
        State = state ?? ProposalState.InReview,
    };

    private static DefinitionDraftDocument Draft(string revision = Revision) => new()
    {
        Id = $"{WorkflowId}:draft",
        WorkflowId = WorkflowId,
        State = "draft",
        BaseVersion = 1,
        DraftRevision = revision,
        Definition = WorkflowDefinitionFixture.MinimalDefinition(),
        LastEditedBy = "user:proposer",
        LastEditedUtc = DateTime.UtcNow,
    };

    private static ValidationReportDocument Report() => new()
    {
        Id = "report-1",
        WorkflowId = WorkflowId,
        DraftRevision = Revision,
        ValidatedAtUtc = DateTime.UtcNow,
        Outcome = ValidationOutcome.Pass,
        Findings = [],
        ResourceVersions = new Dictionary<string, string>(),
    };

    private void ArrangeHappyPath(int? currentVersion = 1, IReadOnlyList<DefinitionVersionDocument>? existingVersions = null)
    {
        _store.Setup(s => s.GetProposalAsync(ProposalId, It.IsAny<CancellationToken>())).ReturnsAsync(Proposal());
        _store.Setup(s => s.GetDraftAsync(WorkflowId, It.IsAny<CancellationToken>())).ReturnsAsync(Draft());
        _store.Setup(s => s.GetValidationReportAsync(WorkflowId, Revision, It.IsAny<CancellationToken>())).ReturnsAsync(Report());
        _store.Setup(s => s.ListTestRunsAsync(WorkflowId, It.IsAny<CancellationToken>())).ReturnsAsync([PassingTestRun.Of(WorkflowId, Revision)]);
        _store.Setup(s => s.ApproveAndPublishAsync(It.IsAny<PublishProposalDocument>(), It.IsAny<DefinitionVersionDocument>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        ArrangeRevalidation(ValidationOutcome.Pass);
        _store.Setup(s => s.GetCurrentVersionPointerAsync(WorkflowId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(currentVersion is null ? null : new CurrentVersionPointerDocument
            {
                Id = $"{WorkflowId}:current",
                WorkflowId = WorkflowId,
                CurrentVersion = currentVersion.Value,
            });
        // Under normal operation the highest existing version equals the pointer; mirror that
        // unless a test overrides it to exercise the pointer-lags-max drift case.
        _store.Setup(s => s.GetAllVersionsAsync(WorkflowId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(existingVersions ?? VersionsUpTo(currentVersion ?? 0));
        _compiler.Setup(c => c.ComputeDefinitionHash(It.IsAny<WorkflowDefinition>())).Returns("sha256:new");
        ArrangeTurns();
    }

    /// <summary>S13.383: the draft's design turns, by turn number, as the store lists them.</summary>
    private void ArrangeTurns(params int[] turnNumbers) =>
        _store.Setup(s => s.GetAllDesignTurnsAsync(WorkflowId, It.IsAny<CancellationToken>()))
            .ReturnsAsync([.. turnNumbers.Select(Turn)]);

    private static DesignTurnDocument Turn(int number) => new()
    {
        Id = $"{WorkflowId}:turn:{number}",
        WorkflowId = WorkflowId,
        DraftId = $"{WorkflowId}:draft",
        TurnNumber = number,
        DesignerId = "user:designer",
        CreatedAtUtc = DateTime.UtcNow,
        DesignerMessage = "add a step",
        DraftRevisionAtTurn = Revision,
    };

    private void ArrangeRevalidation(ValidationOutcome outcome, params ValidationFinding[] findings) =>
        _compiler.Setup(c => c.ValidateAsync(It.IsAny<WorkflowDefinition>(), Revision, It.IsAny<string?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ValidationReport(WorkflowId, Revision, DateTime.UtcNow, outcome, findings, new Dictionary<string, string>()));

    /// <summary>Verifies the one approve-and-publish write named the proposal and a version matching <paramref name="version"/>.</summary>
    private void VerifyPublished(System.Linq.Expressions.Expression<Func<DefinitionVersionDocument, bool>> version, Times? times = null) =>
        _store.Verify(s => s.ApproveAndPublishAsync(
            It.Is<PublishProposalDocument>(p => p.Id == ProposalId),
            It.Is(version),
            It.IsAny<CancellationToken>()), times ?? Times.Once());

    private static IReadOnlyList<DefinitionVersionDocument> VersionsUpTo(int highest) =>
        [.. Enumerable.Range(1, highest).Select(VersionDoc)];

    private static DefinitionVersionDocument VersionDoc(int version) => new()
    {
        Id = $"{WorkflowId}:v{version}",
        WorkflowId = WorkflowId,
        State = "published",
        DefinitionVersion = version,
        DefinitionHash = $"sha256:v{version}",
        Definition = WorkflowDefinitionFixture.MinimalDefinition(),
        ProposedBy = "user:proposer",
        ApprovedBy = "user:approver",
        ProposedUtc = DateTime.UtcNow,
        ApprovedUtc = DateTime.UtcNow,
        ValidationReportRef = "report-1",
    };

    [Fact]
    public async Task ApproveAsync_InReviewProposal_PublishesNextVersionAndMovesPointer()
    {
        ArrangeHappyPath(currentVersion: 1);

        var published = await _service.ApproveAsync(ProposalId, "user:approver", CancellationToken.None);

        Assert.Equal(2, published.DefinitionVersion);
        Assert.Equal("sha256:new", published.DefinitionHash);
        Assert.Equal("user:proposer", published.ProposedBy);
        Assert.Equal("user:approver", published.ApprovedBy);
        VerifyPublished(d => d.DefinitionVersion == 2 && d.State == "published" && d.ApprovedBy == "user:approver");
    }

    /// <summary>
    /// S13.138: the published definition names its own hash. A run carries this definition inline,
    /// and the audit reads its hash from it, so before the fix every UI-published run's audit
    /// record had an empty definition hash.
    /// </summary>
    [Fact]
    public async Task ApproveAsync_StampsTheHashOntoThePublishedDefinition()
    {
        ArrangeHappyPath(currentVersion: 1);

        await _service.ApproveAsync(ProposalId, "user:approver", CancellationToken.None);

        VerifyPublished(d => d.Definition.DefinitionHash == "sha256:new" && d.DefinitionHash == "sha256:new");
    }

    /// <summary>
    /// S13.273: a new draft carries <c>definition_version</c> 0 and a draft from a version carries that
    /// version's number, so publish stamps the version it allocates on the definition a run carries
    /// inline (ADR-2), not only on the envelope, and runs record the version they ran.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task ApproveAsync_StampsTheEnvelopesVersionOnThePublishedDefinition(int draftVersion)
    {
        ArrangeHappyPath(currentVersion: 1);
        ArrangeDraftAt(draftVersion);

        var published = await _service.ApproveAsync(ProposalId, "user:approver", CancellationToken.None);

        Assert.Equal(2, published.DefinitionVersion);
        VerifyPublished(d => d.DefinitionVersion == 2 && d.Definition.DefinitionVersion == 2);
    }

    /// <summary>
    /// S13.273: the published hash is taken over the definition already carrying its version, once. The
    /// other hash is S13.316's evidence check, over the draft as it stands.
    /// </summary>
    [Fact]
    public async Task ApproveAsync_HashesTheDefinitionAfterStampingItsVersion()
    {
        ArrangeHappyPath(currentVersion: 1);
        ArrangeDraftAt(0);

        await _service.ApproveAsync(ProposalId, "user:approver", CancellationToken.None);

        _compiler.Verify(c => c.ComputeDefinitionHash(It.IsAny<WorkflowDefinition>()), Times.Exactly(2));
        _compiler.Verify(c => c.ComputeDefinitionHash(It.Is<WorkflowDefinition>(d => d.DefinitionVersion == 2)), Times.Once);
        _compiler.Verify(c => c.ComputeDefinitionHash(It.Is<WorkflowDefinition>(d => d.DefinitionVersion == 0)), Times.Once);
    }

    /// <summary>
    /// S13.273, with the real hash: the stored definition hashes back to the envelope's hash, so the
    /// hash covers the stamped <c>definition_version</c> and differs from the unstamped draft's.
    /// </summary>
    [Fact]
    public async Task ApproveAsync_TheStoredDefinitionHashesBackToTheEnvelopesHash()
    {
        var validator = new DefinitionValidator([]);
        ArrangeHappyPath(currentVersion: 1);
        ArrangeDraftAt(0);
        _compiler.Setup(c => c.ComputeDefinitionHash(It.IsAny<WorkflowDefinition>()))
            .Returns((WorkflowDefinition d) => validator.ComputeDefinitionHash(d));
        DefinitionVersionDocument? stored = null;
        _store.Setup(s => s.ApproveAndPublishAsync(It.IsAny<PublishProposalDocument>(), It.IsAny<DefinitionVersionDocument>(), It.IsAny<CancellationToken>()))
            .Callback((PublishProposalDocument _, DefinitionVersionDocument v, CancellationToken _) => stored = v)
            .ReturnsAsync(true);

        await _service.ApproveAsync(ProposalId, "user:approver", CancellationToken.None);

        Assert.Equal(stored!.DefinitionHash, validator.ComputeDefinitionHash(stored.Definition));
        Assert.Equal(stored.DefinitionHash, stored.Definition.DefinitionHash);
        Assert.NotEqual(stored.DefinitionHash, validator.ComputeDefinitionHash(stored.Definition with { DefinitionVersion = 0 }));
    }

    /// <summary>Replaces the draft with one whose definition carries <paramref name="version"/>.</summary>
    private void ArrangeDraftAt(int version) =>
        _store.Setup(s => s.GetDraftAsync(WorkflowId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Draft() with { Definition = WorkflowDefinitionFixture.MinimalDefinition() with { DefinitionVersion = version } });

    /// <summary>ADR-E27 D15: publish embeds the contracts first, and hashes and stores the definition that carries them.</summary>
    [Fact]
    public async Task ApproveAsync_HashesAndStoresTheDefinitionWithItsContractsEmbedded()
    {
        ArrangeHappyPath(currentVersion: 1);
        var embedder = new Mock<IDefinitionContractEmbedder>();
        IReadOnlyList<Frontier.Platform.Abstractions.ContractSnapshot> pinned = [Frontier.Platform.Workflow.Model.EngineContracts.GateDecision];
        embedder.Setup(e => e.EmbedAsync(It.IsAny<WorkflowDefinition>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((WorkflowDefinition d, CancellationToken _) => d with { Contracts = pinned });
        var service = new DefinitionLifecycleService(_store.Object, _compiler.Object, embedder.Object);

        await service.ApproveAsync(ProposalId, "user:approver", CancellationToken.None);

        _compiler.Verify(c => c.ComputeDefinitionHash(It.Is<WorkflowDefinition>(d => d.Contracts == pinned)), Times.Once);
        VerifyPublished(d => d.Definition.Contracts == pinned && d.Definition.DefinitionHash == "sha256:new");
    }

    /// <summary>ADR-E27 D15: a contract that cannot be pinned stops the publish before the proposal is approved.</summary>
    [Fact]
    public async Task ApproveAsync_AContractThatCannotBePinned_LeavesTheProposalUnapproved()
    {
        ArrangeHappyPath(currentVersion: 1);
        var embedder = new Mock<IDefinitionContractEmbedder>();
        embedder.Setup(e => e.EmbedAsync(It.IsAny<WorkflowDefinition>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("not registered"));
        var service = new DefinitionLifecycleService(_store.Object, _compiler.Object, embedder.Object);

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ApproveAsync(ProposalId, "user:approver", CancellationToken.None));

        VerifyPublished(_ => true, Times.Never());
    }

    [Fact]
    public void Constructor_RefusesANullEmbedder()
    {
        Assert.Throws<ArgumentNullException>(() => new DefinitionLifecycleService(_store.Object, _compiler.Object, null!));
    }

    [Fact]
    public async Task ApproveAsync_FirstEverPublish_StartsAtVersionOne()
    {
        ArrangeHappyPath(currentVersion: null);

        var published = await _service.ApproveAsync(ProposalId, "user:approver", CancellationToken.None);

        Assert.Equal(1, published.DefinitionVersion);
    }

    [Fact]
    public async Task ApproveAsync_PointerLagsHighestVersion_PublishesAboveTheMaxNotThePointer()
    {
        // Pointer says the active version is 1, but versions 2 and 3 already exist (e.g. a
        // retire rolled the pointer back, or the environment was re-seeded with a stale pointer).
        // Deriving the next number from the pointer alone would mint v2 and collide with the
        // existing v2 on hash mismatch — the QG-8 C5 flake. Must publish v4.
        ArrangeHappyPath(currentVersion: 1, existingVersions: VersionsUpTo(3));

        var published = await _service.ApproveAsync(ProposalId, "user:approver", CancellationToken.None);

        Assert.Equal(4, published.DefinitionVersion);
        VerifyPublished(d => d.DefinitionVersion == 4);
    }

    [Theory]
    [InlineData(null, new int[0], 1)]                 // first-ever publish
    [InlineData(2, new[] { 1, 2 }, 3)]               // normal: pointer == max
    [InlineData(1, new[] { 1, 2, 3 }, 4)]            // pointer lags max → publish above max
    [InlineData(5, new[] { 1, 2 }, 6)]               // pointer ahead of visible versions → publish above pointer
    public void NextVersionNumber_TakesOnePastTheGreaterOfPointerAndMax(int? pointerVersion, int[] versions, int expected)
    {
        var pointer = pointerVersion is null ? null : new CurrentVersionPointerDocument
        {
            Id = $"{WorkflowId}:current",
            WorkflowId = WorkflowId,
            CurrentVersion = pointerVersion.Value,
        };
        IReadOnlyList<DefinitionVersionDocument> existing = [.. versions.Select(VersionDoc)];

        Assert.Equal(expected, DefinitionLifecycleService.NextVersionNumber(pointer, existing));
    }

    [Fact]
    public async Task ApproveAsync_UnknownProposal_Throws()
    {
        _store.Setup(s => s.GetProposalAsync(ProposalId, It.IsAny<CancellationToken>())).ReturnsAsync((PublishProposalDocument?)null);

        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.ApproveAsync(ProposalId, "user:approver", CancellationToken.None));
    }

    [Theory]
    [InlineData("approved")]
    [InlineData("rejected")]
    [InlineData("withdrawn")]
    public async Task ApproveAsync_TerminalState_ThrowsPerStateMachine(string state)
    {
        _store.Setup(s => s.GetProposalAsync(ProposalId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Proposal(ProposalState.FromName(state)));

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => _service.ApproveAsync(ProposalId, "user:approver", CancellationToken.None));

        Assert.Contains("not in review", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ApproveAsync_DraftEditedSinceProposal_ThrowsWithdrawnGuidance()
    {
        _store.Setup(s => s.GetProposalAsync(ProposalId, It.IsAny<CancellationToken>())).ReturnsAsync(Proposal());
        _store.Setup(s => s.GetDraftAsync(WorkflowId, It.IsAny<CancellationToken>())).ReturnsAsync(Draft(revision: "rev-2"));

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => _service.ApproveAsync(ProposalId, "user:approver", CancellationToken.None));

        Assert.Contains("re-propose", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ApproveAsync_MissingDraft_Throws()
    {
        _store.Setup(s => s.GetProposalAsync(ProposalId, It.IsAny<CancellationToken>())).ReturnsAsync(Proposal());
        _store.Setup(s => s.GetDraftAsync(WorkflowId, It.IsAny<CancellationToken>())).ReturnsAsync((DefinitionDraftDocument?)null);

        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.ApproveAsync(ProposalId, "user:approver", CancellationToken.None));
    }

    [Fact]
    public async Task ApproveAsync_MissingValidationReport_Throws()
    {
        _store.Setup(s => s.GetProposalAsync(ProposalId, It.IsAny<CancellationToken>())).ReturnsAsync(Proposal());
        _store.Setup(s => s.GetDraftAsync(WorkflowId, It.IsAny<CancellationToken>())).ReturnsAsync(Draft());
        _store.Setup(s => s.GetValidationReportAsync(WorkflowId, Revision, It.IsAny<CancellationToken>())).ReturnsAsync((ValidationReportDocument?)null);

        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.ApproveAsync(ProposalId, "user:approver", CancellationToken.None));
    }

    [Fact]
    public async Task ApproveAsync_ConcurrentDecision_Throws()
    {
        _store.Setup(s => s.GetProposalAsync(ProposalId, It.IsAny<CancellationToken>())).ReturnsAsync(Proposal());
        _store.Setup(s => s.GetDraftAsync(WorkflowId, It.IsAny<CancellationToken>())).ReturnsAsync(Draft());
        _store.Setup(s => s.GetValidationReportAsync(WorkflowId, Revision, It.IsAny<CancellationToken>())).ReturnsAsync(Report());
        _store.Setup(s => s.ListTestRunsAsync(WorkflowId, It.IsAny<CancellationToken>())).ReturnsAsync([PassingTestRun.Of(WorkflowId, Revision)]);
        ArrangeRevalidation(ValidationOutcome.Pass);
        _store.Setup(s => s.GetAllVersionsAsync(WorkflowId, It.IsAny<CancellationToken>())).ReturnsAsync([]);
        ArrangeTurns();
        _store.Setup(s => s.ApproveAndPublishAsync(It.IsAny<PublishProposalDocument>(), It.IsAny<DefinitionVersionDocument>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => _service.ApproveAsync(ProposalId, "user:approver", CancellationToken.None));

        Assert.Contains("concurrently", ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, "user:approver")]
    [InlineData("prop-1", null)]
    public async Task ApproveAsync_MissingArguments_Throw(string? proposalId, string? approverId)
    {
        await Assert.ThrowsAsync<ArgumentException>(() => _service.ApproveAsync(proposalId!, approverId!, CancellationToken.None));
    }

    /// <summary>
    /// S13.223 (GOV-14): publishing v3 supersedes the versions it replaces, after the pointer moves,
    /// and leaves the draft open for the next edit.
    /// </summary>
    [Fact]
    public async Task ApproveAsync_SupersedesThePredecessors_AfterMovingThePointer_AndKeepsTheDraft()
    {
        ArrangeHappyPath(currentVersion: 2);
        var calls = new List<string>();
        _store.Setup(s => s.ApproveAndPublishAsync(It.IsAny<PublishProposalDocument>(), It.Is<DefinitionVersionDocument>(d => d.DefinitionVersion == 3), It.IsAny<CancellationToken>()))
            .Callback(() => calls.Add("publish")).ReturnsAsync(true);
        _store.Setup(s => s.SupersedeVersionAsync(WorkflowId, It.IsAny<int>(), 3, It.IsAny<CancellationToken>()))
            .Callback((string _, int v, int _, CancellationToken _) => calls.Add($"supersede v{v}")).ReturnsAsync(true);

        await _service.ApproveAsync(ProposalId, "user:approver", CancellationToken.None);

        Assert.Equal(["publish", "supersede v1", "supersede v2"], calls);
        _store.Verify(s => s.DeleteDraftAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>A version that changed state concurrently (the store answers false) does not fail the publish.</summary>
    [Fact]
    public async Task ApproveAsync_APredecessorThatCannotBeSuperseded_StillPublishes()
    {
        ArrangeHappyPath(currentVersion: 1);
        _store.Setup(s => s.SupersedeVersionAsync(WorkflowId, 1, 2, It.IsAny<CancellationToken>())).ReturnsAsync(false);

        var published = await _service.ApproveAsync(ProposalId, "user:approver", CancellationToken.None);

        Assert.Equal(2, published.DefinitionVersion);
        _store.Verify(s => s.SupersedeVersionAsync(WorkflowId, 1, 2, It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>
    /// S13.350a: a store failure while superseding surfaces only after the new version is stored and
    /// current, as <see cref="PublishedButNotSupersededException"/> carrying the published version and the
    /// store's failure, and never as an <see cref="InvalidOperationException"/> ("nothing was written").
    /// </summary>
    [Fact]
    public async Task ApproveAsync_SupersedeFails_ThrowsPublishedButNotSuperseded_WithThePublishedVersionAndTheStoreFailure()
    {
        ArrangeHappyPath(currentVersion: 1);
        var storeFailure = new InvalidOperationException("store down");
        _store.Setup(s => s.SupersedeVersionAsync(WorkflowId, 1, 2, It.IsAny<CancellationToken>())).ThrowsAsync(storeFailure);

        var ex = await Assert.ThrowsAsync<PublishedButNotSupersededException>(
            () => _service.ApproveAsync(ProposalId, "user:approver", CancellationToken.None));

        Assert.IsNotAssignableFrom<InvalidOperationException>(ex);
        Assert.Same(storeFailure, ex.InnerException);
        Assert.Equal((WorkflowId, 2, "user:approver"), (ex.Published!.WorkflowId, ex.Published.DefinitionVersion, ex.Published.ApprovedBy));
        Assert.Equal([1], ex.UnsupersededVersions);
        VerifyPublished(d => d.DefinitionVersion == 2);
    }

    /// <summary>S13.294: the service the deployment builds with design conversations not kept across a publish.</summary>
    private DefinitionLifecycleService HistoryOffService() =>
        new(_store.Object, _compiler.Object, NoRegistryContracts.Embedder, null, new ChatDesignerHistoryOptions { HistoryEnabled = false });

    /// <summary>S13.294: with history kept (the default), approving never touches the conversation.</summary>
    [Fact]
    public async Task ApproveAsync_HistoryEnabled_NeverDropsTheConversation()
    {
        ArrangeHappyPath(currentVersion: 1);

        await _service.ApproveAsync(ProposalId, "user:approver", CancellationToken.None);

        _store.Verify(s => s.DeleteDesignConversationAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>S13.294 (doc 14 §2): with history off, the conversation is dropped, and only then is the version written.</summary>
    [Fact]
    public async Task ApproveAsync_HistoryDisabled_DropsTheConversationBeforeThePublishWrite()
    {
        ArrangeHappyPath(currentVersion: 1);
        var order = new List<string>();
        _store.Setup(s => s.DeleteDesignConversationAsync(WorkflowId, It.IsAny<CancellationToken>()))
            .Callback(() => order.Add("drop")).Returns(Task.CompletedTask);
        _store.Setup(s => s.ApproveAndPublishAsync(It.IsAny<PublishProposalDocument>(), It.IsAny<DefinitionVersionDocument>(), It.IsAny<CancellationToken>()))
            .Callback(() => order.Add("publish")).ReturnsAsync(true);

        var published = await HistoryOffService().ApproveAsync(ProposalId, "user:approver", CancellationToken.None);

        Assert.Equal(["drop", "publish"], order);
        Assert.Equal(2, published.DefinitionVersion);
    }

    /// <summary>S13.294: a drop that fails publishes nothing, so a re-run can approve the proposal still in review.</summary>
    [Fact]
    public async Task ApproveAsync_HistoryDisabled_DropFails_PublishesNothing()
    {
        ArrangeHappyPath(currentVersion: 1);
        var failure = new TimeoutException("store slow");
        _store.Setup(s => s.DeleteDesignConversationAsync(WorkflowId, It.IsAny<CancellationToken>())).ThrowsAsync(failure);

        var ex = await Assert.ThrowsAsync<TimeoutException>(() => HistoryOffService().ApproveAsync(ProposalId, "user:approver", CancellationToken.None));

        Assert.Same(failure, ex);
        _store.Verify(s => s.ApproveAndPublishAsync(It.IsAny<PublishProposalDocument>(), It.IsAny<DefinitionVersionDocument>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// S13.294, the accepted loss: when the publish write then loses its race, the proposal stays in review and
    /// its conversation is already gone.
    /// </summary>
    [Fact]
    public async Task ApproveAsync_HistoryDisabled_PublishLosesItsRace_TheConversationIsAlreadyDropped()
    {
        ArrangeHappyPath(currentVersion: 1);
        _store.Setup(s => s.ApproveAndPublishAsync(It.IsAny<PublishProposalDocument>(), It.IsAny<DefinitionVersionDocument>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        await Assert.ThrowsAsync<InvalidOperationException>(() => HistoryOffService().ApproveAsync(ProposalId, "user:approver", CancellationToken.None));

        _store.Verify(s => s.DeleteDesignConversationAsync(WorkflowId, It.IsAny<CancellationToken>()), Times.Once);
    }

    /// <summary>S13.294: a contract that cannot be pinned refuses the approval before the drop, so nothing is dropped.</summary>
    [Fact]
    public async Task ApproveAsync_HistoryDisabled_ContractPinningFails_DropsNothing()
    {
        ArrangeHappyPath(currentVersion: 1);
        var embedder = new Mock<IDefinitionContractEmbedder>();
        embedder.Setup(e => e.EmbedAsync(It.IsAny<WorkflowDefinition>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("contract acme/x/1.0 is not registered"));
        var service = new DefinitionLifecycleService(_store.Object, _compiler.Object, embedder.Object, null, new ChatDesignerHistoryOptions { HistoryEnabled = false });

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ApproveAsync(ProposalId, "user:approver", CancellationToken.None));

        _store.Verify(s => s.DeleteDesignConversationAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>S13.294: a refusal before the publish point (a stale revision) drops nothing.</summary>
    [Fact]
    public async Task ApproveAsync_HistoryDisabled_RevalidationRefuses_DropsNothing()
    {
        ArrangeHappyPath(currentVersion: 1);
        ArrangeRevalidation(ValidationOutcome.Fail, new ValidationFinding("graph.single-entry-reachable", ValidationSeverity.Error, "no entry"));

        await Assert.ThrowsAsync<PublishRevalidationException>(() => HistoryOffService().ApproveAsync(ProposalId, "user:approver", CancellationToken.None));

        _store.Verify(s => s.DeleteDesignConversationAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// S13.383 (ADR-PA59): another publish of v2, referencing turns 2 and 3, lands between this approval's two reads.
    /// Each read sees the store as it is at that moment. The pointer is read first, so the version list already holds
    /// v2: the approval numbers v3 and archives only turn 4, never v2's turns again.
    /// </summary>
    [Fact]
    public async Task ApproveAsync_PublishLandingBetweenTheReads_IsNumberedPast_AndItsTurnsAreNotArchivedAgain()
    {
        ArrangeHappyPath(currentVersion: 1, existingVersions: [VersionDoc(1) with { DesignTurnIds = [TurnId(0), TurnId(1)] }]);
        ArrangeTurns(0, 1, 2, 3, 4);
        var landed = false;
        _store.Setup(s => s.GetCurrentVersionPointerAsync(WorkflowId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => Pointer(landed ? 2 : 1))
            .Callback(() => landed = true);
        _store.Setup(s => s.GetAllVersionsAsync(WorkflowId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => landed
                ? [VersionDoc(1) with { DesignTurnIds = [TurnId(0), TurnId(1)] }, VersionDoc(2) with { DesignTurnIds = [TurnId(2), TurnId(3)] }]
                : [VersionDoc(1) with { DesignTurnIds = [TurnId(0), TurnId(1)] }])
            .Callback(() => landed = true);

        var published = await _service.ApproveAsync(ProposalId, "user:approver", CancellationToken.None);

        Assert.Equal(3, published.DefinitionVersion);
        VerifyStamped(3, Times.Once(), 4);
    }

    private static CurrentVersionPointerDocument Pointer(int version) =>
        new() { Id = $"{WorkflowId}:current", WorkflowId = WorkflowId, CurrentVersion = version };

    private static string TurnId(int number) => $"{WorkflowId}:turn:{number}";

    private void VerifyStamped(int version, Times times, params int[] turnNumbers) =>
        _store.Verify(s => s.StampDesignTurnsAsync(
            WorkflowId,
            It.Is<IReadOnlyList<string>>(ids => ids.SequenceEqual(turnNumbers.Select(TurnId))),
            version,
            It.IsAny<CancellationToken>()), times);

    /// <summary>
    /// S13.383 (doc 14 §9): with history kept, every turn no earlier version references is stamped with the new
    /// version before the publish write, and the version references exactly those turns, in turn order.
    /// </summary>
    [Fact]
    public async Task ApproveAsync_HistoryEnabled_StampsTheUnarchivedTurnsBeforeThePublishWrite_AndTheVersionReferencesThem()
    {
        ArrangeHappyPath(currentVersion: 1, existingVersions: [VersionDoc(1) with { DesignTurnIds = [TurnId(0), TurnId(1)] }]);
        ArrangeTurns(0, 1, 3, 2);
        var order = new List<string>();
        _store.Setup(s => s.StampDesignTurnsAsync(WorkflowId, It.IsAny<IReadOnlyList<string>>(), 2, It.IsAny<CancellationToken>()))
            .Callback(() => order.Add("stamp")).Returns(Task.CompletedTask);
        _store.Setup(s => s.ApproveAndPublishAsync(It.IsAny<PublishProposalDocument>(), It.IsAny<DefinitionVersionDocument>(), It.IsAny<CancellationToken>()))
            .Callback(() => order.Add("publish")).ReturnsAsync(true);

        await _service.ApproveAsync(ProposalId, "user:approver", CancellationToken.None);

        Assert.Equal(["stamp", "publish"], order);
        VerifyStamped(2, Times.Once(), 2, 3);
        VerifyPublished(d => d.DesignTurnIds!.SequenceEqual(new[] { TurnId(2), TurnId(3) }));
    }

    /// <summary>S13.383: a publish with no turn left to archive stamps nothing and references none (the key is omitted).</summary>
    [Fact]
    public async Task ApproveAsync_HistoryEnabled_NoUnarchivedTurn_StampsNothing_AndReferencesNone()
    {
        ArrangeHappyPath(currentVersion: 1, existingVersions: [VersionDoc(1) with { DesignTurnIds = [TurnId(0)] }]);
        ArrangeTurns(0);

        await _service.ApproveAsync(ProposalId, "user:approver", CancellationToken.None);

        _store.Verify(s => s.StampDesignTurnsAsync(It.IsAny<string>(), It.IsAny<IReadOnlyList<string>>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
        VerifyPublished(d => d.DesignTurnIds == null);
    }

    /// <summary>S13.383 (ADR-PA59): the turns are read and stamped only after the contracts are pinned, so a contract that cannot be pinned reads and stamps none.</summary>
    [Fact]
    public async Task ApproveAsync_HistoryEnabled_ContractPinningFails_ReadsAndStampsNoTurn()
    {
        ArrangeHappyPath(currentVersion: 1);
        ArrangeTurns(0, 1);
        var embedder = new Mock<IDefinitionContractEmbedder>();
        embedder.Setup(e => e.EmbedAsync(It.IsAny<WorkflowDefinition>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("contract acme/x/1.0 is not registered"));
        var service = new DefinitionLifecycleService(_store.Object, _compiler.Object, embedder.Object, null, new ChatDesignerHistoryOptions { HistoryEnabled = true });

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.ApproveAsync(ProposalId, "user:approver", CancellationToken.None));

        _store.Verify(s => s.GetAllDesignTurnsAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        _store.Verify(s => s.StampDesignTurnsAsync(It.IsAny<string>(), It.IsAny<IReadOnlyList<string>>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>S13.383: a stamp that fails publishes nothing, so the proposal stays in review for a re-run.</summary>
    [Fact]
    public async Task ApproveAsync_HistoryEnabled_StampFails_PublishesNothing()
    {
        ArrangeHappyPath(currentVersion: 1);
        ArrangeTurns(0, 1);
        var failure = new TimeoutException("store slow");
        _store.Setup(s => s.StampDesignTurnsAsync(WorkflowId, It.IsAny<IReadOnlyList<string>>(), 2, It.IsAny<CancellationToken>())).ThrowsAsync(failure);

        var ex = await Assert.ThrowsAsync<TimeoutException>(() => _service.ApproveAsync(ProposalId, "user:approver", CancellationToken.None));

        Assert.Same(failure, ex);
        _store.Verify(s => s.ApproveAndPublishAsync(It.IsAny<PublishProposalDocument>(), It.IsAny<DefinitionVersionDocument>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// S13.383: turns are selected by the versions' references, not by their stamps, so when the publish write loses
    /// its race the re-run archives the same turns again although they already carry the stamp.
    /// </summary>
    [Fact]
    public async Task ApproveAsync_HistoryEnabled_PublishLosesItsRace_TheRerunArchivesTheSameTurns()
    {
        ArrangeHappyPath(currentVersion: 1);
        _store.Setup(s => s.GetAllDesignTurnsAsync(WorkflowId, It.IsAny<CancellationToken>()))
            .ReturnsAsync([Turn(0) with { PublishedVersion = 2 }, Turn(1) with { PublishedVersion = 2 }]);
        _store.SetupSequence(s => s.ApproveAndPublishAsync(It.IsAny<PublishProposalDocument>(), It.IsAny<DefinitionVersionDocument>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false).ReturnsAsync(true);

        await Assert.ThrowsAsync<InvalidOperationException>(() => _service.ApproveAsync(ProposalId, "user:approver", CancellationToken.None));
        await _service.ApproveAsync(ProposalId, "user:approver", CancellationToken.None);

        VerifyStamped(2, Times.Exactly(2), 0, 1);
        VerifyPublished(d => d.DesignTurnIds!.SequenceEqual(new[] { TurnId(0), TurnId(1) }), Times.Exactly(2));
    }

    /// <summary>S13.383 (doc 14 §9): with history off, turns are never stamped and the version references none.</summary>
    [Fact]
    public async Task ApproveAsync_HistoryDisabled_StampsNothing_AndReferencesNone()
    {
        ArrangeHappyPath(currentVersion: 1);
        ArrangeTurns(0, 1);

        await HistoryOffService().ApproveAsync(ProposalId, "user:approver", CancellationToken.None);

        _store.Verify(s => s.GetAllDesignTurnsAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        _store.Verify(s => s.StampDesignTurnsAsync(It.IsAny<string>(), It.IsAny<IReadOnlyList<string>>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
        VerifyPublished(d => d.DesignTurnIds == null);
    }

    /// <summary>A failure part-way names only the versions not yet superseded: the ones done stay done.</summary>
    [Fact]
    public async Task ApproveAsync_SupersedeFailsPartWay_ReportsOnlyTheVersionsLeft()
    {
        ArrangeHappyPath(currentVersion: 3);
        _store.Setup(s => s.SupersedeVersionAsync(WorkflowId, 1, 4, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _store.Setup(s => s.SupersedeVersionAsync(WorkflowId, 2, 4, It.IsAny<CancellationToken>())).ThrowsAsync(new TimeoutException("slow"));

        var ex = await Assert.ThrowsAsync<PublishedButNotSupersededException>(
            () => _service.ApproveAsync(ProposalId, "user:approver", CancellationToken.None));

        Assert.Equal([2, 3], ex.UnsupersededVersions);
        _store.Verify(s => s.SupersedeVersionAsync(WorkflowId, 3, 4, It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>Cancellation after the publish landed is still reported as a landed publish, never as "did not happen".</summary>
    [Fact]
    public async Task ApproveAsync_CancelledWhileSuperseding_StillReportsThePublish()
    {
        ArrangeHappyPath(currentVersion: 1);
        var cancelled = new OperationCanceledException("request aborted");
        _store.Setup(s => s.SupersedeVersionAsync(WorkflowId, 1, 2, It.IsAny<CancellationToken>())).ThrowsAsync(cancelled);

        var ex = await Assert.ThrowsAsync<PublishedButNotSupersededException>(
            () => _service.ApproveAsync(ProposalId, "user:approver", CancellationToken.None));

        Assert.Same(cancelled, ex.InnerException);
        Assert.Equal(2, ex.Published!.DefinitionVersion);
    }

    /// <summary>Only the supersede is wrapped: a failure of the publish write itself propagates as it is, since nothing landed.</summary>
    [Fact]
    public async Task ApproveAsync_PublishWriteThrows_PropagatesUnwrapped_AndSupersedesNothing()
    {
        ArrangeHappyPath(currentVersion: 1);
        var writeFailure = new OperationCanceledException("cancelled before commit");
        _store.Setup(s => s.ApproveAndPublishAsync(It.IsAny<PublishProposalDocument>(), It.IsAny<DefinitionVersionDocument>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(writeFailure);

        var ex = await Assert.ThrowsAsync<OperationCanceledException>(
            () => _service.ApproveAsync(ProposalId, "user:approver", CancellationToken.None));

        Assert.Same(writeFailure, ex);
        _store.Verify(s => s.SupersedeVersionAsync(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task ApproveAsync_FirstEverPublish_SupersedesNothing()
    {
        ArrangeHappyPath(currentVersion: null);

        await _service.ApproveAsync(ProposalId, "user:approver", CancellationToken.None);

        _store.Verify(s => s.SupersedeVersionAsync(It.IsAny<string>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// Published and retired versions without a successor are targets, oldest first; a superseded
    /// version (with or without a recorded successor), one that already names a successor, and the
    /// successor itself are not.
    /// </summary>
    [Fact]
    public void SupersessionTargets_NamesOlderPublishedAndRetiredVersionsWithoutASuccessor()
    {
        IReadOnlyList<DefinitionVersionDocument> versions =
        [
            VersionDoc(6) with { State = "published" },
            VersionDoc(5) with { State = "published" },
            VersionDoc(4) with { State = "retired" },
            VersionDoc(3) with { State = "retired", SupersededByVersion = 4 },
            VersionDoc(2) with { State = "superseded", SupersededByVersion = 3 },
            VersionDoc(1) with { State = "published" },
            VersionDoc(0) with { State = "superseded" },
        ];

        Assert.Equal([1, 4, 5], DefinitionLifecycleService.SupersessionTargets(versions, successor: 6));
    }
}
