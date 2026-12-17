using Frontier.Platform.Hitl;
using Microsoft.DurableTask;
using Frontier.Platform.Workflow.Model;

namespace Frontier.Platform.Workflow.Orchestration;

/// <summary>
/// Marks an approval request <see cref="ApprovalRequestStatus.Escalated"/> when its gate's
/// escalation timer fires before a decision arrives, or its approver escalates (doc 06 §7). The gate
/// keeps waiting on the same <c>WaitForExternalEvent</c> — escalation re-routes and reminds, it never
/// auto-decides.
/// <para>
/// The write is <see cref="IApprovalStore.EscalateAsync"/>'s guarded transition (S13.149), so it never
/// overwrites an approve, a reject, an expired request or a withdrawn one: an escalation still running
/// when its run is terminated cannot re-open the withdrawn request. A refused escalation returns the
/// stored record unchanged; the orchestrator discards the return value either way. Only a request the
/// store does not hold is written whole, as the unguarded upsert always did, so a lost projection
/// document is rebuilt rather than failing the gate.
/// </para>
/// <para>
/// The route is stamped on the request (consumer S13.245 D3): the roles <see cref="IEscalationRouteResolver"/>
/// answers now, the time from <see cref="TimeProvider"/>, and the trigger the stored request shows. This is
/// activity work, so the orchestrator body and its history are unchanged. With no route configured the request
/// still escalates (S13.245 D6): the gate is SLA-breached either way, and an approver's escalate must still
/// re-open the request for the real decision.
/// </para>
/// </summary>
[DurableTask(WorkflowActivityNames.EscalateApprovalActivity)]
public sealed class EscalateApprovalActivity(IApprovalStore store, IEscalationRouteResolver routes, TimeProvider time) : TaskActivity<ApprovalRequest, ApprovalRequest>
{
    /// <inheritdoc />
    public override async Task<ApprovalRequest> RunAsync(TaskActivityContext context, ApprovalRequest input)
    {
        ArgumentNullException.ThrowIfNull(input);

        var escalation = new ApprovalEscalation(await routes.ResolveAsync(input, CancellationToken.None), time.GetUtcNow().UtcDateTime);
        var result = await store.EscalateAsync(input.EngagementId, input.Id, escalation, CancellationToken.None);
        if (result.Outcome != ApprovalTransitionOutcome.NotFound)
        {
            return result.Request!;
        }

        var escalated = escalation.ApplyTo(input);
        await store.UpsertAsync(escalated, CancellationToken.None);
        return escalated;
    }
}
