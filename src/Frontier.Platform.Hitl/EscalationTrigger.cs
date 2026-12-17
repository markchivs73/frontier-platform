using Frontier.Platform.Abstractions;

namespace Frontier.Platform.Hitl;

/// <summary>
/// What escalated an <see cref="ApprovalRequest"/> (consumer S13.245 D3, doc 06 §7): the gate's
/// escalation timer, or the approver's own <see cref="DecisionKind.Escalate"/>. Stamped on the request as
/// <see cref="ApprovalRequest.EscalationTrigger"/>. Serializes as a snake_case string (doc 00 §3.5).
/// </summary>
public sealed class EscalationTrigger : SmartEnum<EscalationTrigger>
{
    /// <summary>The gate's <c>timeout_minutes</c> elapsed before a decision arrived.</summary>
    public static readonly EscalationTrigger Timeout = new("timeout");

    /// <summary>An approver decided <see cref="DecisionKind.Escalate"/>: the request is re-routed and re-opened for the real decision.</summary>
    public static readonly EscalationTrigger Approver = new("approver");

    private EscalationTrigger(string name)
        : base(name)
    {
    }
}
