namespace Frontier.Platform.EventPublishing;

/// <summary>
/// One business-event mapping entry (ADR-E17 decision 3): when node <see cref="NodeId"/> of
/// workflow <see cref="WorkflowId"/> records <see cref="Fact"/>, publish <see cref="EventName"/>
/// carrying the <see cref="Fields"/> projection. Renames and projections only — there is no
/// condition, filter or expression anywhere in the shape, and that absence is the drift guard.
/// </summary>
public sealed class BusinessEventMapping
{
    /// <summary>The workflow whose node records the fact.</summary>
    public string WorkflowId { get; init; } = "";

    /// <summary>The node that records the fact.</summary>
    public string NodeId { get; init; } = "";

    /// <summary>The recorded fact's name, e.g. <c>completed</c>.</summary>
    public string Fact { get; init; } = "";

    /// <summary>The published event name: dotted lowercase segments, never under the reserved <c>frontier.</c> prefix.</summary>
    public string EventName { get; init; } = "";

    /// <summary>
    /// The schema the projected facts conform to, <c>{namespace}/{name}/{major}.{minor}</c> — the
    /// event is a public contract, so its shape is named and versioned like any other.
    /// </summary>
    public string SchemaRef { get; init; } = "";

    /// <summary>
    /// Event field name → dotted property path into the recorded output (its inline payload, or the
    /// facts beside its ref). A path names properties only; there is no expression syntax.
    /// </summary>
    public IDictionary<string, string> Fields { get; } = new Dictionary<string, string>(StringComparer.Ordinal);
}
