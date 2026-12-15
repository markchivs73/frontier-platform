using System.Diagnostics.CodeAnalysis;

namespace Frontier.Platform.EventPublishing;

/// <summary>
/// A CloudEvents 1.0 envelope in this package's own terms (Event Grid's native schema for custom
/// topics). <see cref="Data"/> is the platform event's canonical bytes, so <c>schema_version</c>
/// and the provenance travel with it unchanged.
/// </summary>
[ExcludeFromCodeCoverage(Justification = "Plain data shape; built and asserted by CloudEventMapper tests.")]
internal sealed record OutboundCloudEvent(string Id, string Source, string Type, string Subject, DateTimeOffset Time, ReadOnlyMemory<byte> Data);
