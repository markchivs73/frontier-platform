using Frontier.Platform.EventPublishing;

namespace Frontier.Platform.SmokeConsumer;

/// <summary>
/// A consumer's own <see cref="IPlatformEventPublisher"/>, registered before
/// <c>AddFrontierEventPublishing</c> so it replaces the Event Grid adapter: proves the port is
/// implementable from outside the assembly, and keeps this sample free of any Azure call.
/// </summary>
internal sealed class SmokeEventPublisher : IPlatformEventPublisher
{
    /// <summary>Every event published, in order.</summary>
    public List<PlatformEvent> Published { get; } = [];

    /// <inheritdoc />
    public Task PublishAsync(IReadOnlyList<PlatformEvent> events, CancellationToken cancellationToken)
    {
        Published.AddRange(events);
        return Task.CompletedTask;
    }
}
