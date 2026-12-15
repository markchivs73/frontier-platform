namespace Frontier.Platform.EventPublishing;

/// <summary>
/// The change-feed consumer seam (ADR-E17 decision 1). The consuming solution owns the containers
/// its recorded truth lives in, so it hosts the change-feed reader — in the worker head or a
/// side-car, by deployment choice — maps each document to <see cref="RecordedFact"/> values, and
/// hands each batch here. Checkpoint the feed only after this returns: a throw means some event
/// was not published, and redelivering the batch is what keeps delivery at-least-once.
/// </summary>
public interface IRecordedFactSink
{
    /// <summary>Projects <paramref name="facts"/> into platform events and publishes them, in order.</summary>
    Task AcceptAsync(IReadOnlyList<RecordedFact> facts, CancellationToken cancellationToken);
}
