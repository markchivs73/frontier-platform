namespace Frontier.Platform.Hitl;

/// <summary>
/// The default <see cref="IEscalationRouteResolver"/>: no deployment configures a route until the consumer
/// registers its own (consumer S13.245 D3). An escalation still happens without one; it records when and why,
/// and no roles (see <see cref="ApprovalEscalation"/>).
/// </summary>
internal sealed class NoEscalationRoute : IEscalationRouteResolver
{
    /// <inheritdoc />
    public Task<IReadOnlyList<string>> ResolveAsync(ApprovalRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Task.FromResult<IReadOnlyList<string>>([]);
    }
}
