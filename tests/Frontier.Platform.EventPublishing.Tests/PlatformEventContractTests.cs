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
    public void RegistryEvent_SerializesStablyAndRoundTrips() =>
        ContractRoundTripAssertions.AssertStableAndRoundTrips(RegistryEvent(), "platform_event_registry.json");

    [Fact]
    public void Serialize_RegistryEvent_CarriesNoEngagementOrExecutionReference()
    {
        var json = System.Text.Encoding.UTF8.GetString(CanonicalProfile.SerializeCanonical(RegistryEvent()));

        Assert.DoesNotContain("\"engagement_id\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\"execution_id\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\"definition_hash\"", json, StringComparison.Ordinal);
    }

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
    [InlineData("registry_lifecycle")]
    public void PlatformEventClass_RoundTripsItsWireName(string wireName) =>
        Assert.Equal(wireName, PlatformEventClass.FromName(wireName).Name);

    [Theory]
    [InlineData("execution_status")]
    [InlineData("node_fact")]
    [InlineData("registry_lifecycle")]
    public void RecordedFactKind_RoundTripsItsWireName(string wireName) =>
        Assert.Equal(wireName, RecordedFactKind.FromName(wireName).Name);

    [Theory]
    [InlineData("registered")]
    [InlineData("active")]
    [InlineData("retired")]
    public void RegistryTransition_RoundTripsItsWireName(string wireName) =>
        Assert.Equal(wireName, RegistryTransition.FromName(wireName).Name);

    [Fact]
    public void PlatformEventClass_UnknownWireName_Throws() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => PlatformEventClass.FromName("command"));

    /// <summary>The projected status event for the sample status fact.</summary>
    internal static PlatformEvent StatusEvent() => EventSamples.Projector(EventSamples.Options()).Project(EventSamples.StatusFact())[0];

    /// <summary>The projected business event for the sample by-ref node fact.</summary>
    internal static PlatformEvent BusinessEvent() => EventSamples.Projector(EventSamples.Options()).Project(EventSamples.NodeFact())[0];

    /// <summary>The projected registry lifecycle event for the sample registry fact.</summary>
    internal static PlatformEvent RegistryEvent() => EventSamples.Projector(EventSamples.Options()).Project(EventSamples.RegistryFact())[0];

    /// <summary>The status event's status, as a smart enum on the wire.</summary>
    [Fact]
    public void StatusEvent_CarriesTheLifecycleStatus() =>
        Assert.Equal(ExecutionStatus.Completed, StatusEvent().Status);
}
