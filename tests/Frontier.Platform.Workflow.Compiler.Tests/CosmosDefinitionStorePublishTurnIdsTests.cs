using System.Net;
using Frontier.Platform.Workflow.Compiler.Storage;
using Microsoft.Azure.Cosmos;
using Moq;
using Xunit;

namespace Frontier.Platform.Workflow.Compiler.Tests;

/// <summary>
/// S13.383 (ADR-PA58): the version document <see cref="CosmosDefinitionStore"/> writes keeps the design turns it
/// references, both in the atomic approve-and-publish batch and on the single-document publish.
/// </summary>
public sealed class CosmosDefinitionStorePublishTurnIdsTests
{
    private const string WorkflowId = "wf-s13383";
    private static readonly string[] TurnIds = [$"{WorkflowId}:turn:2", $"{WorkflowId}:turn:3"];

    [Fact]
    public async Task ApproveAndPublish_TheBatchCreatesTheVersionWithItsDesignTurnIds()
    {
        DefinitionVersionDocument? created = null;
        var batch = new Mock<TransactionalBatch>(MockBehavior.Strict);
        batch.Setup(b => b.ReplaceItem(It.IsAny<string>(), It.IsAny<PublishProposalDocument>(), It.IsAny<TransactionalBatchItemRequestOptions>())).Returns(batch.Object);
        batch.Setup(b => b.CreateItem(It.IsAny<DefinitionVersionDocument>(), It.IsAny<TransactionalBatchItemRequestOptions>()))
            .Callback((DefinitionVersionDocument item, TransactionalBatchItemRequestOptions _) => created = item).Returns(batch.Object);
        batch.Setup(b => b.UpsertItem(It.IsAny<CurrentVersionPointerDocument>(), It.IsAny<TransactionalBatchItemRequestOptions>())).Returns(batch.Object);
        batch.Setup(b => b.ExecuteAsync(It.IsAny<CancellationToken>())).ReturnsAsync(BatchResponse(HttpStatusCode.OK));
        var container = new Mock<Container>(MockBehavior.Strict);
        container.Setup(c => c.ReadItemAsync<PublishProposalDocument>(Proposal().Id, new PartitionKey(WorkflowId), It.IsAny<ItemRequestOptions>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(ItemResponse(Proposal()));
        container.Setup(c => c.CreateTransactionalBatch(new PartitionKey(WorkflowId))).Returns(batch.Object);

        var landed = await new CosmosDefinitionStore(container.Object).ApproveAndPublishAsync(Proposal(), Version() with { DesignTurnIds = TurnIds }, CancellationToken.None);

        Assert.True(landed);
        Assert.Equal(TurnIds, created!.DesignTurnIds);
    }

    [Fact]
    public async Task PublishVersion_CreatesTheVersionWithItsDesignTurnIds()
    {
        DefinitionVersionDocument? created = null;
        var container = new Mock<Container>(MockBehavior.Strict);
        container.Setup(c => c.CreateItemAsync(It.IsAny<DefinitionVersionDocument>(), new PartitionKey(WorkflowId), It.IsAny<ItemRequestOptions>(), It.IsAny<CancellationToken>()))
            .Callback((DefinitionVersionDocument item, PartitionKey? _, ItemRequestOptions _, CancellationToken _) => created = item)
            .ReturnsAsync(() => ItemResponse(created!));

        var published = await new CosmosDefinitionStore(container.Object).PublishVersionAsync(Version() with { DesignTurnIds = TurnIds }, CancellationToken.None);

        Assert.Equal(TurnIds, created!.DesignTurnIds);
        Assert.Equal(TurnIds, published.DesignTurnIds);
    }

    private static TransactionalBatchResponse BatchResponse(HttpStatusCode status)
    {
        var response = new Mock<TransactionalBatchResponse>();
        response.SetupGet(r => r.StatusCode).Returns(status);
        return response.Object;
    }

    private static ItemResponse<T> ItemResponse<T>(T resource)
    {
        var response = new Mock<ItemResponse<T>>();
        response.SetupGet(r => r.Resource).Returns(resource);
        response.SetupGet(r => r.ETag).Returns("\"etag-1\"");
        return response.Object;
    }

    private static PublishProposalDocument Proposal() => new()
    {
        Id = $"{WorkflowId}:proposal:1",
        WorkflowId = WorkflowId,
        DraftRevision = "rev-1",
        ProposerId = "user:proposer",
        ProposedAtUtc = new DateTime(2026, 12, 16, 0, 0, 0, DateTimeKind.Utc),
        ValidationReportRef = new ValidationReportRef { DocumentId = $"{WorkflowId}:report:rev-1" },
        State = ProposalState.InReview,
    };

    private static DefinitionVersionDocument Version() => new()
    {
        Id = $"{WorkflowId}:v2",
        WorkflowId = WorkflowId,
        State = "published",
        DefinitionVersion = 2,
        DefinitionHash = "sha256:abc",
        Definition = WorkflowDefinitionFixture.MinimalDefinition(),
        ProposedBy = "user:proposer",
        ApprovedBy = "user:approver",
        ProposedUtc = new DateTime(2026, 12, 16, 0, 0, 0, DateTimeKind.Utc),
        ApprovedUtc = new DateTime(2026, 12, 16, 1, 0, 0, DateTimeKind.Utc),
        ValidationReportRef = "ref",
    };
}
