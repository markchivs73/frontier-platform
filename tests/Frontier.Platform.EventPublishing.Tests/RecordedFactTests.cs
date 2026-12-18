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
        EventSamples.RegistryFact().Validate();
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

    [Fact]
    public void Validate_ExecutionFactWithoutItsBackReferences_ListsEach()
    {
        var fact = EventSamples.StatusFact() with { EngagementId = null, ExecutionId = " ", WorkflowId = null, DefinitionVersion = 0, DefinitionHash = null };

        Assert.Equal(
            [
                "an execution fact must name engagement_id.",
                "an execution fact must name execution_id.",
                "an execution fact must name workflow_id.",
                "an execution fact must carry definition_version of at least 1.",
                "an execution fact must carry definition_hash.",
            ],
            Assert.Throws<ContractViolationException>(fact.Validate).Violations);
    }

    [Fact]
    public void Validate_NodeFactWhoseOutputRefCarriesAQuery_NamesTheOutputViolation()
    {
        var fact = EventSamples.NodeFact(EventSamples.ByRefOutput() with { PayloadRef = EventSamples.Ref() with { StorageUri = new Uri("https://frontierstaging.blob.core.windows.net/staging/rows.json?sig=x") } });

        var violation = Assert.Single(Assert.Throws<ContractViolationException>(fact.Validate).Violations);

        Assert.StartsWith("output: payload_ref: storage_uri must not carry a query string", violation, StringComparison.Ordinal);
    }

    [Fact]
    public void Validate_NodeFactWhoseOutputRefHasNoStorageUri_NamesItWithoutThrowingANullReference() =>
        Assert.Equal(
            ["output: payload_ref: storage_uri must be present."],
            Assert.Throws<ContractViolationException>(EventSamples.NodeFact(EventSamples.ByRefOutput() with { PayloadRef = EventSamples.Ref() with { StorageUri = null! } }).Validate).Violations);

    [Fact]
    public void Validate_NodeFactWhoseOutputRefHasNoStorageUriAndABadHash_ReportsOnlyTheMissingUri() =>
        Assert.Equal(
            ["output: payload_ref: storage_uri must be present."],
            Assert.Throws<ContractViolationException>(EventSamples.NodeFact(EventSamples.ByRefOutput() with { PayloadRef = EventSamples.Ref() with { StorageUri = null!, ContentHash = "not-a-hash" } }).Validate).Violations);

    /// <summary>Every event projected from an accepted fact passes the publisher's own validation.</summary>
    [Fact]
    public void ProjectWellFormed_EveryAcceptedSampleFact_YieldsOnlyEventsThatValidate()
    {
        var projector = EventSamples.Projector(EventSamples.Options(true, EventSamples.Mapping()));
        RecordedFact[] accepted = [EventSamples.NodeFact(), EventSamples.NodeFact(EventSamples.InlineOutput()), EventSamples.StatusFact(), EventSamples.RegistryFact()];

        var events = accepted.SelectMany(fact => { Assert.Empty(RecordedFactRules.Violations(fact)); return projector.ProjectWellFormed(fact); }).ToList();

        Assert.NotEmpty(events);
        Assert.All(events, e => e.Validate());
    }

    [Fact]
    public void Validate_ExecutionFactWithoutDefinitionVersion_Throws() =>
        Assert.Equal(
            "an execution fact must carry definition_version of at least 1.",
            Assert.Single(Assert.Throws<ContractViolationException>((EventSamples.NodeFact() with { DefinitionVersion = null }).Validate).Violations));

    [Fact]
    public void Validate_ExecutionFactCarryingARegistryField_Throws() =>
        Assert.Equal(
            "an execution fact carries no registry record, transition or actor.",
            Assert.Single(Assert.Throws<ContractViolationException>((EventSamples.StatusFact() with { ActedBy = "oid-1" }).Validate).Violations));

    [Fact]
    public void Validate_RegistryFactWithoutRecordVersionTransitionOrActor_ListsEach()
    {
        var fact = EventSamples.RegistryFact() with { RecordId = "", RecordVersion = null, Transition = null, ActedBy = " " };

        Assert.Equal(
            [
                "a registry_lifecycle fact must name record_id.",
                "a registry_lifecycle fact must name record_version.",
                "a registry_lifecycle fact must carry transition.",
                "a registry_lifecycle fact must name acted_by (ADR-E8).",
            ],
            Assert.Throws<ContractViolationException>(fact.Validate).Violations);
    }

    [Theory]
    [MemberData(nameof(ExecutionReferences))]
    public void Validate_RegistryFactCarryingAnyExecutionReference_Throws(RecordedFact fact)
    {
        ArgumentNullException.ThrowIfNull(fact);

        Assert.Equal(
            "a registry_lifecycle fact carries no engagement, execution, definition, node, status or output.",
            Assert.Single(Assert.Throws<ContractViolationException>(fact.Validate).Violations));
    }

    /// <summary>A registry fact with each execution-side field set in turn.</summary>
    public static TheoryData<RecordedFact> ExecutionReferences()
    {
        var fact = EventSamples.RegistryFact();
        return new TheoryData<RecordedFact>(
            fact with { EngagementId = "eng-1" },
            fact with { ExecutionId = "run-7" },
            fact with { WorkflowId = "supplier-onboarding" },
            fact with { DefinitionVersion = 3 },
            fact with { DefinitionHash = "sha256:def3" },
            fact with { NodeId = "validate-upload" },
            fact with { Fact = "completed" },
            fact with { Status = ExecutionStatus.Completed },
            fact with { Output = EventSamples.InlineOutput() });
    }
}
