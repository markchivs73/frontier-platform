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
