using Frontier.Platform.Workflow.Model;

namespace Frontier.Platform.EventPublishing;

/// <summary>What a <see cref="RecordedFact"/> must carry before it can be projected, per kind.</summary>
internal static class RecordedFactRules
{
    /// <summary>Every violation <paramref name="fact"/> carries.</summary>
    internal static List<string> Violations(RecordedFact fact)
    {
        var violations = new List<string>();
        PlatformEventRules.AddIf(string.IsNullOrWhiteSpace(fact.FactId), "fact_id must not be empty.", violations);
        PlatformEventRules.AddIf(fact.OccurredAtUtc.Kind != DateTimeKind.Utc, "occurred_at_utc must be UTC.", violations);

        if (fact.Kind == RecordedFactKind.RegistryLifecycle)
        {
            Registry(fact, violations);
            return violations;
        }

        ExecutionReferences(fact, violations);
        ExecutionShape(fact, violations);
        return violations;
    }

    /// <summary>The back-references every execution fact carries, and the registry fields it must not.</summary>
    internal static void ExecutionReferences(RecordedFact fact, List<string> violations)
    {
        PlatformEventRules.AddIf(string.IsNullOrWhiteSpace(fact.EngagementId), "an execution fact must name engagement_id.", violations);
        PlatformEventRules.AddIf(string.IsNullOrWhiteSpace(fact.ExecutionId), "an execution fact must name execution_id.", violations);
        PlatformEventRules.AddIf(string.IsNullOrWhiteSpace(fact.WorkflowId), "an execution fact must name workflow_id.", violations);
        PlatformEventRules.AddIf(fact.DefinitionVersion is not >= 1, "an execution fact must carry definition_version of at least 1.", violations);
        PlatformEventRules.AddIf(string.IsNullOrWhiteSpace(fact.DefinitionHash), "an execution fact must carry definition_hash.", violations);
        PlatformEventRules.AddIf(HasRegistryReference(fact), "an execution fact carries no registry record, transition or actor.", violations);
    }

    /// <summary>What an execution fact's kind adds: a status, or a node and its fact; and its output envelope.</summary>
    internal static void ExecutionShape(RecordedFact fact, List<string> violations)
    {
        Output(fact.Output, violations);

        if (fact.Kind == RecordedFactKind.ExecutionStatus)
        {
            PlatformEventRules.AddIf(fact.Status is null, "an execution_status fact must carry status.", violations);
            return;
        }

        PlatformEventRules.AddIf(string.IsNullOrWhiteSpace(fact.NodeId), "a node_fact must name node_id.", violations);
        PlatformEventRules.AddIf(string.IsNullOrWhiteSpace(fact.Fact), "a node_fact must name its fact.", violations);
    }

    /// <summary>
    /// The whole output envelope is validated (<c>TypedPayload.Validate</c>), so a fact whose output is malformed is
    /// dead-lettered rather than thrown by the publisher. A ref with no storage URI is named here first, because
    /// <c>PayloadRef.Validate</c> would dereference it and throw a non-contract exception that stalls the feed.
    /// </summary>
    internal static void Output(TypedPayload? output, List<string> violations)
    {
        if (output?.PayloadRef is { StorageUri: null })
        {
            violations.Add("output: payload_ref: storage_uri must be present.");
            return;
        }

        PlatformEventRules.Nested("output", output, violations);
    }

    /// <summary>A registry fact names the record, its version, the transition and the actor, and nothing of an execution.</summary>
    internal static void Registry(RecordedFact fact, List<string> violations)
    {
        PlatformEventRules.AddIf(string.IsNullOrWhiteSpace(fact.RecordId), "a registry_lifecycle fact must name record_id.", violations);
        PlatformEventRules.AddIf(string.IsNullOrWhiteSpace(fact.RecordVersion), "a registry_lifecycle fact must name record_version.", violations);
        PlatformEventRules.AddIf(fact.Transition is null, "a registry_lifecycle fact must carry transition.", violations);
        PlatformEventRules.AddIf(string.IsNullOrWhiteSpace(fact.ActedBy), "a registry_lifecycle fact must name acted_by (ADR-E8).", violations);
        PlatformEventRules.AddIf(HasExecutionReference(fact), "a registry_lifecycle fact carries no engagement, execution, definition, node, status or output.", violations);
    }

    /// <summary>True when any execution-side field is present.</summary>
    internal static bool HasExecutionReference(RecordedFact fact) =>
        AnyPresent(fact.EngagementId, fact.ExecutionId, fact.WorkflowId, fact.DefinitionVersion, fact.DefinitionHash, fact.NodeId, fact.Fact, fact.Status, fact.Output);

    /// <summary>True when any registry-side field is present.</summary>
    internal static bool HasRegistryReference(RecordedFact fact) =>
        AnyPresent(fact.RecordId, fact.RecordVersion, fact.Transition, fact.ActedBy);

    /// <summary>True when any of <paramref name="values"/> is present.</summary>
    internal static bool AnyPresent(params object?[] values) => values.Any(value => value is not null);
}
