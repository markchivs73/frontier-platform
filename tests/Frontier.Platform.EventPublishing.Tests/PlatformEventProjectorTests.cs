using Frontier.Platform.Abstractions;
using Frontier.Platform.Workflow.Model;

namespace Frontier.Platform.EventPublishing.Tests;

/// <summary>The two event classes (ADR-E17 decision 3), derived from recorded facts and nothing else.</summary>
public sealed class PlatformEventProjectorTests
{
    [Fact]
    public void Project_StatusFactWithStatusEventsOff_YieldsNothing() =>
        Assert.Empty(EventSamples.Projector(EventSamples.Options(statusEvents: false)).Project(EventSamples.StatusFact()));

    [Fact]
    public void Project_StatusFactWithStatusEventsOn_PassesTheStatusThrough()
    {
        var platformEvent = Assert.Single(EventSamples.Projector(EventSamples.Options()).Project(EventSamples.StatusFact()));

        Assert.Equal("frontier.execution.completed", platformEvent.EventType);
        Assert.Equal(PlatformEventClass.WorkflowStatus, platformEvent.EventClass);
        Assert.Equal(EventSamples.RecordedAt, platformEvent.OccurredAtUtc);
        Assert.Null(platformEvent.Facts);
    }

    [Fact]
    public void Project_StatusEvent_CarriesProvenanceBackToTheRecord()
    {
        var provenance = Assert.Single(EventSamples.Projector(EventSamples.Options()).Project(EventSamples.StatusFact())).Provenance;

        Assert.Equal(("run-7", "supplier-onboarding", 3, "sha256:def3", "snap-eng-1-run-7:12"), (provenance.ExecutionId, provenance.WorkflowId, provenance.DefinitionVersion, provenance.DefinitionHash, provenance.FactId));
    }

    [Fact]
    public void Project_UnmappedNodeFact_YieldsNothing() =>
        Assert.Empty(EventSamples.Projector(EventSamples.Options()).Project(EventSamples.NodeFact() with { Fact = "started" }));

    [Fact]
    public void Project_MappedByRefNodeFact_CarriesProjectedFactsAndTheRefOnly()
    {
        var platformEvent = Assert.Single(EventSamples.Projector(EventSamples.Options()).Project(EventSamples.NodeFact()));

        Assert.Equal("supplier.upload.validated", platformEvent.EventType);
        Assert.Equal("events/supplier-upload-validated/1.0", platformEvent.Facts!.SchemaRef);
        Assert.Equal("""{"rejected_count":3,"rows":4812}""", platformEvent.Facts.Payload!.Value.GetRawText());
        Assert.Equal(EventSamples.Ref(), platformEvent.PayloadRef);
    }

    [Fact]
    public void Project_MappedInlineNodeFact_CarriesNoRef()
    {
        var mapping = EventSamples.Mapping();
        mapping.Fields["category"] = "category";

        var platformEvent = Assert.Single(EventSamples.Projector(EventSamples.Options(true, mapping)).Project(EventSamples.NodeFact(EventSamples.InlineOutput())));

        Assert.Null(platformEvent.PayloadRef);
        Assert.Equal("""{"category":"product_upload"}""", platformEvent.Facts!.Payload!.Value.GetRawText());
    }

    [Fact]
    public void Project_MappedGateDecisionFact_YieldsTheApprovalOutcomeEvent()
    {
        var mapping = new BusinessEventMapping
        {
            WorkflowId = "supplier-onboarding",
            NodeId = "approve-supplier",
            Fact = "approved",
            EventName = "supplier.approved",
            SchemaRef = "events/supplier-approved/1.0",
        };
        mapping.Fields["decided_by_role"] = "role";
        var gateFact = EventSamples.NodeFact(new TypedPayload { SchemaRef = "schemas/gate-decision/1.0", Payload = EventSamples.Json("""{"decision":"approved","role":"supplier_manager"}""") }) with { NodeId = "approve-supplier", Fact = "approved" };

        var platformEvent = Assert.Single(EventSamples.Projector(EventSamples.Options(false, mapping)).Project(gateFact));

        Assert.Equal(("supplier.approved", PlatformEventClass.Business, "approve-supplier"), (platformEvent.EventType, platformEvent.EventClass, platformEvent.Provenance.NodeId));
        Assert.Equal("""{"decided_by_role":"supplier_manager"}""", platformEvent.Facts!.Payload!.Value.GetRawText());
    }

    [Fact]
    public void Project_MappingWhoseFieldsResolveToNothing_StillPublishesWithoutFacts()
    {
        var platformEvent = Assert.Single(EventSamples.Projector(EventSamples.Options()).Project(EventSamples.NodeFact(EventSamples.InlineOutput())));

        Assert.Null(platformEvent.Facts);
        platformEvent.Validate();
    }

