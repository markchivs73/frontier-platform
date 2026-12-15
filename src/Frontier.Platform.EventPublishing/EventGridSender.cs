using System.Diagnostics.CodeAnalysis;
using Azure.Core;
using Azure.Messaging;
using Azure.Messaging.EventGrid;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Frontier.Platform.EventPublishing;

/// <summary>
/// The Azure SDK adapter behind <see cref="IEventGridSender"/> — the only file in this package that
/// names an Event Grid type. Pure translation onto <see cref="EventGridPublisherClient"/>; every
/// decision it delegates to is unit-tested through the port.
/// </summary>
[ExcludeFromCodeCoverage(Justification = "SDK adapter (doc 00 §9): pure translation onto Azure.Messaging.EventGrid, exercised against a real topic in a deployed environment rather than the unit-coverage gate; every behaviour it delegates to is unit-tested through IEventGridSender.")]
internal sealed class EventGridSender : IEventGridSender
{
    private readonly EventGridPublisherClient client;

    /// <summary>Builds the client for <paramref name="topicEndpoint"/>, authenticating with <paramref name="credential"/> (ADR-SEC3).</summary>
    internal EventGridSender(Uri topicEndpoint, TokenCredential credential) =>
        client = new EventGridPublisherClient(topicEndpoint, credential);

    /// <summary>The DI factory: the validated endpoint and <c>DefaultAzureCredential</c>, so no key is ever configured.</summary>
    internal static EventGridSender Create(IServiceProvider provider)
    {
        var options = provider.GetRequiredService<IOptions<EventPublishingOptions>>().Value;
        return new EventGridSender(new Uri(options.EventGridTopicEndpoint!, UriKind.Absolute), new Azure.Identity.DefaultAzureCredential());
    }

    /// <inheritdoc />
    public async Task SendAsync(IReadOnlyList<OutboundCloudEvent> events, CancellationToken cancellationToken) =>
        await client.SendEventsAsync(events.Select(ToCloudEvent), cancellationToken).ConfigureAwait(false);

    /// <summary>The SDK's CloudEvent for one envelope, with the canonical bytes as inline JSON data.</summary>
    private static CloudEvent ToCloudEvent(OutboundCloudEvent outbound) =>
        new(outbound.Source, outbound.Type, BinaryData.FromBytes(outbound.Data), "application/json", CloudEventDataFormat.Json)
        {
            Id = outbound.Id,
            Subject = outbound.Subject,
            Time = outbound.Time,
        };
}
