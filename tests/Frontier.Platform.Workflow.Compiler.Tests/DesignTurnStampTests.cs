using System.Text.Json;

using Frontier.Platform.Serialization;
using Frontier.Platform.Workflow.Compiler.Storage;

using Xunit;

namespace Frontier.Platform.Workflow.Compiler.Tests;

/// <summary>
/// S13.383 (doc 14 §9): <see cref="IDefinitionStore.StampDesignTurnsAsync"/>'s default implementation, reached by a
/// store that does not override it, and the stored shape of the stamp and the version's reference.
/// </summary>
public sealed class DesignTurnStampTests
{
    /// <summary>A store that keeps <see cref="IDefinitionStore.StampDesignTurnsAsync"/>'s default, holding <paramref name="turns"/>.</summary>
    private static InMemoryDefinitionStore StoreWith(params DesignTurnDocument[] turns)
    {
        var store = new InMemoryDefinitionStore();
        foreach (var turn in turns)
            store.PersistDesignTurnAsync(turn, CancellationToken.None).GetAwaiter().GetResult();
        return store;
    }

    [Fact]
    public async Task StampDesignTurnsAsync_Default_StampsTheNamedTurnsOnly_AndKeepsTheirOtherFields()
    {
        var merged = DesignTurnFixture.Turn(1) with { MergeOutcome = "merged" };
        var store = StoreWith(DesignTurnFixture.Turn(0), merged);

        await ((IDefinitionStore)store).StampDesignTurnsAsync("wf-x", [merged.Id], 3, CancellationToken.None);

        Assert.Equal(merged with { PublishedVersion = 3 }, await store.GetDesignTurnAsync(merged.Id, CancellationToken.None));
        Assert.Null((await store.GetDesignTurnAsync(DesignTurnFixture.Turn(0).Id, CancellationToken.None))!.PublishedVersion);
    }

    [Fact]
    public async Task StampDesignTurnsAsync_Default_SkipsATurnThatNoLongerExists_AndRestampsAStampedOne()
    {
        var store = StoreWith(DesignTurnFixture.Turn(1) with { PublishedVersion = 2 });

        await ((IDefinitionStore)store).StampDesignTurnsAsync("wf-x", ["wf-x:turn:9", DesignTurnFixture.Turn(1).Id], 3, CancellationToken.None);

        Assert.Null(await store.GetDesignTurnAsync("wf-x:turn:9", CancellationToken.None));
        Assert.Equal(3, (await store.GetDesignTurnAsync(DesignTurnFixture.Turn(1).Id, CancellationToken.None))!.PublishedVersion);
    }

    /// <summary>A turn id from another workflow's conversation is skipped, as Cosmos's patch on the workflow partition skips it.</summary>
    [Fact]
    public async Task StampDesignTurnsAsync_Default_SkipsATurnOfAnotherWorkflow()
    {
        var foreign = DesignTurnFixture.Turn(1) with { Id = "wf-y:turn:1", WorkflowId = "wf-y" };
        var store = StoreWith(foreign);

        await ((IDefinitionStore)store).StampDesignTurnsAsync("wf-x", [foreign.Id], 3, CancellationToken.None);

        Assert.Null((await store.GetDesignTurnAsync(foreign.Id, CancellationToken.None))!.PublishedVersion);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task StampDesignTurnsAsync_Default_RefusesAMissingWorkflowId(string? workflowId) =>
        await Assert.ThrowsAnyAsync<ArgumentException>(() => ((IDefinitionStore)StoreWith()).StampDesignTurnsAsync(workflowId!, [], 1, CancellationToken.None));

    [Fact]
    public async Task StampDesignTurnsAsync_Default_RefusesNullTurnIds() =>
        await Assert.ThrowsAsync<ArgumentNullException>(() => ((IDefinitionStore)StoreWith()).StampDesignTurnsAsync("wf-x", null!, 1, CancellationToken.None));

    [Fact]
    public void UnstampedTurn_OmitsPublishedVersion_AndAStampedOneWritesIt()
    {
        using var unstamped = JsonDocument.Parse(JsonSerializer.Serialize(DesignTurnFixture.Turn(1), CanonicalProfile.Options));
        using var stamped = JsonDocument.Parse(JsonSerializer.Serialize(DesignTurnFixture.Turn(1) with { PublishedVersion = 4 }, CanonicalProfile.Options));

        Assert.False(unstamped.RootElement.TryGetProperty("publishedVersion", out _));
        Assert.Equal(4, stamped.RootElement.GetProperty("publishedVersion").GetInt32());
        Assert.False(stamped.RootElement.TryGetProperty("ttl", out _));
    }

    [Fact]
    public void Version_OmitsDesignTurnIdsWhenNone_AndRoundTripsThem()
    {
        var referencing = DesignTurnFixture.Version(2) with { DesignTurnIds = ["wf-x:turn:0", "wf-x:turn:1"] };
        using var none = JsonDocument.Parse(JsonSerializer.Serialize(DesignTurnFixture.Version(2), CanonicalProfile.Options));
        var json = JsonSerializer.Serialize(referencing, CanonicalProfile.Options);

        Assert.False(none.RootElement.TryGetProperty("designTurnIds", out _));
        Assert.Equal(referencing.DesignTurnIds, JsonSerializer.Deserialize<DefinitionVersionDocument>(json, CanonicalProfile.Options)!.DesignTurnIds);
    }
}
