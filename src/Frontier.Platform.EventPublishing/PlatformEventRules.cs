using Frontier.Platform.Abstractions;
using Frontier.Platform.Workflow.Model;

namespace Frontier.Platform.EventPublishing;

/// <summary>The invariants <see cref="PlatformEvent.Validate"/> enforces, split so each group stays small and testable.</summary>
internal static class PlatformEventRules
{
    /// <summary>Every violation <paramref name="platformEvent"/> carries, in a stable order.</summary>
    internal static List<string> Violations(PlatformEvent platformEvent)
    {
        var violations = new List<string>();
        var isRegistry = platformEvent.EventClass == PlatformEventClass.RegistryLifecycle;
        Envelope(platformEvent, violations);
        Engagement(platformEvent.EngagementId, isRegistry, violations);
        Provenance(platformEvent.Provenance, isRegistry, violations);
        ClassShape(platformEvent, violations);
        Nested("facts", platformEvent.Facts, violations);
        Nested("payload_ref", platformEvent.PayloadRef, violations);
        return violations;
    }

    /// <summary>The identity fields every event carries.</summary>
    internal static void Envelope(PlatformEvent platformEvent, List<string> violations)
    {
        AddIf(!EventIds.IsEventId(platformEvent.EventId), "event_id must be 64 lowercase hex characters (SHA-256).", violations);
        AddIf(string.IsNullOrWhiteSpace(platformEvent.EventType), "event_type must not be empty.", violations);
        AddIf(platformEvent.OccurredAtUtc.Kind != DateTimeKind.Utc, "occurred_at_utc must be UTC.", violations);
    }

    /// <summary>An execution event names its engagement; a registry event, which belongs to the deployment, names none.</summary>
    internal static void Engagement(string? engagementId, bool isRegistry, List<string> violations)
    {
        if (isRegistry)
        {
            AddIf(engagementId is not null, "a registry_lifecycle event carries no engagement_id.", violations);
            return;
        }

        AddIf(string.IsNullOrWhiteSpace(engagementId), "engagement_id must not be empty.", violations);
    }

    /// <summary>The back-references that make the event traceable to the signed record, per class.</summary>
    internal static void Provenance(PlatformEventProvenance provenance, bool isRegistry, List<string> violations)
    {
        AddIf(string.IsNullOrWhiteSpace(provenance.FactId), "provenance.fact_id must not be empty.", violations);

        if (isRegistry)
        {
            RegistryProvenance(provenance, violations);
            return;
        }

        ExecutionProvenance(provenance, violations);
    }

    /// <summary>An execution event's back-references to the execution and its pinned definition, and no registry fields.</summary>
    internal static void ExecutionProvenance(PlatformEventProvenance provenance, List<string> violations)
    {
        AddIf(string.IsNullOrWhiteSpace(provenance.ExecutionId), "provenance.execution_id must not be empty.", violations);
        AddIf(string.IsNullOrWhiteSpace(provenance.WorkflowId), "provenance.workflow_id must not be empty.", violations);
        AddIf(provenance.DefinitionVersion is not >= 1, "provenance.definition_version must be at least 1.", violations);
        AddIf(string.IsNullOrWhiteSpace(provenance.DefinitionHash), "provenance.definition_hash must not be empty.", violations);
        AddIf(RecordedFactRules.AnyPresent(provenance.RecordId, provenance.RecordVersion, provenance.Transition, provenance.ActedBy), "provenance of an execution event carries no registry record, transition or actor.", violations);
    }

    /// <summary>A registry event's back-references: the record, its version, the transition and the actor — and no execution (ADR-E17 decision 4).</summary>
    internal static void RegistryProvenance(PlatformEventProvenance provenance, List<string> violations)
    {
        AddIf(string.IsNullOrWhiteSpace(provenance.RecordId), "provenance.record_id must not be empty.", violations);
        AddIf(string.IsNullOrWhiteSpace(provenance.RecordVersion), "provenance.record_version must not be empty.", violations);
        AddIf(provenance.Transition is null, "provenance.transition must be present.", violations);
        AddIf(string.IsNullOrWhiteSpace(provenance.ActedBy), "provenance.acted_by must not be empty.", violations);
        AddIf(RecordedFactRules.AnyPresent(provenance.ExecutionId, provenance.WorkflowId, provenance.DefinitionVersion, provenance.DefinitionHash, provenance.NodeId), "provenance of a registry_lifecycle event carries no execution, workflow, definition or node.", violations);
    }

    /// <summary>
    /// A status event carries a status and nothing else; a registry event carries neither status,
    /// facts nor ref; a business event names its node and carries no status.
    /// </summary>
    internal static void ClassShape(PlatformEvent platformEvent, List<string> violations)
    {
        if (platformEvent.EventClass == PlatformEventClass.RegistryLifecycle)
        {
            AddIf(RecordedFactRules.AnyPresent(platformEvent.Status, platformEvent.Facts, platformEvent.PayloadRef), "a registry_lifecycle event carries no status, facts or payload_ref.", violations);
            return;
        }

        if (platformEvent.EventClass == PlatformEventClass.WorkflowStatus)
        {
            StatusShape(platformEvent, violations);
            return;
        }

        BusinessShape(platformEvent, violations);
    }

    /// <summary>A status event carries a status and nothing else.</summary>
    internal static void StatusShape(PlatformEvent platformEvent, List<string> violations)
    {
        AddIf(platformEvent.Status is null, "a workflow_status event must carry status.", violations);
        AddIf(platformEvent.Facts is not null || platformEvent.PayloadRef is not null, "a workflow_status event carries no facts or payload_ref.", violations);
    }

    /// <summary>A business event names its node, carries no status, and keeps a staged ref out of its facts.</summary>
    internal static void BusinessShape(PlatformEvent platformEvent, List<string> violations)
    {
        AddIf(platformEvent.Status is not null, "a business event carries no status.", violations);
        AddIf(string.IsNullOrWhiteSpace(platformEvent.Provenance.NodeId), "a business event must name provenance.node_id.", violations);
        AddIf(platformEvent.Facts?.PayloadRef is not null, "facts must be inline; a staged ref rides in payload_ref.", violations);
    }

    /// <summary>Cascades a nested contract's validation, prefixing its violations with <paramref name="field"/>.</summary>
    internal static void Nested(string field, IVersionedContract? contract, List<string> violations)
    {
        try
        {
            contract?.Validate();
        }
        catch (ContractViolationException ex)
        {
            violations.AddRange(ex.Violations.Select(v => $"{field}: {v}"));
        }
    }

    /// <summary>Adds <paramref name="violation"/> when <paramref name="condition"/> holds.</summary>
    internal static void AddIf(bool condition, string violation, List<string> violations)
    {
        if (condition)
        {
            violations.Add(violation);
        }
    }
}
