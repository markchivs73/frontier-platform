using Frontier.Platform.Abstractions;
using Frontier.Platform.Serialization;
using Microsoft.Extensions.Options;

namespace Frontier.Platform.EventPublishing.Tests;

/// <summary>The default adapter (TD-15), over a fake sender — no Azure call is made anywhere in this suite.</summary>
public sealed class EventGridPublisherTests
{
    [Fact]
    public async Task PublishAsync_Batch_SendsOneCloudEventPerPlatformEvent()
    {
        var sender = new RecordingSender();

        await Publisher(sender).PublishAsync([PlatformEventContractTests.BusinessEvent(), PlatformEventContractTests.StatusEvent()], CancellationToken.None);

        var request = Assert.Single(sender.Requests);
        Assert.Equal(["supplier.upload.validated", "frontier.execution.completed"], request.Select(e => e.Type));
        Assert.All(request, e => Assert.Equal("/frontier/test", e.Source));
    }

    [Fact]
    public async Task PublishAsync_InvalidEvent_ThrowsAndSendsNothing()
    {
        var sender = new RecordingSender();
        var invalid = PlatformEventContractTests.StatusEvent() with { Status = null };

        await Assert.ThrowsAsync<ContractViolationException>(() => Publisher(sender).PublishAsync([PlatformEventContractTests.BusinessEvent(), invalid], CancellationToken.None));

        Assert.Empty(sender.Requests);
    }

    [Fact]
    public async Task PublishAsync_NullBatch_Throws() =>
        await Assert.ThrowsAsync<ArgumentNullException>(() => Publisher(new RecordingSender()).PublishAsync(null!, CancellationToken.None));

    [Fact]
    public void Map_BusinessEvent_CarriesIdTimeSubjectAndCanonicalBytes()
    {
        var platformEvent = PlatformEventContractTests.BusinessEvent();

        var cloudEvent = CloudEventMapper.Map(platformEvent, "/frontier/test");

        Assert.Equal(platformEvent.EventId, cloudEvent.Id);
        Assert.Equal("engagements/eng-1/executions/run-7/nodes/validate-upload", cloudEvent.Subject);
        Assert.Equal(new DateTimeOffset(EventSamples.RecordedAt, TimeSpan.Zero), cloudEvent.Time);
        Assert.Equal(CanonicalProfile.SerializeCanonical(platformEvent), cloudEvent.Data.ToArray());
    }

    [Fact]
    public void Subject_StatusEvent_StopsAtTheExecution() =>
        Assert.Equal("engagements/eng-1/executions/run-7", CloudEventMapper.Subject(PlatformEventContractTests.StatusEvent()));

    [Fact]
    public void Subject_RegistryEvent_NamesTheRecordVersionNotAnExecution() =>
        Assert.Equal("registry/io.frontier.demo/triage-agent/versions/1.0", CloudEventMapper.Subject(PlatformEventContractTests.RegistryEvent()));

    private static EventGridPlatformEventPublisher Publisher(RecordingSender sender) =>
        new(sender, Options.Create(EventSamples.Options()));
}
