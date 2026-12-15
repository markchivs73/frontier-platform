namespace Frontier.Platform.EventPublishing;

/// <summary>
/// The outbound port (ADR-E17 decision 2, TD-15): where derived events leave the platform. The
/// Event Grid adapter is the default implementation; a consumer that registers its own before
/// calling <see cref="EventPublishingServiceCollectionExtensions.AddFrontierEventPublishing"/>
/// replaces it. The contract is at-least-once: an implementation either accepts every event or
/// throws, and a throw means the batch will be offered again.
/// </summary>
public interface IPlatformEventPublisher
{
    /// <summary>Publishes <paramref name="events"/> as one batch, throwing if any was not accepted.</summary>
    Task PublishAsync(IReadOnlyList<PlatformEvent> events, CancellationToken cancellationToken);
}
