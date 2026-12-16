namespace Frontier.Platform.Serialization.Tests;

/// <summary>S13.386 tests for <see cref="CosmosReadRefusal"/> (consumer S13.295's mapping, shared; doc 15 §7, §12).</summary>
public sealed class CosmosReadRefusalTests
{
    [Fact]
    public void Fail_RbacMetadataSubstatus_NamesRoleDatabaseAndContainer()
    {
        var result = CosmosReadRefusal.Fail("approvals", "frontier", 5301, null);

        Assert.Equal(
            "Cosmos container 'approvals' refused the read (403, substatus 5301: RBAC permission missing): this identity needs Cosmos DB Built-in Data Contributor on database 'frontier' (doc 15 §7, §12).",
            result.FailureReason);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(5307)]
    [InlineData(5400)]
    public void Fail_OtherSubstatus_HedgesAndReportsTheSubstatus(int subStatusCode)
    {
        var result = CosmosReadRefusal.Fail("approvals", "frontier", subStatusCode, null);

        Assert.Equal(
            $"Cosmos container 'approvals' refused the read (403, substatus {subStatusCode}); if this is an RBAC refusal, this identity needs Cosmos DB Built-in Data Contributor on database 'frontier' (doc 15 §7, §12).",
            result.FailureReason);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(5301)]
    public void Fail_Always_Fails(int subStatusCode)
    {
        Assert.False(CosmosReadRefusal.Fail("approvals", "frontier", subStatusCode, null).Passed);
    }

    [Theory]
    [InlineData(5301)]
    [InlineData(5400)]
    public void Fail_WithActivityId_EndsTheMessageWithIt(int subStatusCode)
    {
        var withoutId = CosmosReadRefusal.Fail("approvals", "frontier", subStatusCode, null).FailureReason;

        var result = CosmosReadRefusal.Fail("approvals", "frontier", subStatusCode, "0f8fad5b-d9cb-469f-a165-70867728950e");

        Assert.Equal($"{withoutId} Cosmos activity id: 0f8fad5b-d9cb-469f-a165-70867728950e.", result.FailureReason);
    }

    [Theory]
    [InlineData(5301, "")]
    [InlineData(5301, "  ")]
    [InlineData(5400, "")]
    [InlineData(5400, "  ")]
    public void Fail_BlankActivityId_LeavesTheMessageExactlyAsItWas(int subStatusCode, string activityId)
    {
        var withoutId = CosmosReadRefusal.Fail("approvals", "frontier", subStatusCode, null).FailureReason;

        var result = CosmosReadRefusal.Fail("approvals", "frontier", subStatusCode, activityId);

        Assert.Equal(withoutId, result.FailureReason);
    }
}
