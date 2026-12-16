namespace Frontier.Platform.EventPublishing.Tests;

/// <summary>A fake <see cref="IPlatformEventPublisher"/> recording every batch, optionally failing.</summary>
internal sealed class RecordingPublisher(Exception? failure = null) : IPlatformEventPublisher
{
    /// <summary>The batches published, in order.</summary>
    public List<IReadOnlyList<PlatformEvent>> Batches { get; } = [];

    /// <inheritdoc />
    public Task PublishAsync(IReadOnlyList<PlatformEvent> events, CancellationToken cancellationToken)
    {
        Batches.Add(events);
        return failure is null ? Task.CompletedTask : Task.FromException(failure);
    }
}

/// <summary>A fake <see cref="IEventGridSender"/> recording every request.</summary>
internal sealed class RecordingSender : IEventGridSender
{
    /// <summary>The requests sent, in order.</summary>
    public List<IReadOnlyList<OutboundCloudEvent>> Requests { get; } = [];

    /// <inheritdoc />
    public Task SendAsync(IReadOnlyList<OutboundCloudEvent> events, CancellationToken cancellationToken)
    {
        Requests.Add(events);
        return Task.CompletedTask;
    }
}

/// <summary>A fake <see cref="IRecordedFactDeadLetter"/> recording every dead-lettered fact, optionally failing.</summary>
internal sealed class RecordingDeadLetter(Exception? failure = null) : IRecordedFactDeadLetter
{
    /// <summary>The facts dead-lettered, with their violations, in order.</summary>
    public List<(RecordedFact Fact, IReadOnlyList<string> Violations)> Letters { get; } = [];

    /// <inheritdoc />
    public Task DeadLetterAsync(RecordedFact fact, IReadOnlyList<string> violations, CancellationToken cancellationToken)
    {
        Letters.Add((fact, violations));
        return failure is null ? Task.CompletedTask : Task.FromException(failure);
    }
}
