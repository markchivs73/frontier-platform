using System.Text.Json;
using Frontier.Platform.Abstractions;
using Frontier.Platform.Hitl;
using Frontier.TestSupport;

namespace Frontier.Platform.Workflow.Orchestration.Tests;

/// <summary>S4.6a tests for <see cref="EscalateApprovalActivity"/>; since S13.245 it also stamps the route.</summary>
public sealed class EscalateApprovalActivityTests
{
    [Fact]
    public async Task RunAsync_NullInput_Throws()
    {
        var activity = Activity(new FakeApprovalStore());

        await Assert.ThrowsAsync<ArgumentNullException>(() => activity.RunAsync(FakeTaskActivityContext.ForEscalateApproval(), null!));
    }

    [Fact]
    public async Task RunAsync_PendingRequest_PersistsAndReturnsEscalatedRequest()
    {
        var store = new FakeApprovalStore();
        var pending = HitlFixtures.PendingRequest();
        store.Seed(pending);
        var activity = Activity(store);

        var result = await activity.RunAsync(FakeTaskActivityContext.ForEscalateApproval(), pending);

        Assert.Equal(ApprovalRequestStatus.Escalated, result.Status);
        Assert.Equal(pending.Id, result.Id);
        Assert.Same(result, store.UpsertedRequest);
        Assert.Equal(0, store.Upserts);
    }

    /// <summary>S13.245 D3: the roles the port answers for this request, and the provider's time, are stamped on the stored request.</summary>
    [Fact]
    public async Task RunAsync_PendingRequest_StampsTheResolvedRouteTheTimeAndTheTimeoutTrigger()
    {
        var store = new FakeApprovalStore();
        var pending = HitlFixtures.PendingRequest();
        store.Seed(pending);
        var routes = new RecordingRoute(["workflow-admin"]);

        var result = await Activity(store, routes).RunAsync(FakeTaskActivityContext.ForEscalateApproval(), pending);

        Assert.Same(pending, routes.AskedFor.Single());
        Assert.Equal(["workflow-admin"], store.Escalations.Single().ToRoles);
        Assert.Equal(["workflow-admin"], result.EscalatedToRoles!);
        Assert.Equal(HitlFixtures.EscalatedAtUtc, result.EscalatedAtUtc);
        Assert.Equal(DateTimeKind.Utc, result.EscalatedAtUtc!.Value.Kind);
        Assert.Equal(EscalationTrigger.Timeout, result.EscalationTrigger);
    }

    /// <summary>S13.245: the approver's own escalate is recorded as theirs, and re-opens the request.</summary>
    [Fact]
    public async Task RunAsync_ApproversEscalateDecision_StampsTheApproverTrigger()
    {
        var store = new FakeApprovalStore();
        var pending = HitlFixtures.PendingRequest();
        store.Seed(pending);
        await store.DecideAsync(pending.EngagementId, pending.Id, new HitlDecision { GateId = pending.GateId, RequestId = pending.Id, ApproverId = "oid-approver", Kind = DecisionKind.Escalate, DecidedAtUtc = HitlFixtures.EscalatedAtUtc }, CancellationToken.None);

        var result = await Activity(store, new RecordingRoute(["workflow-admin"])).RunAsync(FakeTaskActivityContext.ForEscalateApproval(), pending);

        Assert.Equal(ApprovalRequestStatus.Escalated, result.Status);
        Assert.Null(result.Decision);
        Assert.Equal(EscalationTrigger.Approver, result.EscalationTrigger);
    }

    /// <summary>S13.245 D6: with no route configured the request still escalates, recording when and why and no roles.</summary>
    [Fact]
    public async Task RunAsync_NoRouteConfigured_StillEscalatesWithoutRoles()
    {
        var store = new FakeApprovalStore();
        var pending = HitlFixtures.PendingRequest();
        store.Seed(pending);

        var result = await Activity(store, new RecordingRoute([])).RunAsync(FakeTaskActivityContext.ForEscalateApproval(), pending);

        Assert.Equal(ApprovalRequestStatus.Escalated, result.Status);
        Assert.Null(result.EscalatedToRoles);
        Assert.Equal(HitlFixtures.EscalatedAtUtc, result.EscalatedAtUtc);
    }

    /// <summary>S13.247: the <c>storage</c> profile may re-run an escalation that already applied; the re-run leaves the request escalated, keeps the first stamp and writes nothing.</summary>
    [Fact]
    public async Task RunAsync_ReRunAfterItApplied_ConvergesOnTheSameEscalatedRequest()
    {
        var store = new FakeApprovalStore();
        var pending = HitlFixtures.PendingRequest();
        store.Seed(pending);
        var clock = new FixedTime(HitlFixtures.EscalatedAtUtc);

        var first = await Activity(store, new RecordingRoute(["workflow-admin"]), clock).RunAsync(FakeTaskActivityContext.ForEscalateApproval(), pending);
        clock.Now = HitlFixtures.EscalatedAtUtc.AddMinutes(5);
        var second = await Activity(store, new RecordingRoute(["someone-else"]), clock).RunAsync(FakeTaskActivityContext.ForEscalateApproval(), pending);

        Assert.Equal(JsonSerializer.Serialize(first), JsonSerializer.Serialize(second));
        Assert.Same(second, store.UpsertedRequest);
        Assert.Equal(ApprovalRequestStatus.Escalated, second.Status);
        Assert.Equal(0, store.Upserts);
    }

