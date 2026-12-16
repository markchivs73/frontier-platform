using System.Diagnostics.CodeAnalysis;
using Frontier.Platform.Serialization;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Options;

namespace Frontier.Platform.Audit;

/// <summary>
/// Boot check (doc 12 §6, doc 05 §9): confirms the <c>audit-telemetry-staging</c> and
/// <c>audit-records</c> containers exist with their expected partition keys — the shapes
/// <see cref="CosmosAuditTelemetryStaging"/> and <see cref="CosmosAuditRecordStore"/> are
/// built against (canonical snake_case wire names, doc 01). The <c>execution-snapshots</c>
/// row moved with the reader''s deletion (S11.6, ADR-PA2): ArtifactState owns that
/// container and its topology check; the audit consolidator reads snapshots through
/// Orchestration''s <c>IExecutionSnapshotReader</c> port, adapted in Host.
/// </summary>
internal sealed class CosmosTopologyCheck(CosmosClient client, IOptions<CosmosOptions> options) : IStartupCheck
{
    /// <summary>The containers this library owns or reads, and the partition key path each must have (doc 05 §6, §9, doc 02 §3).</summary>
    internal static readonly IReadOnlyDictionary<string, string> ExpectedContainers = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [CosmosAuditTelemetryStaging.ContainerName] = "/execution_id",
        [CosmosAuditRecordStore.ContainerName] = "/engagement_id",
        [CosmosGovernanceAuditStore.ContainerName] = CosmosGovernanceAuditStore.PartitionKeyPath,
    };

    /// <inheritdoc />
    public string Name => "CosmosTopology:Audit";

    /// <inheritdoc />
    [ExcludeFromCodeCoverage(Justification = "Cosmos SDK glue (doc 05 §9): binds the database and hands CheckContainersAsync the one SDK call, ReadContainerAsync's partition key path. All the checking is CheckContainersAsync's, unit-tested; the emulator cannot produce an RBAC 403.")]
    public Task<StartupCheckResult> CheckAsync(CancellationToken cancellationToken)
    {
        var database = client.GetDatabase(options.Value.Database);
        return CheckContainersAsync(
            async name => (await database.GetContainer(name).ReadContainerAsync(cancellationToken: cancellationToken)).Resource.PartitionKeyPath,
            database.Id);
    }

    /// <summary>
    /// Reads every expected container's partition key path through <paramref name="readPartitionKeyPath"/> (S13.386):
    /// the first 403 ends the check with the <see cref="CosmosReadRefusal"/> failure naming that container, otherwise
    /// the paths are judged by <see cref="Evaluate"/>.
    /// </summary>
    internal static async Task<StartupCheckResult> CheckContainersAsync(Func<string, Task<string>> readPartitionKeyPath, string database)
    {
        var actual = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var containerName in ExpectedContainers.Keys)
        {
            var (path, refusal) = await ReadOrRefuseAsync(() => readPartitionKeyPath(containerName), containerName, database);
            if (refusal is not null)
            {
                return refusal;
            }

            actual[containerName] = path;
        }

        return Evaluate(ExpectedContainers, actual);
    }

    /// <summary>
    /// Runs one container read and classifies its Cosmos failure (S13.386, the mapping of consumer S13.295): a 404
    /// yields no value (the container is missing, which <see cref="Evaluate"/> reports), a 403 yields the
    /// <see cref="CosmosReadRefusal"/> failure naming the role, so the SDK's text (principal id, denied action) never
    /// reaches the readiness reason, and any other failure propagates to the startup-check runner as before.
    /// </summary>
    internal static async Task<(T? Value, StartupCheckResult? Refusal)> ReadOrRefuseAsync<T>(Func<Task<T>> read, string containerName, string database)
        where T : class
    {
        try
        {
            return (await read(), null);
        }
        catch (CosmosException ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return (null, null);
        }
        catch (CosmosException ex) when (ex.StatusCode == System.Net.HttpStatusCode.Forbidden)
        {
            return (null, CosmosReadRefusal.Fail(containerName, database, ex.SubStatusCode, ex.ActivityId));
        }
    }

    /// <summary>
    /// Compares <paramref name="actual"/> partition key paths (or <see langword="null"/>
    /// for a missing container) against <paramref name="expected"/>.
    /// </summary>
    internal static StartupCheckResult Evaluate(IReadOnlyDictionary<string, string> expected, IReadOnlyDictionary<string, string?> actual)
    {
        foreach (var (containerName, expectedPartitionKeyPath) in expected)
        {
            if (!actual.TryGetValue(containerName, out var actualPartitionKeyPath) || actualPartitionKeyPath is null)
            {
                return StartupCheckResult.Fail($"Cosmos container '{containerName}' not found (doc 05 §9, doc 12 §6).");
            }

            if (!string.Equals(actualPartitionKeyPath, expectedPartitionKeyPath, StringComparison.Ordinal))
            {
                return StartupCheckResult.Fail(
                    $"Cosmos container '{containerName}' has partition key '{actualPartitionKeyPath}', expected '{expectedPartitionKeyPath}' (doc 05 §9, doc 12 §6).");
            }
        }

        return StartupCheckResult.Pass();
    }
}
