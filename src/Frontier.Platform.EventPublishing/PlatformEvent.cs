using System.Text.Json.Serialization;
using Frontier.Platform.Abstractions;
using Frontier.Platform.Workflow.Model;

namespace Frontier.Platform.EventPublishing;

/// <summary>
/// One outbound platform event (ADR-E17 decision 4): a public contract on the canonical profile,
/// carrying <b>facts and refs, never content</b>. A business event's projected facts — named scalar
/// values, never a recorded object or array — ride in <see cref="Facts"/> as an inline ADR-E2
/// envelope under the mapping's declared schema; a staged
/// output rides only as its <see cref="PayloadRef"/>, which the publisher never dereferences.
/// Delivery is at-least-once, so <see cref="EventId"/> is derived from the recorded fact and the
/// event type: a redelivered event carries the same id, which is what consumer idempotency keys on.
/// </summary>
public sealed record PlatformEvent : IVersionedContract
{
    /// <inheritdoc />
    [JsonPropertyOrder(0)]
    [JsonPropertyName("schema_version")]
    public string SchemaVersion { get; init; } = "1.0";

    /// <summary>The deterministic event id: lowercase hex SHA-256 over the fact id and the event type.</summary>
    [JsonPropertyOrder(1)]
    [JsonPropertyName("event_id")]
    public required string EventId { get; init; }

    /// <summary>The event name subscribers filter on, e.g. <c>frontier.execution.completed</c> or a mapped business name.</summary>
    [JsonPropertyOrder(2)]
    [JsonPropertyName("event_type")]
    public required string EventType { get; init; }

    /// <summary>Which of the two ADR-E17 event classes this is.</summary>
    [JsonPropertyOrder(3)]
    [JsonPropertyName("event_class")]
    public required PlatformEventClass EventClass { get; init; }

    /// <summary>
    /// The engagement the fact belongs to — the change feed's partition, so events per engagement
    /// arrive in order. Absent on a <see cref="PlatformEventClass.RegistryLifecycle"/> event: a
    /// registry record belongs to the deployment, not to an engagement.
    /// </summary>
    [JsonPropertyOrder(4)]
    [JsonPropertyName("engagement_id")]
    public string? EngagementId { get; init; }

    /// <summary>When the fact was recorded (UTC) — never the publish time, so a replayed projection is identical.</summary>
    [JsonPropertyOrder(5)]
    [JsonPropertyName("occurred_at_utc")]
    public required DateTime OccurredAtUtc { get; init; }

    /// <summary>The back-references to the signed record.</summary>
    [JsonPropertyOrder(6)]
    [JsonPropertyName("provenance")]
    public required PlatformEventProvenance Provenance { get; init; }

    /// <summary>The lifecycle status a <see cref="PlatformEventClass.WorkflowStatus"/> event passes through; absent otherwise.</summary>
    [JsonPropertyOrder(7)]
    [JsonPropertyName("status")]
    public ExecutionStatus? Status { get; init; }

    /// <summary>A business event's projected facts: an inline envelope whose <c>schema_ref</c> is the mapping's.</summary>
    [JsonPropertyOrder(8)]
    [JsonPropertyName("facts")]
    public TypedPayload? Facts { get; init; }

    /// <summary>The recorded output's staged ref, passed through verbatim and never dereferenced (drift guard 2).</summary>
    [JsonPropertyOrder(9)]
    [JsonPropertyName("payload_ref")]
    public PayloadRef? PayloadRef { get; init; }

    /// <inheritdoc />
    public void Validate()
    {
        var violations = PlatformEventRules.Violations(this);

        if (violations.Count > 0)
        {
            throw new ContractViolationException(nameof(PlatformEvent), violations);
        }
    }
}
