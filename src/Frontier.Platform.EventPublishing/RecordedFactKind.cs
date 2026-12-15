using Frontier.Platform.Abstractions;

namespace Frontier.Platform.EventPublishing;

/// <summary>What kind of recorded fact a <see cref="RecordedFact"/> hands the publisher — which decides the event class it can feed.</summary>
public sealed class RecordedFactKind : SmartEnum<RecordedFactKind>
{
    /// <summary>An execution reached a lifecycle status; feeds <see cref="PlatformEventClass.WorkflowStatus"/>.</summary>
    public static readonly RecordedFactKind ExecutionStatus = new("execution_status");

    /// <summary>A node recorded a named fact (with its output envelope, if any); feeds <see cref="PlatformEventClass.Business"/>.</summary>
    public static readonly RecordedFactKind NodeFact = new("node_fact");

    private RecordedFactKind(string name)
        : base(name)
    {
    }
}
