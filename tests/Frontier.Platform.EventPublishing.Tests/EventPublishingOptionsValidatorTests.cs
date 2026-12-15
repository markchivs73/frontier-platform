using Microsoft.Extensions.Configuration;

namespace Frontier.Platform.EventPublishing.Tests;

/// <summary>Options with teeth (doc 12 §4): a bad mapping or adapter setting fails the host at boot.</summary>
public sealed class EventPublishingOptionsValidatorTests
{
    private readonly EventPublishingOptionsValidator validator = new();

    [Fact]
    public void Validate_SampleOptions_Succeeds() =>
        Assert.True(validator.Validate(null, EventSamples.Options()).Succeeded);

    [Fact]
    public void Validate_NoMappings_Succeeds()
    {
        var options = new EventPublishingOptions { EventGridTopicEndpoint = "https://topic.example/api/events", EventSource = "/frontier/test" };

        Assert.True(validator.Validate(null, options).Succeeded);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not a uri")]
    [InlineData("http://topic.example/api/events")]
    public void Validate_TopicNotAbsoluteHttps_Fails(string? endpoint)
    {
        var options = new EventPublishingOptions { EventGridTopicEndpoint = endpoint, EventSource = "/frontier/test" };

        Assert.Contains("EventPublishing:EventGridTopicEndpoint must be an absolute https address.", validator.Validate(null, options).Failures!);
    }

    [Fact]
    public void Validate_MissingSource_Fails()
    {
        var options = new EventPublishingOptions { EventGridTopicEndpoint = "https://topic.example/api/events" };

        Assert.Equal(["EventPublishing:EventSource must not be empty."], validator.Validate(null, options).Failures!);
    }

    [Fact]
    public void Validate_EmptyMappingEntry_ListsEveryNameAndSchemaFailure()
    {
        var failures = validator.Validate(null, EventSamples.Options(true, new BusinessEventMapping())).Failures!.ToList();

        Assert.Equal(5, failures.Count);
        Assert.All(failures, f => Assert.StartsWith("EventPublishing:BusinessEvents:0:", f, StringComparison.Ordinal));
    }

    [Fact]
    public void Validate_ReservedEventName_Fails()
    {
        var failure = Assert.Single(validator.Validate(null, EventSamples.Options(true, EventSamples.Mapping("frontier.execution.completed"))).Failures!);

        Assert.Contains("reserved 'frontier.' prefix", failure, StringComparison.Ordinal);
    }

    [Fact]
    public void Validate_ConditionalSourceExpression_FailsAsNotAProjection()
    {
        var mapping = EventSamples.Mapping();
        mapping.Fields["outcome"] = "status == 'rejected' ? reason : null";

        var failure = Assert.Single(validator.Validate(null, EventSamples.Options(true, mapping)).Failures!);

        Assert.Contains("renames and projections only", failure, StringComparison.Ordinal);
    }

    [Fact]
    public void Validate_BadFieldName_Fails()
    {
        var mapping = EventSamples.Mapping();
        mapping.Fields["Rows Total"] = "row_count";

        Assert.Equal(["EventPublishing:BusinessEvents:0:Fields:Rows Total must be a snake_case field name."], validator.Validate(null, EventSamples.Options(true, mapping)).Failures!);
    }

    [Fact]
    public void Validate_DuplicateMapping_Fails()
    {
        var failure = Assert.Single(validator.Validate(null, EventSamples.Options(true, EventSamples.Mapping(), EventSamples.Mapping())).Failures!);

        Assert.Contains("more than once", failure, StringComparison.Ordinal);
    }

    [Fact]
    public void Validate_SameFactToTwoEventNames_Succeeds() =>
        Assert.True(validator.Validate(null, EventSamples.Options(true, EventSamples.Mapping(), EventSamples.Mapping("supplier.upload.counted"))).Succeeded);

    [Fact]
    public void Bind_FromConfiguration_FillsTheReadOnlyCollections()
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["EventPublishing:PublishWorkflowStatusEvents"] = "true",
            ["EventPublishing:BusinessEvents:0:WorkflowId"] = "supplier-onboarding",
            ["EventPublishing:BusinessEvents:0:EventName"] = "supplier.upload.validated",
            ["EventPublishing:BusinessEvents:0:Fields:rows"] = "row_count",
        }).Build();

        var options = configuration.GetSection(EventPublishingOptions.SectionName).Get<EventPublishingOptions>()!;

        Assert.True(options.PublishWorkflowStatusEvents);
        Assert.Equal("row_count", Assert.Single(options.BusinessEvents).Fields["rows"]);
    }
}
