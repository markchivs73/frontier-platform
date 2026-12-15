using Frontier.Platform.Workflow.Model;
using Microsoft.Extensions.Options;

namespace Frontier.Platform.EventPublishing;

/// <summary>
/// Turns one recorded fact into the platform events it yields (zero or more). Pure: the same fact
/// and the same mapping always give byte-identical events, so a replayed feed re-derives exactly
/// what it derived before (events are projections — rebuildable, never authoritative).
/// </summary>
internal sealed class PlatformEventProjector
{
    /// <summary>The event-type prefix of the lifecycle pass-through class.</summary>
    internal const string StatusEventPrefix = "frontier.execution.";

    private readonly bool publishStatusEvents;
    private readonly ILookup<(string WorkflowId, string NodeId, string Fact), BusinessEventMapping> mappings;

    /// <summary>Indexes the validated mapping once, at construction.</summary>
    public PlatformEventProjector(IOptions<EventPublishingOptions> options)
    {
        publishStatusEvents = options.Value.PublishWorkflowStatusEvents;
        mappings = options.Value.BusinessEvents.ToLookup(m => (m.WorkflowId, m.NodeId, m.Fact));
    }

    /// <summary>The events <paramref name="fact"/> yields; throws <see cref="Abstractions.ContractViolationException"/> for a malformed fact.</summary>
    public IReadOnlyList<PlatformEvent> Project(RecordedFact fact)
    {
        fact.Validate();

        if (fact.Kind == RecordedFactKind.ExecutionStatus)
        {
            return publishStatusEvents ? [StatusEvent(fact)] : [];
        }

        return [.. mappings[(fact.WorkflowId, fact.NodeId!, fact.Fact!)].Select(mapping => BusinessEvent(fact, mapping))];
    }

    /// <summary>The lifecycle pass-through: the status, the refs back to the record, nothing else.</summary>
    internal static PlatformEvent StatusEvent(RecordedFact fact)
    {
        var eventType = StatusEventPrefix + fact.Status!.Name;
        return Envelope(fact, eventType, PlatformEventClass.WorkflowStatus) with { Status = fact.Status };
    }

    /// <summary>A mapped business event: projected facts under the mapping's schema, plus the output's ref if it has one.</summary>
    internal static PlatformEvent BusinessEvent(RecordedFact fact, BusinessEventMapping mapping)
    {
        var projected = FactProjection.Project(FactProjection.SourceOf(fact.Output), mapping.Fields);
        return Envelope(fact, mapping.EventName, PlatformEventClass.Business) with
        {
            Facts = projected is null ? null : new TypedPayload { SchemaRef = mapping.SchemaRef, Payload = projected },
            PayloadRef = fact.Output?.PayloadRef,
        };
    }

    /// <summary>The fields every event carries, taken from the fact.</summary>
    internal static PlatformEvent Envelope(RecordedFact fact, string eventType, PlatformEventClass eventClass) => new()
    {
        EventId = EventIds.For(fact.FactId, eventType),
        EventType = eventType,
        EventClass = eventClass,
        EngagementId = fact.EngagementId,
        OccurredAtUtc = fact.OccurredAtUtc,
        Provenance = new PlatformEventProvenance
        {
            ExecutionId = fact.ExecutionId,
            WorkflowId = fact.WorkflowId,
            DefinitionVersion = fact.DefinitionVersion,
            DefinitionHash = fact.DefinitionHash,
            NodeId = fact.NodeId,
            FactId = fact.FactId,
        },
    };
}
