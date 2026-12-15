using Frontier.Platform.Abstractions;

namespace Frontier.Platform.EventPublishing;

/// <summary>
/// The two event classes ADR-E17 decision 3 freezes. Both are projections of recorded truth
/// (ADR-4 applied outbound): rebuildable, never authoritative, and never raised by a workflow.
/// </summary>
public sealed class PlatformEventClass : SmartEnum<PlatformEventClass>
{
    /// <summary>A pass-through of the execution lifecycle vocabulary, switched on or off per deployment.</summary>
    public static readonly PlatformEventClass WorkflowStatus = new("workflow_status");

    /// <summary>A config-mapped event: <c>(workflowId, nodeId, fact) → event name + field projection</c>.</summary>
    public static readonly PlatformEventClass Business = new("business");

    private PlatformEventClass(string name)
        : base(name)
    {
    }
}
