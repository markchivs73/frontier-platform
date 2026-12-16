namespace Frontier.Platform.EventPublishing;

/// <summary>
/// Splits a change-feed batch into the events its well-formed facts yield, in fact order, and the
/// malformed facts to dead-letter (ADR-PA56, decided 2026-12-16: a malformed fact is skipped and
/// reported, never allowed to stall the feed).
/// </summary>
internal sealed record FactTriage(IReadOnlyList<PlatformEvent> Events, IReadOnlyList<RejectedFact> Rejected)
{
    /// <summary>Validates each fact once, projecting the well-formed ones and setting the rest aside.</summary>
    internal static FactTriage Of(IReadOnlyList<RecordedFact> facts, PlatformEventProjector projector)
    {
        var events = new List<PlatformEvent>();
        var rejected = new List<RejectedFact>();

        foreach (var fact in facts)
        {
            var violations = RecordedFactRules.Violations(fact);
            if (violations.Count > 0)
            {
                rejected.Add(new RejectedFact(fact, violations));
                continue;
            }

            events.AddRange(projector.ProjectWellFormed(fact));
        }

        return new FactTriage(events, rejected);
    }
}
