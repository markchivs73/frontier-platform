using Microsoft.Extensions.Logging;

namespace Frontier.Platform.EventPublishing;

/// <summary>
/// The default <see cref="IRecordedFactSink"/>: projects a change-feed batch in order and publishes
/// what it yields as one batch. A malformed fact is skipped, logged and handed to
/// <see cref="IRecordedFactDeadLetter"/>, so one bad document cannot stall the feed (decided
/// 2026-12-16). It holds no buffer and swallows nothing else — back-pressure is the feed itself: a
/// slow or failing publisher or dead-letter port fails the call, the consumer does not checkpoint,
/// and the batch is offered again (ADR-E17 back-pressure lever, ADR-PA56).
/// </summary>
internal sealed partial class RecordedFactSink : IRecordedFactSink
{
    private readonly PlatformEventProjector projector;
    private readonly IPlatformEventPublisher publisher;
    private readonly IRecordedFactDeadLetter deadLetter;
    private readonly ILogger logger;

    /// <summary>Wires the projector, the outbound port and the dead-letter port.</summary>
    public RecordedFactSink(PlatformEventProjector projector, IPlatformEventPublisher publisher, IRecordedFactDeadLetter deadLetter, ILogger<RecordedFactSink> logger)
    {
        this.projector = projector;
        this.publisher = publisher;
        this.deadLetter = deadLetter;
        this.logger = logger;
    }

    /// <inheritdoc />
    public async Task AcceptAsync(IReadOnlyList<RecordedFact> facts, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(facts);
        var triage = FactTriage.Of(facts, projector);

        foreach (var rejected in triage.Rejected)
        {
            LogFactDeadLettered(logger, rejected.Fact.FactId, rejected.Fact.Kind.Name, string.Join(" ", rejected.Violations));
            await deadLetter.DeadLetterAsync(rejected.Fact, rejected.Violations, cancellationToken).ConfigureAwait(false);
        }

        if (triage.Events.Count > 0)
        {
            await publisher.PublishAsync(triage.Events, cancellationToken).ConfigureAwait(false);
        }

        LogBatchProjected(logger, facts.Count, triage.Events.Count, triage.Rejected.Count);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Skipped malformed recorded fact {FactId} ({Kind}) and dead-lettered it: {Violations}")]
    private static partial void LogFactDeadLettered(ILogger logger, string factId, string kind, string violations);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Projected {FactCount} recorded facts into {EventCount} platform events; dead-lettered {RejectedCount}")]
    private static partial void LogBatchProjected(ILogger logger, int factCount, int eventCount, int rejectedCount);
}
