using Microsoft.Extensions.Options;

namespace Frontier.Platform.EventPublishing;

/// <summary>
/// The default <see cref="IPlatformEventPublisher"/> (TD-15): validates every event, maps it to
/// CloudEvents and sends the batch to the deployment's Event Grid custom topic. Retry and
/// dead-lettering towards slow subscribers are Event Grid's, per subscription, behind the endpoint.
/// </summary>
internal sealed class EventGridPlatformEventPublisher : IPlatformEventPublisher
{
    private readonly IEventGridSender sender;
    private readonly string source;

    /// <summary>Takes the sender and the validated <see cref="EventPublishingOptions.EventSource"/>.</summary>
    public EventGridPlatformEventPublisher(IEventGridSender sender, IOptions<EventPublishingOptions> options)
    {
        this.sender = sender;
        source = options.Value.EventSource!;
    }

    /// <inheritdoc />
    public Task PublishAsync(IReadOnlyList<PlatformEvent> events, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(events);

        foreach (var platformEvent in events)
        {
            platformEvent.Validate();
        }

        return sender.SendAsync([.. events.Select(e => CloudEventMapper.Map(e, source))], cancellationToken);
    }
}
