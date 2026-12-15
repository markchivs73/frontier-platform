using Frontier.Platform.Abstractions;
using Frontier.Platform.Serialization;
using Frontier.TestSupport;

namespace Frontier.Platform.EventPublishing.Tests;

/// <summary>
/// ADR-E17 decision 4: events are contracts — canonical profile, <c>schema_version</c>, byte-stable
/// across cultures, pinned by golden files, round-tripping unchanged.
/// </summary>
public sealed class PlatformEventContractTests
{
    [Fact]
    public void StatusEvent_SerializesStablyAndRoundTrips() =>
        ContractRoundTripAssertions.AssertStableAndRoundTrips(StatusEvent(), "platform_event_status.json");

    [Fact]
    public void BusinessEvent_SerializesStablyAndRoundTrips() =>
        ContractRoundTripAssertions.AssertStableAndRoundTrips(BusinessEvent(), "platform_event_business.json");

    [Fact]
    public void Serialize_StatusEvent_OmitsAbsentFactsAndRef()
    {
        var json = System.Text.Encoding.UTF8.GetString(CanonicalProfile.SerializeCanonical(StatusEvent()));

        Assert.DoesNotContain("\"facts\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\"payload_ref\"", json, StringComparison.Ordinal);
        Assert.StartsWith("{\"schema_version\":\"1.0\",", json, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("workflow_status")]
    [InlineData("business")]
    public void PlatformEventClass_RoundTripsItsWireName(string wireName) =>
        Assert.Equal(wireName, PlatformEventClass.FromName(wireName).Name);

    [Theory]
    [InlineData("execution_status")]
    [InlineData("node_fact")]
    public void RecordedFactKind_RoundTripsItsWireName(string wireName) =>
        Assert.Equal(wireName, RecordedFactKind.FromName(wireName).Name);

    [Fact]
    public void PlatformEventClass_UnknownWireName_Throws() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => PlatformEventClass.FromName("command"));

    /// <summary>The projected status event for the sample status fact.</summary>
    internal static PlatformEvent StatusEvent() => EventSamples.Projector(EventSamples.Options()).Project(EventSamples.StatusFact())[0];

    /// <summary>The projected business event for the sample by-ref node fact.</summary>
    internal static PlatformEvent BusinessEvent() => EventSamples.Projector(EventSamples.Options()).Project(EventSamples.NodeFact())[0];

    /// <summary>The status event's status, as a smart enum on the wire.</summary>
    [Fact]
    public void StatusEvent_CarriesTheLifecycleStatus() =>
        Assert.Equal(ExecutionStatus.Completed, StatusEvent().Status);
}
