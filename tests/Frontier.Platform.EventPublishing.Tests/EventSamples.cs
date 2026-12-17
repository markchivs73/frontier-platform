using System.Text.Json;
using Frontier.Platform.Abstractions;
using Frontier.Platform.Workflow.Model;

namespace Frontier.Platform.EventPublishing.Tests;

/// <summary>Builders for the recorded facts, mappings and events the suite projects and asserts on.</summary>
internal static class EventSamples
{
    /// <summary>The recorded time every sample carries.</summary>
    public static readonly DateTime RecordedAt = new(2026, 12, 15, 9, 30, 0, 125, DateTimeKind.Utc);

    /// <summary>A completed-execution status fact.</summary>
    public static RecordedFact StatusFact() => new()
    {
        FactId = "snap-eng-1-run-7:12",
        Kind = RecordedFactKind.ExecutionStatus,
        EngagementId = "eng-1",
        OccurredAtUtc = RecordedAt,
        ExecutionId = "run-7",
        WorkflowId = "supplier-onboarding",
        DefinitionVersion = 3,
        DefinitionHash = "sha256:def3",
        Status = ExecutionStatus.Completed,
    };

    /// <summary>A node fact whose output is staged by ref with facts beside it.</summary>
    public static RecordedFact NodeFact(TypedPayload? output = null) => StatusFact() with
    {
        FactId = "snap-eng-1-run-7:9",
        Kind = RecordedFactKind.NodeFact,
        Status = null,
        NodeId = "validate-upload",
        Fact = "completed",
        Output = output ?? ByRefOutput(),
    };

    /// <summary>An agent record version that became active, as the registry recorded it: no execution references.</summary>
    public static RecordedFact RegistryFact() => new()
    {
        FactId = "registry-event-io.frontier.demo/triage-agent:1.0:2",
        Kind = RecordedFactKind.RegistryLifecycle,
        OccurredAtUtc = RecordedAt,
        RecordId = "io.frontier.demo/triage-agent",
        RecordVersion = "1.0",
        Transition = RegistryTransition.Active,
        ActedBy = "4b8f0c2e-7d1a-4e5b-9c3f-2a6d8e1f0b7c",
    };

    /// <summary>A by-ref output envelope: a staged batch with small facts beside it.</summary>
    public static TypedPayload ByRefOutput() => new()
    {
        SchemaRef = "schemas/record-batch/1.0",
        PayloadRef = Ref(),
        Facts = Json("""{"row_count":4812,"rejected":{"count":3,"reason":"missing_sku"}}"""),
    };

    /// <summary>An inline output envelope.</summary>
    public static TypedPayload InlineOutput() => new()
    {
        SchemaRef = "schemas/classification-result/1.0",
        Payload = Json("""{"category":"product_upload","confidence":0.97}"""),
    };

    /// <summary>A well-formed staged ref.</summary>
    public static PayloadRef Ref() => new()
    {
        StorageUri = new Uri("https://frontierstaging.blob.core.windows.net/staging/SUB-001/extract/rows.json"),
        ContentHash = "b5bb9d8014a0f9b1d61e21e796d78dccdf1352f23cd32812f4850b878ae4944c",
        ContentType = "application/json",
        SizeBytes = 7340032,
    };

    /// <summary>A mapping for <see cref="NodeFact"/> projecting two renamed fields.</summary>
    public static BusinessEventMapping Mapping(string eventName = "supplier.upload.validated")
    {
        var mapping = new BusinessEventMapping
        {
            WorkflowId = "supplier-onboarding",
            NodeId = "validate-upload",
            Fact = "completed",
            EventName = eventName,
            SchemaRef = "events/supplier-upload-validated/1.0",
        };
        mapping.Fields["rows"] = "row_count";
        mapping.Fields["rejected_count"] = "rejected.count";
        return mapping;
    }

    /// <summary>Valid options: status and registry events on, one mapping, a topic and a source.</summary>
    public static EventPublishingOptions Options(bool statusEvents = true, params BusinessEventMapping[] mappings) =>
        Options(statusEvents, registryEvents: true, mappings);

    /// <summary>Valid options with both pass-through switches chosen.</summary>
    public static EventPublishingOptions Options(bool statusEvents, bool registryEvents, params BusinessEventMapping[] mappings)
    {
        var options = new EventPublishingOptions
        {
            PublishWorkflowStatusEvents = statusEvents,
            PublishRegistryLifecycleEvents = registryEvents,
            EventGridTopicEndpoint = "https://frontier-events.westeurope-1.eventgrid.azure.net/api/events",
            EventSource = "/frontier/test",
        };

        foreach (var mapping in mappings.Length == 0 ? [Mapping()] : mappings)
        {
            options.BusinessEvents.Add(mapping);
        }

        return options;
    }

    /// <summary>The projector over <paramref name="options"/>.</summary>
    public static PlatformEventProjector Projector(EventPublishingOptions options) =>
        new(Microsoft.Extensions.Options.Options.Create(options));

    /// <summary>Parses <paramref name="json"/> into a detached element.</summary>
    public static JsonElement Json(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
}
