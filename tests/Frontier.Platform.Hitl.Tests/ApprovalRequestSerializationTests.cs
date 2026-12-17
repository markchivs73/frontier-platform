using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Frontier.Platform.Serialization;
using Frontier.TestSupport;

namespace Frontier.Platform.Hitl.Tests;

/// <summary>
/// S13.149: an approval whose run was terminated is <c>withdrawn</c>, with who and why. The members are
/// additive, so these tests pin what that rests on: a request without them is byte-identical to the
/// bytes written before they existed, those bytes read back and re-serialize unchanged, and the new
/// members come after every existing one and are never <c>required</c>.
/// </summary>
public sealed class ApprovalRequestSerializationTests
{
    /// <summary>
    /// The compatibility claim in its strongest form: <c>approval_request_pending.json</c> was written by
    /// the code before this change, and the unchanged pending request still serializes to it.
    /// </summary>
    [Fact]
    public void Serialize_PendingRequest_IsByteIdenticalToThePreChangeGolden() =>
        Assert.Equal(Golden("approval_request_pending.json"), CanonicalProfile.SerializeCanonical(HitlFixtures.PendingRequest()));

    [Fact]
    public void RoundTrip_PreChangeBytes_ReadsNullAndReserializesUnchanged()
    {
        var legacy = Golden("approval_request_pending.json");

        var request = JsonSerializer.Deserialize<ApprovalRequest>(legacy, CanonicalProfile.Options)!;

        Assert.Null(request.WithdrawnBy);
        Assert.Null(request.WithdrawalReason);
        Assert.Null(request.EscalatedToRoles);
        Assert.Null(request.EscalatedAtUtc);
        Assert.Null(request.EscalationTrigger);
        Assert.Equal(legacy, CanonicalProfile.SerializeCanonical(request));
    }

    [Fact]
    public void Serialize_WithdrawnRequest_MatchesItsGoldenAndRoundTrips()
    {
        var bytes = CanonicalProfile.SerializeCanonical(Withdrawn());

        Assert.Equal(Golden("approval_request_withdrawn.json"), bytes);
        Assert.Equal(bytes, CanonicalProfile.SerializeCanonical(JsonSerializer.Deserialize<ApprovalRequest>(bytes, CanonicalProfile.Options)!));
    }

    [Fact]
    public void Serialize_WithdrawnRequest_WritesTheStatusTokenAndAppendsTheMembersAfterTtl()
    {
        var json = JsonNode.Parse(CanonicalProfile.SerializeCanonical(Withdrawn()))!.AsObject();
        var keys = json.Select(pair => pair.Key).ToList();

        Assert.Equal("withdrawn", (string?)json["status"]);
        Assert.Equal(["ttl", "withdrawn_by", "withdrawal_reason"], keys.TakeLast(3));
    }

    [Theory]
    [InlineData(nameof(ApprovalRequest.WithdrawnBy))]
    [InlineData(nameof(ApprovalRequest.WithdrawalReason))]
    public void WithdrawalMembers_AreNotRequired(string property) =>
        Assert.Empty(typeof(ApprovalRequest).GetProperty(property)!.GetCustomAttributes(typeof(RequiredMemberAttribute), false));

    /// <summary>S13.245 D3: the escalation stamp, pinned byte for byte, with the dates canonical and the trigger a snake_case string.</summary>
    [Fact]
    public void Serialize_EscalatedRequest_MatchesItsGoldenAndRoundTrips()
    {
        var bytes = CanonicalProfile.SerializeCanonical(Escalated());

        Assert.Equal(Golden("approval_request_escalated.json"), bytes);
        Assert.Equal(bytes, CanonicalProfile.SerializeCanonical(JsonSerializer.Deserialize<ApprovalRequest>(bytes, CanonicalProfile.Options)!));
    }

    [Fact]
    public void Serialize_EscalatedRequest_AppendsTheEscalationMembersAfterEveryExistingOne()
    {
        var json = JsonNode.Parse(CanonicalProfile.SerializeCanonical(Escalated()))!.AsObject();
        var keys = json.Select(pair => pair.Key).ToList();

        Assert.Equal(["ttl", "escalated_to_roles", "escalated_at_utc", "escalation_trigger"], keys.TakeLast(4));
        Assert.Equal("2026-06-12T10:02:00.000Z", (string?)json["escalated_at_utc"]);
        Assert.Equal("timeout", (string?)json["escalation_trigger"]);
    }

    /// <summary>D6: an escalation with no route writes no <c>escalated_to_roles</c> at all, not an empty list.</summary>
    [Fact]
    public void Serialize_UnroutedEscalation_OmitsTheRoles()
    {
        var json = JsonNode.Parse(CanonicalProfile.SerializeCanonical(HitlFixtures.Escalation().ApplyTo(HitlFixtures.PendingRequest())))!.AsObject();

        Assert.False(json.ContainsKey("escalated_to_roles"));
        Assert.True(json.ContainsKey("escalated_at_utc"));
    }

    [Theory]
    [InlineData(nameof(ApprovalRequest.EscalatedToRoles))]
    [InlineData(nameof(ApprovalRequest.EscalatedAtUtc))]
    [InlineData(nameof(ApprovalRequest.EscalationTrigger))]
    public void EscalationMembers_AreNotRequired(string property) =>
        Assert.Empty(typeof(ApprovalRequest).GetProperty(property)!.GetCustomAttributes(typeof(RequiredMemberAttribute), false));

    private static ApprovalRequest Escalated() => HitlFixtures.Escalation("workflow-admin").ApplyTo(HitlFixtures.PendingRequest());

    private static ApprovalRequest Withdrawn() => HitlFixtures.PendingRequest() with
    {
        Status = ApprovalRequestStatus.Withdrawn,
        WithdrawnBy = "user:manager-1",
        WithdrawalReason = "Parked on a failure that will not be fixed; restarting from a new run.",
    };

    private static byte[] Golden(string name) =>
        File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "GoldenFiles", name));
}