    [Fact]
    public void Project_MappedNodeFactWithoutOutput_CarriesNeitherFactsNorRef()
    {
        var platformEvent = Assert.Single(EventSamples.Projector(EventSamples.Options()).Project(EventSamples.NodeFact() with { Output = null }));

        Assert.Null(platformEvent.Facts);
        Assert.Null(platformEvent.PayloadRef);
    }

    [Fact]
    public void Project_FactMappedToTwoEvents_YieldsBothWithDistinctIds()
    {
        var events = EventSamples.Projector(EventSamples.Options(true, EventSamples.Mapping(), EventSamples.Mapping("supplier.upload.counted"))).Project(EventSamples.NodeFact());

        Assert.Equal(2, events.Count);
        Assert.NotEqual(events[0].EventId, events[1].EventId);
    }

    [Fact]
    public void Project_SameFactTwice_IsByteIdentical() =>
        Assert.Equal(
            Serialization.CanonicalProfile.SerializeCanonical(PlatformEventContractTests.BusinessEvent()),
            Serialization.CanonicalProfile.SerializeCanonical(PlatformEventContractTests.BusinessEvent()));

    [Fact]
    public void Project_MalformedFact_ThrowsContractViolation() =>
        Assert.Throws<ContractViolationException>(() => EventSamples.Projector(EventSamples.Options()).Project(EventSamples.NodeFact() with { NodeId = null }));

    [Fact]
    public void Project_RegistryFactWithRegistryEventsOff_YieldsNothing() =>
        Assert.Empty(EventSamples.Projector(EventSamples.Options(statusEvents: true, registryEvents: false)).Project(EventSamples.RegistryFact()));

    [Fact]
    public void Project_RegistryFact_PassesTheTransitionThroughAsARegistryEvent()
    {
        var platformEvent = Assert.Single(EventSamples.Projector(EventSamples.Options()).Project(EventSamples.RegistryFact()));

        Assert.Equal(("frontier.registry.active", PlatformEventClass.RegistryLifecycle), (platformEvent.EventType, platformEvent.EventClass));
        Assert.Equal(EventSamples.RecordedAt, platformEvent.OccurredAtUtc);
        Assert.Null(platformEvent.EngagementId);
        Assert.Null(platformEvent.Status);
    }

    [Fact]
    public void Project_RegistryEvent_CarriesTheRecordTransitionAndActorAndNoExecutionReference()
    {
        var provenance = Assert.Single(EventSamples.Projector(EventSamples.Options()).Project(EventSamples.RegistryFact())).Provenance;

        Assert.Equal(("io.frontier.demo/triage-agent", "1.0", RegistryTransition.Active, "4b8f0c2e-7d1a-4e5b-9c3f-2a6d8e1f0b7c"), (provenance.RecordId, provenance.RecordVersion, provenance.Transition, provenance.ActedBy));
        Assert.Equal<object?>([null, null, null, null, null], [provenance.ExecutionId, provenance.WorkflowId, provenance.DefinitionVersion, provenance.DefinitionHash, provenance.NodeId]);
    }

    [Theory]
    [InlineData("registered", "frontier.registry.registered")]
    [InlineData("active", "frontier.registry.active")]
    [InlineData("retired", "frontier.registry.retired")]
    public void Project_EachRegistryTransition_NamesItsEventType(string transition, string eventType) =>
        Assert.Equal(eventType, Assert.Single(EventSamples.Projector(EventSamples.Options()).Project(EventSamples.RegistryFact() with { Transition = RegistryTransition.FromName(transition) })).EventType);

    [Fact]
    public void Project_RegistryFactActedOnBySystem_IsAcceptedAndCarriesTheSystemActor()
    {
        var platformEvent = Assert.Single(EventSamples.Projector(EventSamples.Options()).Project(EventSamples.RegistryFact() with { ActedBy = "system:registry-sync" }));

        Assert.Equal("system:registry-sync", platformEvent.Provenance.ActedBy);
        platformEvent.Validate();
    }

    [Fact]
    public void ProjectWellFormed_ValidatedFact_YieldsTheSameEventsAsProject()
    {
        var projector = EventSamples.Projector(EventSamples.Options());

        Assert.Equal(
            Serialization.CanonicalProfile.SerializeCanonical(Assert.Single(projector.Project(EventSamples.RegistryFact()))),
            Serialization.CanonicalProfile.SerializeCanonical(Assert.Single(projector.ProjectWellFormed(EventSamples.RegistryFact()))));
    }
}
