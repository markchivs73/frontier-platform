using Frontier.Platform.Serialization;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Options;

namespace Frontier.Platform.Audit.Tests.Integration;

/// <summary>S5.2 tests for <see cref="CosmosTopologyCheck"/> (doc 12 §6, doc 05 §9).</summary>
public sealed class CosmosTopologyCheckTests
{
    /// <summary>The well-known Cosmos emulator master key (https://learn.microsoft.com/azure/cosmos-db/emulator), used so client construction doesn't require live credentials.</summary>
    private const string EmulatorKey = "C2y6yDjf5/R+ob0N8A7Cgv30VRDJIWEHLM+4QDU5DE2nQ9nDuVTqobD4b8mGGyPMbIZnqyMsEcaGQy67XIw/Jw==";

    [Fact]
    public void Name_ReturnsCosmosTopologyAudit()
    {
        using var client = new CosmosClient(Frontier.TestSupport.EmulatorCosmos.Endpoint, EmulatorKey);
        var check = new CosmosTopologyCheck(client, Options.Create(new CosmosOptions()));

        Assert.Equal("CosmosTopology:Audit", check.Name);
    }

    [Fact]
    public void Evaluate_AllContainersPresentWithExpectedPartitionKey_ReturnsPass()
    {
        var actual = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["audit-telemetry-staging"] = "/execution_id",
            ["execution-snapshots"] = "/engagement_id",
            ["audit-records"] = "/engagement_id",
            ["governance-audit-records"] = "/scope",
        };

        var result = CosmosTopologyCheck.Evaluate(CosmosTopologyCheck.ExpectedContainers, actual);

