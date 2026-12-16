using Frontier.Platform.Abstractions;

namespace Frontier.Platform.EventPublishing;

/// <summary>
/// The event classes: the two ADR-E17 decision 3 freezes, plus the registry lifecycle pass-through
/// decision 4 adds to the vocabulary. All are projections of recorded truth
/// (ADR-4 applied outbound): rebuildable, never authoritative, and never raised by a workflow.
/// </summary>
public sealed class PlatformEventClass : SmartEnum<PlatformEventClass>
{
    /// <summary>A pass-through of the execution lifecycle vocabulary, switched on or off per deployment.</summary>
    public static readonly PlatformEventClass WorkflowStatus = new("workflow_status");

    /// <summary>A config-mapped event: <c>(workflowId, nodeId, fact) → event name + field projection</c>.</summary>
    public static readonly PlatformEventClass Business = new("business");

    /// <summary>
    /// A pass-through of the registry lifecycle vocabulary (ADR-E17 decision 4: connector or agent
    /// <c>registered</c>/<c>active</c>/<c>retired</c>), switched on or off per deployment. Its
    /// provenance names the registry record, never an execution.
    /// </summary>
    public static readonly PlatformEventClass RegistryLifecycle = new("registry_lifecycle");

    private PlatformEventClass(string name)
        : base(name)
    {
    }
}
