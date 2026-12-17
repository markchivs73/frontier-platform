using Frontier.Platform.Abstractions;

namespace Frontier.Platform.Hitl;

/// <summary>
/// One escalation of an <see cref="ApprovalRequest"/> as the escalating activity resolved it (consumer S13.245 D3,
/// doc 06 §7): the roles it is routed to, from <see cref="IEscalationRouteResolver"/>, and when it happened. The
/// trigger is not carried: it is read from the stored request at the guarded write (see <see cref="ApplyTo"/>).
/// </summary>
public sealed class ApprovalEscalation
{
    /// <summary>Validates and copies the route.</summary>
    /// <exception cref="ArgumentNullException"><paramref name="toRoles"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentException">A role is blank, or <paramref name="atUtc"/> is not a UTC time.</exception>
    public ApprovalEscalation(IReadOnlyList<string> toRoles, DateTime atUtc)
    {
        ArgumentNullException.ThrowIfNull(toRoles);
        if (toRoles.Any(string.IsNullOrWhiteSpace))
        {
            throw new ArgumentException("An escalation role must not be blank.", nameof(toRoles));
        }

        if (atUtc.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException("The escalation time must be a UTC time.", nameof(atUtc));
        }

        ToRoles = [.. toRoles];
        AtUtc = atUtc;
    }

    /// <summary>The roles the request is routed to; empty when the deployment configures no route (S13.245 D6).</summary>
    public IReadOnlyList<string> ToRoles { get; }

    /// <summary>When the escalation happened, in UTC.</summary>
    public DateTime AtUtc { get; }

    /// <summary>
    /// The escalated record for <paramref name="request"/>: <see cref="ApprovalRequestStatus.Escalated"/>, awaiting a
    /// decision again (no decision embedded), stamped with this route, this time and the trigger the stored request
    /// shows. A request already <see cref="ApprovalRequestStatus.Escalated"/> is returned unchanged, so a retried
    /// activity converges on the first escalation's stamp. No route leaves <see cref="ApprovalRequest.EscalatedToRoles"/>
    /// absent rather than empty.
    /// </summary>
    /// <exception cref="InvalidOperationException">The request cannot be escalated (<see cref="ApprovalStatusTransitions.CanEscalate"/>).</exception>
    public ApprovalRequest ApplyTo(ApprovalRequest request)
    {
        if (!ApprovalStatusTransitions.CanEscalate(request))
        {
            throw new InvalidOperationException($"An approval request in status '{request.Status.Name}' cannot be escalated.");
        }

        return request.Status == ApprovalRequestStatus.Escalated ? request : request with
        {
            Status = ApprovalRequestStatus.Escalated,
            Decision = null,
            EscalatedToRoles = ToRoles.Count == 0 ? null : ToRoles,
            EscalatedAtUtc = AtUtc,
            EscalationTrigger = TriggerOf(request),
        };
    }

    /// <summary>An escalatable request holding the approver's own escalate was escalated by them; any other by the timer.</summary>
    internal static EscalationTrigger TriggerOf(ApprovalRequest request) =>
        request.Decision?.Kind == DecisionKind.Escalate ? EscalationTrigger.Approver : EscalationTrigger.Timeout;
}
