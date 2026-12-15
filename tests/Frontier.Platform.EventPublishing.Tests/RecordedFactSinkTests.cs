using Frontier.Platform.Abstractions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace Frontier.Platform.EventPublishing.Tests;

/// <summary>The change-feed seam: one batch in, one publish out, failures surfaced so the feed is not checkpointed.</summary>
public sealed class RecordedFactSinkTests
{
    [Fact]
    public async Task AcceptAsync_Batch_PublishesEveryDerivedEventInFactOrder()
    {
        var publisher = new RecordingPublisher();

        await Sink(publisher).AcceptAsync([EventSamples.NodeFact(), EventSamples.StatusFact()], CancellationToken.None);

        var batch = Assert.Single(publisher.Batches);
        Assert.Equal(["supplier.upload.validated", "frontier.execution.completed"], batch.Select(e => e.EventType));
    }

    [Fact]
    public async Task AcceptAsync_Batch_LogsTheFactAndEventCountsAtDebug()
    {
        var logger = new CapturingLogger<RecordedFactSink>();
        var sink = new RecordedFactSink(EventSamples.Projector(EventSamples.Options()), new RecordingPublisher(), logger);

        await sink.AcceptAsync([EventSamples.NodeFact(), EventSamples.StatusFact()], CancellationToken.None);

        var entry = Assert.Single(logger.Entries);
        Assert.Equal((LogLevel.Debug, "Projected 2 recorded facts into 2 platform events"), entry);
    }

    [Fact]
    public async Task AcceptAsync_NothingDerived_DoesNotCallThePublisher()
    {
        var publisher = new RecordingPublisher();

        await Sink(publisher, statusEvents: false).AcceptAsync([EventSamples.StatusFact()], CancellationToken.None);

        Assert.Empty(publisher.Batches);
    }

    [Fact]
    public async Task AcceptAsync_PublisherFails_Throws_SoTheFeedIsNotCheckpointed()
    {
        var failure = new TimeoutException("topic unavailable");

        var thrown = await Assert.ThrowsAsync<TimeoutException>(() => Sink(new RecordingPublisher(failure)).AcceptAsync([EventSamples.StatusFact()], CancellationToken.None));

        Assert.Same(failure, thrown);
    }

    [Fact]
    public async Task AcceptAsync_MalformedFactInTheBatch_ThrowsBeforePublishingAnything()
    {
        var publisher = new RecordingPublisher();

        await Assert.ThrowsAsync<ContractViolationException>(() => Sink(publisher).AcceptAsync([EventSamples.StatusFact(), EventSamples.NodeFact() with { NodeId = null }], CancellationToken.None));

        Assert.Empty(publisher.Batches);
    }

    [Fact]
    public async Task AcceptAsync_NullBatch_Throws() =>
        await Assert.ThrowsAsync<ArgumentNullException>(() => Sink(new RecordingPublisher()).AcceptAsync(null!, CancellationToken.None));

    private static RecordedFactSink Sink(RecordingPublisher publisher, bool statusEvents = true) =>
        new(EventSamples.Projector(EventSamples.Options(statusEvents)), publisher, NullLogger<RecordedFactSink>.Instance);
}
