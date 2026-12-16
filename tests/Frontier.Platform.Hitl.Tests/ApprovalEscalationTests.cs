using Frontier.Platform.Abstractions;
using Frontier.TestSupport;

namespace Frontier.Platform.Hitl.Tests;

/// <summary>S13.245 D3 and D6: what an escalation stamps on the request, and what it does with no route.</summary>
public sealed class ApprovalEscalationTests
{
    [Fact]
    public void ApplyTo_PendingRequest_EscalatesWithTheRouteTheTimeAndTheTimeoutTrigger()
    {
        var pending = HitlFixtures.PendingRequest();

        var escalated = HitlFixtures.Escalation("workflow-admin").ApplyTo(pending);

        Assert.Equal(ApprovalRequestStatus.Escalated, escalated.Status);
        Assert.Equal(["workflow-admin"], escalated.EscalatedToRoles!);
        Assert.Equal(HitlFixtures.EscalatedAtUtc, escalated.EscalatedAtUtc);
        Assert.Equal(EscalationTrigger.Timeout, escalated.EscalationTrigger);
        Assert.Equal(pending with { Status = ApprovalRequestStatus.Escalated, EscalatedToRoles = escalated.EscalatedToRoles, EscalatedAtUtc = HitlFixtures.EscalatedAtUtc, EscalationTrigger = EscalationTrigger.Timeout }, escalated);
    }

    /// <summary>The approver's own escalate re-opens the request for the real decision, and is recorded as theirs.</summary>
    [Fact]
    public void ApplyTo_RequestHoldingTheApproversEscalate_ReopensItWithTheApproverTrigger()
    {
        var decided = ApprovalStatusTransitionsTests.Decided(DecisionKind.Escalate);

        var escalated = HitlFixtures.Escalation("workflow-admin").ApplyTo(decided);

        Assert.Equal(ApprovalRequestStatus.Escalated, escalated.Status);
        Assert.Null(escalated.Decision);
        Assert.Equal(EscalationTrigger.Approver, escalated.EscalationTrigger);
    }

    /// <summary>An approver escalating a request the timer already escalated replaces the first stamp with theirs.</summary>
    [Fact]
    public void ApplyTo_ApproverEscalatesAfterTheTimer_RestampsWithTheLatestEscalation()
    {
        var timedOut = HitlFixtures.Escalation("workflow-admin").ApplyTo(HitlFixtures.PendingRequest());
        var decided = ApprovalDecisionTransition.Apply(timedOut, ApprovalDecisionTransitionTests.DecisionFor(timedOut) with { Kind = DecisionKind.Escalate });
        var later = HitlFixtures.EscalatedAtUtc.AddHours(1);

        var escalated = new ApprovalEscalation([], later).ApplyTo(decided);

        Assert.Null(escalated.EscalatedToRoles);
        Assert.Equal(later, escalated.EscalatedAtUtc);
        Assert.Equal(EscalationTrigger.Approver, escalated.EscalationTrigger);
    }

    /// <summary>A retried activity converges: a request already escalated keeps its first stamp, unchanged.</summary>
    [Fact]
    public void ApplyTo_AlreadyEscalated_ReturnsTheRequestUnchanged()
    {
        var escalated = HitlFixtures.Escalation("workflow-admin").ApplyTo(HitlFixtures.PendingRequest());

        Assert.Same(escalated, new ApprovalEscalation(["someone-else"], HitlFixtures.EscalatedAtUtc.AddHours(1)).ApplyTo(escalated));
    }

    /// <summary>D6: with no route configured the request still escalates, recording when and why, and no roles rather than an empty list.</summary>
    [Fact]
    public void ApplyTo_NoRoute_EscalatesWithoutRoles()
    {
        var escalated = HitlFixtures.Escalation().ApplyTo(HitlFixtures.PendingRequest());

        Assert.Equal(ApprovalRequestStatus.Escalated, escalated.Status);
        Assert.Null(escalated.EscalatedToRoles);
        Assert.Equal(HitlFixtures.EscalatedAtUtc, escalated.EscalatedAtUtc);
        Assert.Equal(EscalationTrigger.Timeout, escalated.EscalationTrigger);
    }

    [Theory]
    [InlineData("withdrawn")]
    [InlineData("expired")]
    public void ApplyTo_FinalRequest_Throws(string status) =>
        Assert.Throws<InvalidOperationException>(() => HitlFixtures.Escalation().ApplyTo(HitlFixtures.PendingRequest() with { Status = ApprovalRequestStatus.FromName(status) }));

    [Fact]
    public void ApplyTo_ApprovedRequest_Throws() =>
        Assert.Throws<InvalidOperationException>(() => HitlFixtures.Escalation().ApplyTo(ApprovalStatusTransitionsTests.Decided(DecisionKind.Approve)));

    [Fact]
    public void ApplyTo_NullRequest_Throws() =>
        Assert.Throws<ArgumentNullException>(() => HitlFixtures.Escalation().ApplyTo(null!));

    [Fact]
    public void Constructor_CopiesTheRoles()
    {
        var roles = new List<string> { "workflow-admin" };

        var escalation = new ApprovalEscalation(roles, HitlFixtures.EscalatedAtUtc);
        roles.Add("added-later");

        Assert.Equal(["workflow-admin"], escalation.ToRoles);
        Assert.Equal(HitlFixtures.EscalatedAtUtc, escalation.AtUtc);
    }

    [Fact]
    public void Constructor_InvalidArguments_Throw()
    {
        Assert.Throws<ArgumentNullException>(() => new ApprovalEscalation(null!, HitlFixtures.EscalatedAtUtc));
        Assert.Throws<ArgumentException>(() => new ApprovalEscalation(["workflow-admin", " "], HitlFixtures.EscalatedAtUtc));
        Assert.Throws<ArgumentException>(() => new ApprovalEscalation(["workflow-admin"], DateTime.SpecifyKind(HitlFixtures.EscalatedAtUtc, DateTimeKind.Local)));
        Assert.Throws<ArgumentException>(() => new ApprovalEscalation(["workflow-admin"], DateTime.SpecifyKind(HitlFixtures.EscalatedAtUtc, DateTimeKind.Unspecified)));
    }

    [Fact]
    public void Triggers_SerializeAsSnakeCaseNames() =>
        Assert.Equal(["timeout", "approver"], EscalationTrigger.List.Select(trigger => trigger.Name));

    [Fact]
    public async Task NoEscalationRoute_AnswersNoRoles()
    {
        var roles = await new NoEscalationRoute().ResolveAsync(HitlFixtures.PendingRequest(), CancellationToken.None);

        Assert.Empty(roles);
        await Assert.ThrowsAsync<ArgumentNullException>(() => new NoEscalationRoute().ResolveAsync(null!, CancellationToken.None));
    }
}
