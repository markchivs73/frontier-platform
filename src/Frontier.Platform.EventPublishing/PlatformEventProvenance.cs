using System.Diagnostics.CodeAnalysis;
using System.Text.Json.Serialization;

namespace Frontier.Platform.EventPublishing;

/// <summary>
/// The back-references that tie a platform event to the signed record it was derived from
/// (ADR-E17 decision 4): the execution, the pinned definition version and hash, the node (for a
/// business event), and the recorded fact itself. Refs only — a back-reference grants nothing.
/// </summary>
[ExcludeFromCodeCoverage(Justification = "Plain data contract; its rules are tested through PlatformEvent.Validate and its wire shape by the platform-event golden files.")]
public sealed record PlatformEventProvenance
{
    /// <summary>The execution (DTF instance id) whose recorded truth produced the event.</summary>
    [JsonPropertyOrder(0)]
    [JsonPropertyName("execution_id")]
    public required string ExecutionId { get; init; }

    /// <summary>The workflow the execution runs.</summary>
    [JsonPropertyOrder(1)]
    [JsonPropertyName("workflow_id")]
    public required string WorkflowId { get; init; }

    /// <summary>The definition version the execution is pinned to (ADR-2).</summary>
    [JsonPropertyOrder(2)]
    [JsonPropertyName("definition_version")]
    public required int DefinitionVersion { get; init; }

    /// <summary>The pinned definition's hash, as recorded.</summary>
    [JsonPropertyOrder(3)]
    [JsonPropertyName("definition_hash")]
    public required string DefinitionHash { get; init; }

    /// <summary>The node that recorded the fact; absent for an execution-level status event.</summary>
    [JsonPropertyOrder(4)]
    [JsonPropertyName("node_id")]
    public string? NodeId { get; init; }

    /// <summary>The recorded fact's own stable id, as the change-feed seam supplied it.</summary>
    [JsonPropertyOrder(5)]
    [JsonPropertyName("fact_id")]
    public required string FactId { get; init; }
}
