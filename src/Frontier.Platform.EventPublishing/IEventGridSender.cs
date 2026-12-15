namespace Frontier.Platform.EventPublishing;

/// <summary>
/// The internal port the Event Grid adapter sends through, so every decision in the adapter is
/// unit-tested over a fake while the SDK call itself stays in <see cref="EventGridSender"/>.
/// Carries this package's own shape, never an SDK type.
/// </summary>
internal interface IEventGridSender
{
    /// <summary>Sends <paramref name="events"/> to the topic as one request, throwing if it was not accepted.</summary>
    Task SendAsync(IReadOnlyList<OutboundCloudEvent> events, CancellationToken cancellationToken);
}