    /// <summary>S13.149: an escalation still running when its run is terminated must not re-open the withdrawn request.</summary>
    [Fact]
    public async Task RunAsync_WithdrawnRequest_LeavesItWithdrawnAndReturnsIt()
    {
        var store = new FakeApprovalStore();
        var pending = HitlFixtures.PendingRequest();
        var withdrawn = pending with { Status = ApprovalRequestStatus.Withdrawn, WithdrawnBy = "user:manager-1", WithdrawalReason = "Parked run." };
        store.Seed(withdrawn);

        var result = await Activity(store).RunAsync(FakeTaskActivityContext.ForEscalateApproval(), pending);

        Assert.Same(withdrawn, result);
        Assert.Same(withdrawn, store.UpsertedRequest);
        Assert.Equal(0, store.Upserts);
    }

    /// <summary>The unguarded write rebuilt a lost projection document; the guarded one still does, rather than failing the gate, with the route stamped.</summary>
    [Fact]
    public async Task RunAsync_RequestNotStored_WritesTheEscalatedRequestWhole()
    {
        var store = new FakeApprovalStore();
        var pending = HitlFixtures.PendingRequest();

        var result = await Activity(store, new RecordingRoute(["workflow-admin"])).RunAsync(FakeTaskActivityContext.ForEscalateApproval(), pending);

        Assert.Equal(ApprovalRequestStatus.Escalated, result.Status);
        Assert.Equal(["workflow-admin"], result.EscalatedToRoles!);
        Assert.Equal(EscalationTrigger.Timeout, result.EscalationTrigger);
        Assert.Same(result, store.UpsertedRequest);
        Assert.Equal(1, store.Upserts);
    }

    /// <summary>S13.245 proposal (d): a resolver that throws fails the activity before anything is written, so the <c>storage</c> profile's retry re-asks it.</summary>
    [Fact]
    public async Task RunAsync_ResolverThrows_FailsWithoutEscalating()
    {
        var store = new FakeApprovalStore();
        var pending = HitlFixtures.PendingRequest();
        store.Seed(pending);

        await Assert.ThrowsAsync<InvalidOperationException>(() => Activity(store, new ThrowingRoute()).RunAsync(FakeTaskActivityContext.ForEscalateApproval(), pending));

        Assert.Empty(store.Escalations);
        Assert.Same(pending, store.UpsertedRequest);
        Assert.Equal(0, store.Upserts);
    }

    /// <summary>The port's "never null" contract: a resolver that answers null fails the activity rather than escalating with an unknown route.</summary>
    [Fact]
    public async Task RunAsync_ResolverAnswersNull_FailsWithoutEscalating()
    {
        var store = new FakeApprovalStore();
        var pending = HitlFixtures.PendingRequest();
        store.Seed(pending);

        await Assert.ThrowsAsync<ArgumentNullException>(() => Activity(store, new RecordingRoute(null!)).RunAsync(FakeTaskActivityContext.ForEscalateApproval(), pending));

        Assert.Empty(store.Escalations);
        Assert.Same(pending, store.UpsertedRequest);
    }

    private static EscalateApprovalActivity Activity(FakeApprovalStore store, IEscalationRouteResolver? routes = null, FixedTime? clock = null) =>
        new(store, routes ?? new RecordingRoute([]), clock ?? new FixedTime(HitlFixtures.EscalatedAtUtc));

    /// <summary>An <see cref="IEscalationRouteResolver"/> answering fixed roles and recording what it was asked for.</summary>
    private sealed class RecordingRoute(IReadOnlyList<string> roles) : IEscalationRouteResolver
    {
        internal List<ApprovalRequest> AskedFor { get; } = [];

        public Task<IReadOnlyList<string>> ResolveAsync(ApprovalRequest request, CancellationToken cancellationToken)
        {
            AskedFor.Add(request);
            return Task.FromResult(roles);
        }
    }

    /// <summary>An <see cref="IEscalationRouteResolver"/> whose configuration cannot be read.</summary>
    private sealed class ThrowingRoute : IEscalationRouteResolver
    {
        public Task<IReadOnlyList<string>> ResolveAsync(ApprovalRequest request, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("The escalation route configuration could not be read.");
    }

    /// <summary>A <see cref="TimeProvider"/> whose now is set by the test.</summary>
    private sealed class FixedTime(DateTime now) : TimeProvider
    {
        internal DateTime Now { get; set; } = now;

        public override DateTimeOffset GetUtcNow() => new(Now, TimeSpan.Zero);
    }
}
