namespace Frontier.Platform.Hitl;

/// <summary>
/// The consumer-owned port that says where an escalated <see cref="ApprovalRequest"/> is routed
/// (consumer S13.245 D2–D3, doc 06 §7, doc 15 §9): the roles that may decide it once it is escalated,
/// beside its original <see cref="ApprovalRequest.ApproverRoles"/>. Escalation routing is deployment
/// configuration, never definition content, so the platform asks and does not decide. The consumer
/// implements it from its own configuration and registers it after <c>AddFrontierHitl</c>; until it does,
/// the registered default answers no route.
/// </summary>
/// <remarks>
/// It is asked when the escalation activity runs, so a configuration change reaches gates that escalate
/// later and never re-routes one already escalated: the answer is stamped on the request as
/// <see cref="ApprovalRequest.EscalatedToRoles"/>. The same port is the consumer's answer to "is there a
/// route" before it offers or accepts an approver's escalate (S13.245 D6).
/// </remarks>
public interface IEscalationRouteResolver
{
    /// <summary>
    /// The roles <paramref name="request"/> escalates to: role names, as <see cref="ApprovalRequest.ApproverRoles"/>
    /// holds them. Empty when the deployment configures no escalation route; never <see langword="null"/>.
    /// </summary>
    Task<IReadOnlyList<string>> ResolveAsync(ApprovalRequest request, CancellationToken cancellationToken);
}
