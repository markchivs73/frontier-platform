using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Runtime.CompilerServices;
using Microsoft.Azure.Cosmos;
using Microsoft.Extensions.Options;

namespace Frontier.Platform.Hitl;

/// <summary>
/// <see cref="IApprovalChangeFeed"/> over the Cosmos change feed's pull model (consumer S13.245 D4), the shape of the
/// consumer's snapshot feed (its S13.126). The pull model keeps no leases, so every reader gets every change from
/// <c>Now</c>. Latest-version mode includes replaces, which is what an escalation writes.
/// </summary>
[ExcludeFromCodeCoverage(Justification = "Cosmos change-feed SDK glue (consumer S13.245 D4): pages the feed and yields each document, no decisions; exercised by the Hitl integration tests against the Cosmos emulator (CI integration job), not the unit-coverage gate.")]
internal sealed class CosmosApprovalChangeFeed(CosmosClient client, IOptions<CosmosOptions> options) : IApprovalChangeFeed
{
    /// <summary>How long to wait before asking again when the feed has nothing new.</summary>
    internal static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(500);

    /// <inheritdoc />
    public async IAsyncEnumerable<ApprovalRequest> ReadChangesAsync([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var container = client.GetContainer(options.Value.Database, CosmosApprovalStore.ContainerName);
        using var feed = container.GetChangeFeedIterator<ApprovalRequest>(ChangeFeedStartFrom.Now(), ChangeFeedMode.LatestVersion);
        while (feed.HasMoreResults && !cancellationToken.IsCancellationRequested)
        {
            var page = await feed.ReadNextAsync(cancellationToken);
            if (page.StatusCode == HttpStatusCode.NotModified)
            {
                await Task.Delay(PollInterval, cancellationToken);
                continue;
            }

            foreach (var request in page)
            {
                yield return request;
            }
        }
    }
}
