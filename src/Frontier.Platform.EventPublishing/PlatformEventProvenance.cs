using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization;

namespace Frontier.Platform.EventPublishing;

/// <summary>
/// The back-references that tie a platform event to the signed record it was derived from
/// (ADR-E17 decision 4). An execution event names the execution, the pinned definition version and
/// hash, and the node (for a business event); a registry lifecycle event names the registry record
/// and its version, the transition and the acting human, and no execution. Every event names the
/// recorded fact itself. Refs only — a back-reference grants nothing.
/// </summary>
[ExcludeFromCodeCoverage(Justification = "Plain data contract; its rules are tested through PlatformEvent.Validate and its wire shape by the platform-event golden files.")]
public sealed record PlatformEventProvenance
{
    /// <summary>The execution (DTF instance id) whose recorded truth produced the event; absent on a registry event.</summary>
    [JsonPropertyOrder(0)]
    [JsonPropertyName("execution_id")]
    public string? ExecutionId { get; init; }

    /// <summary>The workflow the execution runs; absent on a registry event.</summary>
    [JsonPropertyOrder(1)]
    [JsonPropertyName("workflow_id")]
    public string? WorkflowId { get; init; }

    /// <summary>The definition version the execution is pinned to (ADR-2); absent on a registry event.</summary>
    [JsonPropertyOrder(2)]
    [JsonPropertyName("definition_version")]
    public int? DefinitionVersion { get; init; }

    /// <summary>The pinned definition's hash, as recorded; absent on a registry event.</summary>
    [JsonPropertyOrder(3)]
    [JsonPropertyName("definition_hash")]
    public string? DefinitionHash { get; init; }

    /// <summary>The node that recorded the fact; absent for an execution-level status event.</summary>
    [JsonPropertyOrder(4)]
    [JsonPropertyName("node_id")]
    public string? NodeId { get; init; }

    /// <summary>The recorded fact's own stable id, as the change-feed seam supplied it.</summary>
    [JsonPropertyOrder(5)]
    [JsonPropertyName("fact_id")]
    public required string FactId { get; init; }

    /// <summary>The registry record the event is about; present only on a registry event.</summary>
    [JsonPropertyOrder(6)]
    [JsonPropertyName("record_id")]
    public string? RecordId { get; init; }

    /// <summary>The registry record's version; present only on a registry event.</summary>
    [JsonPropertyOrder(7)]
    [JsonPropertyName("record_version")]
    public string? RecordVersion { get; init; }

    /// <summary>The lifecycle state the record entered; present only on a registry event.</summary>
    [JsonPropertyOrder(8)]
    [JsonPropertyName("transition")]
    public RegistryTransition? Transition { get; init; }

    /// <summary>Who effected the transition (the ADR-E8 actor string); present only on a registry event.</summary>
    [JsonPropertyOrder(9)]
    [JsonPropertyName("acted_by")]
    public string? ActedBy { get; init; }
}