        Assert.True(result.Passed);
    }

    [Fact]
    public void Evaluate_MissingContainer_ReturnsFail()
    {
        var actual = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["audit-telemetry-staging"] = null,
            ["execution-snapshots"] = "/engagement_id",
            ["audit-records"] = "/engagement_id",
        };

        var result = CosmosTopologyCheck.Evaluate(CosmosTopologyCheck.ExpectedContainers, actual);

        Assert.False(result.Passed);
        Assert.Contains("not found", result.FailureReason, StringComparison.Ordinal);
    }

    [Fact]
    public void Evaluate_ContainerAbsentFromActual_ReturnsFail()
    {
        var actual = new Dictionary<string, string?>(StringComparer.Ordinal);

        var result = CosmosTopologyCheck.Evaluate(CosmosTopologyCheck.ExpectedContainers, actual);

        Assert.False(result.Passed);
        Assert.Contains("not found", result.FailureReason, StringComparison.Ordinal);
    }

    [Fact]
    public void Evaluate_WrongPartitionKeyPath_ReturnsFail()
    {
        var actual = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["audit-telemetry-staging"] = "/executionId",
        };

        var result = CosmosTopologyCheck.Evaluate(CosmosTopologyCheck.ExpectedContainers, actual);

        Assert.False(result.Passed);
        Assert.Contains("expected '/execution_id'", result.FailureReason, StringComparison.Ordinal);
    }

    [Fact]
    public void ExpectedContainers_MatchesAuditTelemetryStagingContainerName()
    {
        Assert.Equal("/execution_id", CosmosTopologyCheck.ExpectedContainers[CosmosAuditTelemetryStaging.ContainerName]);
    }

    [Fact]
    public void ExpectedContainers_MatchesAuditRecordsContainerName()
    {
        Assert.Equal("/engagement_id", CosmosTopologyCheck.ExpectedContainers[CosmosAuditRecordStore.ContainerName]);
    }

    [Fact]
    public void ExpectedContainers_IncludesGovernanceAuditRecordsPartitionedByScope()
    {
        // ADR-PA30: the governance chain partitions by scope, not engagement.
        Assert.Equal("/scope", CosmosTopologyCheck.ExpectedContainers[CosmosGovernanceAuditStore.ContainerName]);
    }

    [Fact]
    public void Evaluate_GovernanceContainerMissing_ReturnsFail()
    {
        var actual = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["audit-telemetry-staging"] = "/execution_id",
            ["audit-records"] = "/engagement_id",
        };

        var result = CosmosTopologyCheck.Evaluate(CosmosTopologyCheck.ExpectedContainers, actual);

        Assert.False(result.Passed);
        Assert.Contains("governance-audit-records", result.FailureReason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReadOrRefuseAsync_Forbidden_ReturnsTheSharedRefusalWithTheActivityId()
    {
        var (value, refusal) = await CosmosTopologyCheck.ReadOrRefuseAsync(
            () => throw Cosmos(System.Net.HttpStatusCode.Forbidden, 5301), "audit-records", "frontier");

        Assert.Null(value);
        Assert.Equal(CosmosReadRefusal.Fail("audit-records", "frontier", 5301, "activity").FailureReason, refusal!.FailureReason);
        Assert.EndsWith(" Cosmos activity id: activity.", refusal.FailureReason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReadOrRefuseAsync_Forbidden_KeepsTheSdksTextOutOfTheReason()
    {
        var (_, refusal) = await CosmosTopologyCheck.ReadOrRefuseAsync(
            () => throw Cosmos(System.Net.HttpStatusCode.Forbidden, 5301), "audit-records", "frontier");

        Assert.DoesNotContain("principal", refusal!.FailureReason, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("readMetadata", refusal.FailureReason, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Request blocked", refusal.FailureReason, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("00000000-0000-0000-0000-000000000001", refusal.FailureReason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReadOrRefuseAsync_NotFound_ReturnsNoValueAndNoRefusal()
    {
        var (value, refusal) = await CosmosTopologyCheck.ReadOrRefuseAsync(
            () => throw Cosmos(System.Net.HttpStatusCode.NotFound, 0), "audit-records", "frontier");

        Assert.Null(value);
        Assert.Null(refusal);
    }

    [Fact]
    public async Task ReadOrRefuseAsync_Success_ReturnsTheValue()
    {
        var expected = "/engagement_id";

        var (value, refusal) = await CosmosTopologyCheck.ReadOrRefuseAsync(() => Task.FromResult(expected), "audit-records", "frontier");

        Assert.Same(expected, value);
        Assert.Null(refusal);
    }

    [Fact]
    public async Task ReadOrRefuseAsync_OtherCosmosFailure_Propagates()
    {
        await Assert.ThrowsAsync<CosmosException>(() => CosmosTopologyCheck.ReadOrRefuseAsync(
            () => throw Cosmos(System.Net.HttpStatusCode.ServiceUnavailable, 0), "audit-records", "frontier"));
    }

    [Fact]
    public async Task CheckContainersAsync_EveryContainerAsExpected_Passes()
    {
        var result = await CosmosTopologyCheck.CheckContainersAsync(name => Task.FromResult(CosmosTopologyCheck.ExpectedContainers[name]), "frontier");

        Assert.True(result.Passed, result.FailureReason);
    }

    [Fact]
    public async Task CheckContainersAsync_EveryContainerMissing_ReportsTheFirst()
    {
        var first = CosmosTopologyCheck.ExpectedContainers.Keys.First();

        var result = await CosmosTopologyCheck.CheckContainersAsync(_ => throw Cosmos(System.Net.HttpStatusCode.NotFound, 0), "frontier");

        Assert.False(result.Passed);
        Assert.StartsWith($"Cosmos container '{first}' not found", result.FailureReason, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CheckContainersAsync_LastContainerRefused_StopsThereAndNamesIt()
    {
        var last = CosmosTopologyCheck.ExpectedContainers.Keys.Last();
        var reads = new List<string>();

        var result = await CosmosTopologyCheck.CheckContainersAsync(name =>
        {
            reads.Add(name);
            return name == last ? throw Cosmos(System.Net.HttpStatusCode.Forbidden, 5400) : Task.FromResult(CosmosTopologyCheck.ExpectedContainers[name]);
        }, "frontier");

        Assert.Equal(CosmosReadRefusal.Fail(last, "frontier", 5400, "activity").FailureReason, result.FailureReason);
        Assert.Equal(CosmosTopologyCheck.ExpectedContainers.Keys, reads);
    }

    /// <summary>A Cosmos failure with <paramref name="status"/> and <paramref name="subStatusCode"/>, carrying SDK text the reason must not repeat.</summary>
    private static CosmosException Cosmos(System.Net.HttpStatusCode status, int subStatusCode) =>
        new("Request blocked by Auth: principal [00000000-0000-0000-0000-000000000001] does not have required RBAC permissions to perform action [Microsoft.DocumentDB/databaseAccounts/readMetadata].", status, subStatusCode, "activity", 0);
}
