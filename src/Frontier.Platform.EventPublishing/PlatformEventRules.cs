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
        Envelope(platformEvent, violations);
        Provenance(platformEvent.Provenance, violations);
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
        AddIf(string.IsNullOrWhiteSpace(platformEvent.EngagementId), "engagement_id must not be empty.", violations);
        AddIf(platformEvent.OccurredAtUtc.Kind != DateTimeKind.Utc, "occurred_at_utc must be UTC.", violations);
    }

    /// <summary>The back-references that make the event traceable to the signed record.</summary>
    internal static void Provenance(PlatformEventProvenance provenance, List<string> violations)
    {
        AddIf(string.IsNullOrWhiteSpace(provenance.ExecutionId), "provenance.execution_id must not be empty.", violations);
        AddIf(string.IsNullOrWhiteSpace(provenance.WorkflowId), "provenance.workflow_id must not be empty.", violations);
        AddIf(provenance.DefinitionVersion < 1, "provenance.definition_version must be at least 1.", violations);
        AddIf(string.IsNullOrWhiteSpace(provenance.DefinitionHash), "provenance.definition_hash must not be empty.", violations);
        AddIf(string.IsNullOrWhiteSpace(provenance.FactId), "provenance.fact_id must not be empty.", violations);
    }

    /// <summary>A status event carries a status and nothing else; a business event names its node and carries no status.</summary>
    internal static void ClassShape(PlatformEvent platformEvent, List<string> violations)
    {
        if (platformEvent.EventClass == PlatformEventClass.WorkflowStatus)
        {
            AddIf(platformEvent.Status is null, "a workflow_status event must carry status.", violations);
            AddIf(platformEvent.Facts is not null || platformEvent.PayloadRef is not null, "a workflow_status event carries no facts or payload_ref.", violations);
            return;
        }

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
