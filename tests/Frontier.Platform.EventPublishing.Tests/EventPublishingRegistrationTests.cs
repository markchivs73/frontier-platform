using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Frontier.Platform.EventPublishing.Tests;

/// <summary>The registration extension: the seam, the default adapter unless replaced, and validated options.</summary>
public sealed class EventPublishingRegistrationTests
{
    [Fact]
    public void AddFrontierEventPublishing_RegistersTheEventGridAdapterByDefault()
    {
        var services = new ServiceCollection().AddFrontierEventPublishing(Configuration(Valid()));

        var descriptor = Assert.Single(services, d => d.ServiceType == typeof(IPlatformEventPublisher));
        Assert.Equal(typeof(EventGridPlatformEventPublisher), descriptor.ImplementationType);
    }

    [Fact]
    public void AddFrontierEventPublishing_ResolvesTheSinkOverAFakeSender()
    {
        var services = new ServiceCollection().AddSingleton(typeof(ILogger<>), typeof(NullLogger<>)).AddSingleton<IEventGridSender, RecordingSender>().AddSingleton<IRecordedFactDeadLetter, RecordingDeadLetter>();

        using var provider = services.AddFrontierEventPublishing(Configuration(Valid())).BuildServiceProvider();

        Assert.IsType<RecordedFactSink>(provider.GetRequiredService<IRecordedFactSink>());
        Assert.IsType<EventGridPlatformEventPublisher>(provider.GetRequiredService<IPlatformEventPublisher>());
    }

    [Fact]
    public void AddFrontierEventPublishing_NoDeadLetterRegistered_TheSinkDoesNotResolve()
    {
        var services = new ServiceCollection().AddSingleton(typeof(ILogger<>), typeof(NullLogger<>)).AddSingleton<IEventGridSender, RecordingSender>();

        using var provider = services.AddFrontierEventPublishing(Configuration(Valid())).BuildServiceProvider();

        var thrown = Assert.Throws<InvalidOperationException>(provider.GetRequiredService<IRecordedFactSink>);
        Assert.Contains(nameof(IRecordedFactDeadLetter), thrown.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AddFrontierEventPublishing_RegistryEventsUnset_AreOff()
    {
        using var provider = new ServiceCollection().AddFrontierEventPublishing(Configuration(Valid())).BuildServiceProvider();

        Assert.False(provider.GetRequiredService<IOptions<EventPublishingOptions>>().Value.PublishRegistryLifecycleEvents);
    }

    [Fact]
    public void AddFrontierEventPublishing_ConsumerPublisherRegisteredFirst_Wins()
    {
        var consumerPublisher = new RecordingPublisher();
        var services = new ServiceCollection().AddSingleton(typeof(ILogger<>), typeof(NullLogger<>)).AddSingleton<IPlatformEventPublisher>(consumerPublisher);

        using var provider = services.AddFrontierEventPublishing(Configuration(Valid())).BuildServiceProvider();

        Assert.Same(consumerPublisher, provider.GetRequiredService<IPlatformEventPublisher>());
    }

    [Fact]
    public void AddFrontierEventPublishing_InvalidMapping_FailsOptionsValidation()
    {
        var settings = Valid();
        settings["EventPublishing:BusinessEvents:0:EventName"] = "frontier.execution.completed";

        using var provider = new ServiceCollection().AddFrontierEventPublishing(Configuration(settings)).BuildServiceProvider();

        Assert.Throws<OptionsValidationException>(() => provider.GetRequiredService<IOptions<EventPublishingOptions>>().Value);
    }

    [Fact]
    public void AddFrontierEventPublishing_InvalidMapping_FailsTheStartupValidatorTheHostRunsAtStart()
    {
        var settings = Valid();
        settings["EventPublishing:BusinessEvents:0:SchemaRef"] = "not-a-schema-ref";

        using var provider = new ServiceCollection().AddFrontierEventPublishing(Configuration(settings)).BuildServiceProvider();

        // IStartupValidator is what ValidateOnStart registers and what the generic host invokes in StartAsync.
        Assert.Throws<OptionsValidationException>(() => provider.GetRequiredService<IStartupValidator>().Validate());
    }

    [Fact]
    public void AddFrontierEventPublishing_ValidMapping_PassesTheStartupValidator()
    {
        using var provider = new ServiceCollection().AddFrontierEventPublishing(Configuration(Valid())).BuildServiceProvider();

        provider.GetRequiredService<IStartupValidator>().Validate();
        Assert.Equal("/frontier/test", provider.GetRequiredService<IOptions<EventPublishingOptions>>().Value.EventSource);
    }

    [Fact]
    public void AddFrontierEventPublishing_StatusEventsUnset_AreOff()
    {
        using var provider = new ServiceCollection().AddFrontierEventPublishing(Configuration(Valid())).BuildServiceProvider();

        Assert.False(provider.GetRequiredService<IOptions<EventPublishingOptions>>().Value.PublishWorkflowStatusEvents);
    }

    [Fact]
    public void AddFrontierEventPublishing_NullConfiguration_Throws() =>
        Assert.Throws<ArgumentNullException>(() => new ServiceCollection().AddFrontierEventPublishing(null!));

    private static Dictionary<string, string?> Valid() => new()
    {
        ["EventPublishing:EventGridTopicEndpoint"] = "https://frontier-events.westeurope-1.eventgrid.azure.net/api/events",
        ["EventPublishing:EventSource"] = "/frontier/test",
        ["EventPublishing:BusinessEvents:0:WorkflowId"] = "supplier-onboarding",
        ["EventPublishing:BusinessEvents:0:NodeId"] = "validate-upload",
        ["EventPublishing:BusinessEvents:0:Fact"] = "completed",
        ["EventPublishing:BusinessEvents:0:EventName"] = "supplier.upload.validated",
        ["EventPublishing:BusinessEvents:0:SchemaRef"] = "events/supplier-upload-validated/1.0",
        ["EventPublishing:BusinessEvents:0:Fields:rows"] = "row_count",
    };

    private static IConfiguration Configuration(Dictionary<string, string?> settings) =>
        new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
}
