using Frontier.Platform.Abstractions;
using Frontier.Platform.Workflow.Model;

namespace Frontier.Platform.EventPublishing.Tests;

/// <summary>The contract rules <see cref="PlatformEvent.Validate"/> enforces (ADR-E17 decision 4).</summary>
public sealed class PlatformEventValidateTests
{
    [Fact]
    public void Validate_ProjectedEvents_Pass()
    {
        PlatformEventContractTests.StatusEvent().Validate();
        PlatformEventContractTests.BusinessEvent().Validate();
        PlatformEventContractTests.RegistryEvent().Validate();
    }

    [Fact]
    public void Validate_BrokenEnvelope_ListsEveryIdentityViolation()
    {
        var broken = PlatformEventContractTests.StatusEvent() with
        {
            EventId = "not-a-hash",
            EventType = " ",
            EngagementId = "",
            OccurredAtUtc = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Local),
        };

        var violations = Assert.Throws<ContractViolationException>(broken.Validate).Violations;

        Assert.Equal(4, violations.Count);
        Assert.Contains(violations, v => v.StartsWith("event_id", StringComparison.Ordinal));
        Assert.Contains(violations, v => v.StartsWith("occurred_at_utc", StringComparison.Ordinal));
    }

    [Fact]
    public void Validate_BrokenProvenance_ListsEveryBackReferenceViolation()
    {
        var broken = PlatformEventContractTests.StatusEvent() with
        {
            Provenance = new PlatformEventProvenance { ExecutionId = "", WorkflowId = "", DefinitionVersion = 0, DefinitionHash = "", FactId = "" },
        };

        var violations = Assert.Throws<ContractViolationException>(broken.Validate).Violations;

        Assert.Equal(5, violations.Count);
        Assert.All(violations, v => Assert.StartsWith("provenance.", v, StringComparison.Ordinal));
    }

    [Fact]
    public void Validate_StatusEventWithoutStatus_Throws() =>
        AssertSingleViolation(PlatformEventContractTests.StatusEvent() with { Status = null }, "a workflow_status event must carry status.");

    [Fact]
    public void Validate_StatusEventCarryingARef_Throws() =>
        AssertSingleViolation(PlatformEventContractTests.StatusEvent() with { PayloadRef = EventSamples.Ref() }, "a workflow_status event carries no facts or payload_ref.");

    [Fact]
    public void Validate_StatusEventCarryingFacts_Throws() =>
        AssertSingleViolation(PlatformEventContractTests.StatusEvent() with { Facts = EventSamples.InlineOutput() }, "a workflow_status event carries no facts or payload_ref.");

    [Fact]
    public void Validate_BusinessEventWithStatus_Throws() =>
        AssertSingleViolation(PlatformEventContractTests.BusinessEvent() with { Status = ExecutionStatus.Running }, "a business event carries no status.");

    [Fact]
    public void Validate_BusinessEventWithoutNode_Throws()
    {
        var business = PlatformEventContractTests.BusinessEvent();

        AssertSingleViolation(business with { Provenance = business.Provenance with { NodeId = null } }, "a business event must name provenance.node_id.");
    }

    [Fact]
    public void Validate_BusinessFactsByRef_Throws() =>
        AssertSingleViolation(PlatformEventContractTests.BusinessEvent() with { Facts = EventSamples.ByRefOutput() }, "facts must be inline; a staged ref rides in payload_ref.");

    [Fact]
    public void Validate_InvalidNestedRef_PrefixesItsViolations()
    {
        var withSas = EventSamples.Ref() with { StorageUri = new Uri("https://frontierstaging.blob.core.windows.net/staging/x.json?sig=secret") };

        var violation = Assert.Single(Assert.Throws<ContractViolationException>((PlatformEventContractTests.BusinessEvent() with { PayloadRef = withSas }).Validate).Violations);

        Assert.StartsWith("payload_ref: storage_uri must not carry a query string", violation, StringComparison.Ordinal);
    }

    [Fact]
    public void Validate_InvalidNestedFacts_PrefixesItsViolations()
    {
        var facts = new TypedPayload { SchemaRef = "", Payload = EventSamples.Json("{}") };

        var violation = Assert.Single(Assert.Throws<ContractViolationException>((PlatformEventContractTests.BusinessEvent() with { Facts = facts }).Validate).Violations);

        Assert.Equal("facts: schema_ref must not be empty.", violation);
    }

    [Fact]
    public void Validate_StatusEventWithoutDefinitionVersion_Throws()
    {
        var status = PlatformEventContractTests.StatusEvent();

        AssertSingleViolation(status with { Provenance = status.Provenance with { DefinitionVersion = null } }, "provenance.definition_version must be at least 1.");
    }

    [Fact]
    public void Validate_ExecutionEventWithRegistryProvenance_Throws()
    {
        var status = PlatformEventContractTests.StatusEvent();

        AssertSingleViolation(status with { Provenance = status.Provenance with { RecordId = "io.frontier.demo/triage-agent" } }, "provenance of an execution event carries no registry record, transition or actor.");
    }

    [Fact]
    public void Validate_RegistryEventWithAnEngagement_Throws() =>
        AssertSingleViolation(PlatformEventContractTests.RegistryEvent() with { EngagementId = "eng-1" }, "a registry_lifecycle event carries no engagement_id.");

    [Fact]
    public void Validate_RegistryEventWithoutItsRecordBackReferences_ListsEach()
    {
        var registry = PlatformEventContractTests.RegistryEvent();
        var broken = registry with { Provenance = registry.Provenance with { RecordId = "", RecordVersion = null, Transition = null, ActedBy = null } };

        var violations = Assert.Throws<ContractViolationException>(broken.Validate).Violations;

        Assert.Equal(["provenance.record_id must not be empty.", "provenance.record_version must not be empty.", "provenance.transition must be present.", "provenance.acted_by must not be empty."], violations);
    }

    [Fact]
    public void Validate_RegistryEventWithExecutionProvenance_Throws()
    {
        var registry = PlatformEventContractTests.RegistryEvent();

        AssertSingleViolation(registry with { Provenance = registry.Provenance with { ExecutionId = "run-7" } }, "provenance of a registry_lifecycle event carries no execution, workflow, definition or node.");
    }

    [Fact]
    public void Validate_RegistryEventCarryingStatusFactsOrRef_Throws()
    {
        const string Expected = "a registry_lifecycle event carries no status, facts or payload_ref.";
        var registry = PlatformEventContractTests.RegistryEvent();

        AssertSingleViolation(registry with { Status = ExecutionStatus.Completed }, Expected);
        AssertSingleViolation(registry with { Facts = EventSamples.InlineOutput() }, Expected);
        AssertSingleViolation(registry with { PayloadRef = EventSamples.Ref() }, Expected);
    }

    private static void AssertSingleViolation(PlatformEvent platformEvent, string expected) =>
        Assert.Equal(expected, Assert.Single(Assert.Throws<ContractViolationException>(platformEvent.Validate).Violations));
}
