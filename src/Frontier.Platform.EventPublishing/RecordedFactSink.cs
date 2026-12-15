using Microsoft.Extensions.Logging;

namespace Frontier.Platform.EventPublishing;

/// <summary>
/// The default <see cref="IRecordedFactSink"/>: projects a change-feed batch in order and publishes
/// what it yields as one batch. It holds no buffer and swallows nothing — back-pressure is the feed
/// itself: a slow or failing publisher fails the call, the consumer does not checkpoint, and the
/// batch is offered again (ADR-E17 back-pressure lever, proposed in run 5).
/// </summary>
internal sealed partial class RecordedFactSink : IRecordedFactSink
{
    private readonly PlatformEventProjector projector;
    private readonly IPlatformEventPublisher publisher;
    private readonly ILogger logger;

    /// <summary>Wires the projector and the outbound port.</summary>
    public RecordedFactSink(PlatformEventProjector projector, IPlatformEventPublisher publisher, ILogger<RecordedFactSink> logger)
    {
        this.projector = projector;
        this.publisher = publisher;
        this.logger = logger;
    }

    /// <inheritdoc />
    public async Task AcceptAsync(IReadOnlyList<RecordedFact> facts, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(facts);
        var events = facts.SelectMany(projector.Project).ToList();

        if (events.Count > 0)
        {
            await publisher.PublishAsync(events, cancellationToken).ConfigureAwait(false);
        }

        LogBatchProjected(logger, facts.Count, events.Count);
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Projected {FactCount} recorded facts into {EventCount} platform events")]
    private static partial void LogBatchProjected(ILogger logger, int factCount, int eventCount);
}
