namespace Frontier.Platform.EventPublishing;

/// <summary>What a <see cref="RecordedFact"/> must carry before it can be projected.</summary>
internal static class RecordedFactRules
{
    /// <summary>Every violation <paramref name="fact"/> carries.</summary>
    internal static List<string> Violations(RecordedFact fact)
    {
        var violations = new List<string>();
        PlatformEventRules.AddIf(string.IsNullOrWhiteSpace(fact.FactId), "fact_id must not be empty.", violations);
        PlatformEventRules.AddIf(fact.OccurredAtUtc.Kind != DateTimeKind.Utc, "occurred_at_utc must be UTC.", violations);

        if (fact.Kind == RecordedFactKind.ExecutionStatus)
        {
            PlatformEventRules.AddIf(fact.Status is null, "an execution_status fact must carry status.", violations);
            return violations;
        }

        PlatformEventRules.AddIf(string.IsNullOrWhiteSpace(fact.NodeId), "a node_fact must name node_id.", violations);
        PlatformEventRules.AddIf(string.IsNullOrWhiteSpace(fact.Fact), "a node_fact must name its fact.", violations);
        return violations;
    }
}
