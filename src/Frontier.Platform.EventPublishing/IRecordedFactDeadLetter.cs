namespace Frontier.Platform.EventPublishing;

/// <summary>
/// The dead-letter seam for recorded facts that cannot be projected (a consumer-owned port, like
/// <see cref="IRecordedFactSink"/>'s reader). A malformed <see cref="RecordedFact"/> is a defect in
/// the consumer's document mapping, not a fault a retry can cure, so <see cref="IRecordedFactSink"/>
/// skips it, logs it, and hands it here instead of stalling the change feed on it. The consumer
/// decides where it goes (a dead-letter container, an alert); the platform keeps no store of its own.
/// Throw to refuse the batch: the sink then fails, the feed is not checkpointed, and the fact is
/// offered again, so a fact is never skipped without being reported.
/// </summary>
public interface IRecordedFactDeadLetter
{
    /// <summary>Records that <paramref name="fact"/> was skipped, with every contract violation it carries.</summary>
    Task DeadLetterAsync(RecordedFact fact, IReadOnlyList<string> violations, CancellationToken cancellationToken);
}
