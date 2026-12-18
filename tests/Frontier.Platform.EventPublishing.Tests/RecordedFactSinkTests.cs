using Frontier.Platform.Workflow.Model;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Frontier.Platform.EventPublishing.Tests;

/// <summary>
/// The change-feed seam: one batch in, one publish out; a malformed fact skipped, logged and
/// dead-lettered (decided 2026-12-16); a publisher or dead-letter failure surfaced so the feed is not checkpointed.
/// </summary>
public sealed class RecordedFactSinkTests
{
    [Fact]
    public async Task AcceptAsync_Batch_PublishesEveryDerivedEventInFactOrder()
    {
        var publisher = new RecordingPublisher();

        await Sink(publisher).AcceptAsync([EventSamples.NodeFact(), EventSamples.StatusFact(), EventSamples.RegistryFact()], CancellationToken.None);

        var batch = Assert.Single(publisher.Batches);
        Assert.Equal(["supplier.upload.validated", "frontier.execution.completed", "frontier.registry.active"], batch.Select(e => e.EventType));
    }

    [Fact]
    public async Task AcceptAsync_Batch_LogsTheFactEventAndRejectedCountsAtDebug()
    {
        var logger = new CapturingLogger<RecordedFactSink>();
        var sink = new RecordedFactSink(EventSamples.Projector(EventSamples.Options()), new RecordingPublisher(), new RecordingDeadLetter(), logger);

        await sink.AcceptAsync([EventSamples.NodeFact(), EventSamples.StatusFact()], CancellationToken.None);

        var entry = Assert.Single(logger.Entries);
        Assert.Equal((LogLevel.Debug, "Projected 2 recorded facts into 2 platform events; dead-lettered 0"), entry);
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
    public async Task AcceptAsync_MalformedFactInTheBatch_IsSkippedAndTheRestPublish()
    {
        var publisher = new RecordingPublisher();

        await Sink(publisher).AcceptAsync([EventSamples.StatusFact(), EventSamples.NodeFact() with { NodeId = null }, EventSamples.RegistryFact()], CancellationToken.None);

        var batch = Assert.Single(publisher.Batches);
        Assert.Equal(["frontier.execution.completed", "frontier.registry.active"], batch.Select(e => e.EventType));
    }

    [Fact]
    public async Task AcceptAsync_MalformedFact_IsDeadLetteredWithItsViolations()
    {
        var deadLetter = new RecordingDeadLetter();
        var malformed = EventSamples.NodeFact() with { NodeId = null };

        await Sink(new RecordingPublisher(), deadLetter: deadLetter).AcceptAsync([EventSamples.StatusFact(), malformed], CancellationToken.None);

        var letter = Assert.Single(deadLetter.Letters);
        Assert.Same(malformed, letter.Fact);
        Assert.Equal(["a node_fact must name node_id."], letter.Violations);
    }

    [Fact]
    public async Task AcceptAsync_NodeFactWithAnInvalidOutputRef_IsDeadLetteredAndTheRestPublish()
    {
        var publisher = new RecordingPublisher();
        var deadLetter = new RecordingDeadLetter();
        var malformed = EventSamples.NodeFact(EventSamples.ByRefOutput() with { PayloadRef = EventSamples.Ref() with { ContentHash = "not-a-hash" } });

        await Sink(publisher, deadLetter: deadLetter).AcceptAsync([malformed, EventSamples.StatusFact()], CancellationToken.None);

        Assert.Same(malformed, Assert.Single(deadLetter.Letters).Fact);
        Assert.Equal(["frontier.execution.completed"], Assert.Single(publisher.Batches).Select(e => e.EventType));
    }

    [Theory]
    [MemberData(nameof(BrokenOutputs))]
    public async Task AcceptAsync_NodeFactWithABrokenOutput_IsDeadLetteredBeforeTheRealPublisher(TypedPayload output)
    {
        var sender = new RecordingSender();
        var deadLetter = new RecordingDeadLetter();
        var publisher = new EventGridPlatformEventPublisher(sender, Options.Create(EventSamples.Options()));
        var sink = new RecordedFactSink(EventSamples.Projector(EventSamples.Options(true, EventSamples.Mapping())), publisher, deadLetter, NullLogger<RecordedFactSink>.Instance);
        var broken = EventSamples.NodeFact(output);

        await sink.AcceptAsync([broken, EventSamples.StatusFact()], CancellationToken.None);

        Assert.Same(broken, Assert.Single(deadLetter.Letters).Fact);
        Assert.Equal(["frontier.execution.completed"], Assert.Single(sender.Requests).Select(e => e.Type));
    }

    [Fact]
    public async Task AcceptAsync_UnmappedNodeFactWithAMalformedOutput_IsDeadLetteredAndTheRestPublish()
    {
        var publisher = new RecordingPublisher();
        var deadLetter = new RecordingDeadLetter();
        var malformed = EventSamples.NodeFact(EventSamples.ByRefOutput() with { PayloadRef = EventSamples.Ref() with { ContentHash = "not-a-hash" } }) with { NodeId = "unmapped-node" };

        await Sink(publisher, deadLetter: deadLetter).AcceptAsync([malformed, EventSamples.StatusFact()], CancellationToken.None);

        Assert.Same(malformed, Assert.Single(deadLetter.Letters).Fact);
        Assert.Equal(["frontier.execution.completed"], Assert.Single(publisher.Batches).Select(e => e.EventType));
    }

    [Fact]
    public async Task AcceptAsync_StatusFactWithAMalformedOutput_IsDeadLettered()
    {
        var publisher = new RecordingPublisher();
        var deadLetter = new RecordingDeadLetter();
        var malformed = EventSamples.StatusFact() with { Output = EventSamples.ByRefOutput() with { PayloadRef = EventSamples.Ref() with { SizeBytes = 0 } } };

        await Sink(publisher, deadLetter: deadLetter).AcceptAsync([malformed], CancellationToken.None);

        Assert.Same(malformed, Assert.Single(deadLetter.Letters).Fact);
        Assert.Empty(publisher.Batches);
    }

    /// <summary>
    /// One output per defect the fact's output check rejects. Rows 1–6 would otherwise fail the event at publish
    /// (row 3 with a <see cref="NullReferenceException"/>). Rows 7–9 break the envelope's payload/payload_ref/facts
    /// exclusivity (row 9: neither payload nor ref) and row 10 has a blank schema_ref; the event carries neither the
    /// exclusivity nor the output's schema, so before this check rows 7–10 published.
    /// </summary>
    public static TheoryData<TypedPayload> BrokenOutputs()
    {
        var byRef = EventSamples.ByRefOutput();
        var reference = EventSamples.Ref();
        return new TheoryData<TypedPayload>(
            byRef with { PayloadRef = reference with { StorageUri = new Uri("https://frontierstaging.blob.core.windows.net/staging/rows.json?sig=x") } },
            byRef with { PayloadRef = reference with { StorageUri = new Uri("staging/rows.json", UriKind.Relative) } },
            byRef with { PayloadRef = reference with { StorageUri = null! } },
            byRef with { PayloadRef = reference with { ContentHash = "not-a-hash" } },
            byRef with { PayloadRef = reference with { ContentType = " " } },
            byRef with { PayloadRef = reference with { SizeBytes = 0 } },
            byRef with { Payload = EventSamples.InlineOutput().Payload },
            EventSamples.InlineOutput() with { Facts = byRef.Facts },
            new TypedPayload { SchemaRef = byRef.SchemaRef },
            byRef with { SchemaRef = " " });
    }

    [Fact]
    public async Task AcceptAsync_MalformedFact_IsLoggedAsAWarningNamingTheFactAndItsViolations()
    {
        var logger = new CapturingLogger<RecordedFactSink>();
        var sink = new RecordedFactSink(EventSamples.Projector(EventSamples.Options()), new RecordingPublisher(), new RecordingDeadLetter(), logger);

        await sink.AcceptAsync([EventSamples.NodeFact() with { NodeId = null }], CancellationToken.None);

        Assert.Equal(
            [
                (LogLevel.Warning, "Skipped malformed recorded fact snap-eng-1-run-7:9 (node_fact) and dead-lettered it: a node_fact must name node_id."),
                (LogLevel.Debug, "Projected 1 recorded facts into 0 platform events; dead-lettered 1"),
            ],
            logger.Entries);
    }

    [Fact]
    public async Task AcceptAsync_OnlyMalformedFacts_DoesNotCallThePublisher()
    {
        var publisher = new RecordingPublisher();

        await Sink(publisher).AcceptAsync([EventSamples.RegistryFact() with { ActedBy = null }], CancellationToken.None);

        Assert.Empty(publisher.Batches);
    }

    [Fact]
    public async Task AcceptAsync_DeadLetterFails_Throws_SoTheFactIsOfferedAgainAndNothingIsPublished()
    {
        var failure = new TimeoutException("dead-letter store unavailable");
        var publisher = new RecordingPublisher();

        var thrown = await Assert.ThrowsAsync<TimeoutException>(() => Sink(publisher, deadLetter: new RecordingDeadLetter(failure)).AcceptAsync([EventSamples.StatusFact(), EventSamples.NodeFact() with { Fact = null }], CancellationToken.None));

        Assert.Same(failure, thrown);
        Assert.Empty(publisher.Batches);
    }

    [Fact]
    public async Task AcceptAsync_NullBatch_Throws() =>
        await Assert.ThrowsAsync<ArgumentNullException>(() => Sink(new RecordingPublisher()).AcceptAsync(null!, CancellationToken.None));

    private static RecordedFactSink Sink(RecordingPublisher publisher, bool statusEvents = true, RecordingDeadLetter? deadLetter = null) =>
        new(EventSamples.Projector(EventSamples.Options(statusEvents)), publisher, deadLetter ?? new RecordingDeadLetter(), NullLogger<RecordedFactSink>.Instance);
}
