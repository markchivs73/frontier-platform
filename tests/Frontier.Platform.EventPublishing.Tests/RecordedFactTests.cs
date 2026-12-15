using Frontier.Platform.Abstractions;

namespace Frontier.Platform.EventPublishing.Tests;

/// <summary>What the change-feed seam must hand over before a fact can be projected.</summary>
public sealed class RecordedFactTests
{
    [Fact]
    public void Validate_WellFormedFacts_Pass()
    {
        EventSamples.StatusFact().Validate();
        EventSamples.NodeFact().Validate();
    }

    [Fact]
    public void Validate_MissingIdAndLocalTime_ListsBoth()
    {
        var fact = EventSamples.StatusFact() with { FactId = " ", OccurredAtUtc = DateTime.SpecifyKind(EventSamples.RecordedAt, DateTimeKind.Unspecified) };

        Assert.Equal(["fact_id must not be empty.", "occurred_at_utc must be UTC."], Assert.Throws<ContractViolationException>(fact.Validate).Violations);
    }

    [Fact]
    public void Validate_StatusFactWithoutStatus_Throws() =>
        Assert.Equal(
            "an execution_status fact must carry status.",
            Assert.Single(Assert.Throws<ContractViolationException>((EventSamples.StatusFact() with { Status = null }).Validate).Violations));

    [Fact]
    public void Validate_NodeFactWithoutNodeOrFact_ListsBoth()
    {
        var fact = EventSamples.NodeFact() with { NodeId = null, Fact = "" };

        Assert.Equal(["a node_fact must name node_id.", "a node_fact must name its fact."], Assert.Throws<ContractViolationException>(fact.Validate).Violations);
    }
}
