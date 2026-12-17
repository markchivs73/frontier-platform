using Frontier.Platform.Workflow.Compiler.Storage;
using Microsoft.Azure.Cosmos;
using Moq;
using Xunit;

namespace Frontier.Platform.Workflow.Compiler.Tests;

/// <summary>
/// S13.224 (review-01 GOV-11): <see cref="CosmosDefinitionStore.PersistDesignTurnAsync"/> writes the
/// turn it is given — validated mentions included — on the turn's workflow partition; S13.383:
/// <see cref="CosmosDefinitionStore.StampDesignTurnsAsync"/> patches only the stamp.
/// </summary>
public sealed class CosmosDefinitionStoreDesignTurnTests
{
    [Fact]
    public async Task PersistDesignTurn_UpsertsTheTurnWithItsMentions_OnTheWorkflowPartition()
    {
        var turn = DesignTurnFixture.WithMentions("wf-s13224");
        DesignTurnDocument? written = null;
        PartitionKey? partition = null;
        var response = new Mock<ItemResponse<DesignTurnDocument>>();
        response.SetupGet(r => r.Resource).Returns(() => written!);
        var container = new Mock<Container>(MockBehavior.Strict);
        container.Setup(c => c.UpsertItemAsync(It.IsAny<DesignTurnDocument>(), It.IsAny<PartitionKey?>(), It.IsAny<ItemRequestOptions>(), It.IsAny<CancellationToken>()))
            .Callback((DesignTurnDocument item, PartitionKey? pk, ItemRequestOptions _, CancellationToken _) => (written, partition) = (item, pk))
            .ReturnsAsync(response.Object);

        var persisted = await new CosmosDefinitionStore(container.Object).PersistDesignTurnAsync(turn, CancellationToken.None);

        Assert.Equal(turn.Mentions, written!.Mentions);
        Assert.Equal(turn.Mentions, persisted.Mentions);
        Assert.Equal(new PartitionKey("wf-s13224"), partition);
    }

    /// <summary>S13.383 (doc 14 §9): each turn is patched with the one field, on the workflow partition; a turn deleted since it was read is skipped.</summary>
    [Fact]
    public async Task StampDesignTurns_PatchesOnlyThePublishedVersion_AndSkipsAMissingTurn()
    {
        var patched = new List<(string Id, PartitionKey Partition, PatchOperation Operation)>();
        var container = new Mock<Container>(MockBehavior.Strict);
        container.Setup(c => c.PatchItemAsync<DesignTurnDocument>(It.IsAny<string>(), It.IsAny<PartitionKey>(), It.IsAny<IReadOnlyList<PatchOperation>>(), It.IsAny<PatchItemRequestOptions>(), It.IsAny<CancellationToken>()))
            .Callback((string id, PartitionKey pk, IReadOnlyList<PatchOperation> ops, PatchItemRequestOptions _, CancellationToken _) => patched.Add((id, pk, Assert.Single(ops))))
            .ReturnsAsync(new Mock<ItemResponse<DesignTurnDocument>>().Object);
        container.Setup(c => c.PatchItemAsync<DesignTurnDocument>("wf-x:turn:9", It.IsAny<PartitionKey>(), It.IsAny<IReadOnlyList<PatchOperation>>(), It.IsAny<PatchItemRequestOptions>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new CosmosException("gone", System.Net.HttpStatusCode.NotFound, 0, "a", 1));

        await new CosmosDefinitionStore(container.Object).StampDesignTurnsAsync("wf-x", ["wf-x:turn:1", "wf-x:turn:9", "wf-x:turn:2"], 4, CancellationToken.None);

        Assert.Equal(["wf-x:turn:1", "wf-x:turn:2"], patched.Select(p => p.Id));
        Assert.All(patched, p => Assert.Equal(new PartitionKey("wf-x"), p.Partition));
        Assert.All(patched, p => Assert.Equal(("/publishedVersion", PatchOperationType.Set, 4), (p.Operation.Path, p.Operation.OperationType, ((PatchOperation<int>)p.Operation).Value)));
    }
}
