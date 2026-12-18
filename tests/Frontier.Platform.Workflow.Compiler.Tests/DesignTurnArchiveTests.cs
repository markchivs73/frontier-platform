using Frontier.Platform.Workflow.Compiler.Storage;

using Xunit;

namespace Frontier.Platform.Workflow.Compiler.Tests;

/// <summary>S13.383 (doc 14 §9): which design turns a publish archives — those no existing version references.</summary>
public sealed class DesignTurnArchiveTests
{
    private static DesignTurnDocument Turn(int number, int? stamp = null) => DesignTurnFixture.Turn(number) with { PublishedVersion = stamp };

    private static DefinitionVersionDocument Version(int number, params string[]? turnIds) =>
        DesignTurnFixture.Version(number) with { DesignTurnIds = turnIds };

    [Fact]
    public void Unarchived_NoVersionYet_IsEveryTurnInTurnOrder()
    {
        var ids = DesignTurnArchive.Unarchived([Turn(2), Turn(0), Turn(1)], []);

        Assert.Equal([Turn(0).Id, Turn(1).Id, Turn(2).Id], ids);
    }

    [Fact]
    public void Unarchived_LeavesOutTurnsAnEarlierVersionReferences()
    {
        var ids = DesignTurnArchive.Unarchived([Turn(0), Turn(1), Turn(2)], [Version(1, Turn(0).Id), Version(2, Turn(1).Id)]);

        Assert.Equal([Turn(2).Id], ids);
    }

    [Fact]
    public void Unarchived_AVersionWithoutReferences_ClaimsNothing()
    {
        var ids = DesignTurnArchive.Unarchived([Turn(0), Turn(1)], [Version(1, null)]);

        Assert.Equal([Turn(0).Id, Turn(1).Id], ids);
    }

    [Fact]
    public void Unarchived_SelectsByReferenceNotByStamp()
    {
        var ids = DesignTurnArchive.Unarchived([Turn(0, stamp: 2)], [Version(1, null)]);

        Assert.Equal([Turn(0).Id], ids);
    }

    [Fact]
    public void Unarchived_NothingLeft_IsNull()
    {
        Assert.Null(DesignTurnArchive.Unarchived([Turn(0)], [Version(1, Turn(0).Id)]));
        Assert.Null(DesignTurnArchive.Unarchived([], []));
    }
}
