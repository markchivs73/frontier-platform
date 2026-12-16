using Frontier.Platform.Serialization;

namespace Frontier.Platform.EventPublishing;

/// <summary>Maps a <see cref="PlatformEvent"/> onto its CloudEvents envelope.</summary>
internal static class CloudEventMapper
{
    /// <summary>
    /// The envelope for <paramref name="platformEvent"/>: the event id and type as the CloudEvents
    /// <c>id</c> and <c>type</c> (subscribers filter on type), <paramref name="source"/> naming the
    /// deployment, a subject path down to the node (or to the registry record version), the recorded time, and canonical bytes as data.
    /// </summary>
    internal static OutboundCloudEvent Map(PlatformEvent platformEvent, string source) => new(
        platformEvent.EventId,
        source,
        platformEvent.EventType,
        Subject(platformEvent),
        new DateTimeOffset(platformEvent.OccurredAtUtc, TimeSpan.Zero),
        CanonicalProfile.SerializeCanonical(platformEvent));

    /// <summary>
    /// <c>engagements/{e}/executions/{x}</c>, with <c>/nodes/{n}</c> when the event names a node; a
    /// registry event, which has no execution, is <c>registry/{record id}/versions/{version}</c>.
    /// </summary>
    internal static string Subject(PlatformEvent platformEvent)
    {
        var provenance = platformEvent.Provenance;

        if (platformEvent.EventClass == PlatformEventClass.RegistryLifecycle)
        {
            return $"registry/{provenance.RecordId}/versions/{provenance.RecordVersion}";
        }

        var subject = $"engagements/{platformEvent.EngagementId}/executions/{provenance.ExecutionId}";
        return provenance.NodeId is null ? subject : $"{subject}/nodes/{provenance.NodeId}";
    }
}
