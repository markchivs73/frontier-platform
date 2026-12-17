using System.Diagnostics.CodeAnalysis;
using Frontier.Platform.Abstractions;
using Frontier.Platform.Workflow.Model;

namespace Frontier.Platform.EventPublishing;

/// <summary>
/// One fact the consumer's change-feed reader hands to <see cref="IRecordedFactSink"/>: the seam
/// between recorded truth the consuming solution stores (snapshots, lifecycle documents — shapes
/// this package does not own) and the events derived from it (ADR-E17 decision 1). An in-memory
/// shape, never serialized: the consumer maps its own documents onto it.
/// </summary>
[ExcludeFromCodeCoverage(Justification = "Plain data shape; its rules are tested through RecordedFactRules.")]
public sealed record RecordedFact
{
    /// <summary>A stable id for this recorded fact, identical on every redelivery (for example the snapshot id plus its sequence).</summary>
    public required string FactId { get; init; }

    /// <summary>Which event class the fact can feed.</summary>
    public required RecordedFactKind Kind { get; init; }

    /// <summary>The engagement the fact belongs to; required for the execution kinds, absent for <see cref="RecordedFactKind.RegistryLifecycle"/>.</summary>
    public string? EngagementId { get; init; }

    /// <summary>When the fact was recorded, in UTC.</summary>
    public required DateTime OccurredAtUtc { get; init; }

    /// <summary>The execution that recorded the fact; required for the execution kinds, absent for a registry fact.</summary>
    public string? ExecutionId { get; init; }

    /// <summary>The workflow the execution runs; required for the execution kinds, absent for a registry fact.</summary>
    public string? WorkflowId { get; init; }

    /// <summary>The pinned definition version; required for the execution kinds, absent for a registry fact.</summary>
    public int? DefinitionVersion { get; init; }

    /// <summary>The pinned definition's hash; required for the execution kinds, absent for a registry fact.</summary>
    public string? DefinitionHash { get; init; }

    /// <summary>The status reached; required for <see cref="RecordedFactKind.ExecutionStatus"/>.</summary>
    public ExecutionStatus? Status { get; init; }

    /// <summary>The node that recorded the fact; required for <see cref="RecordedFactKind.NodeFact"/>.</summary>
    public string? NodeId { get; init; }

    /// <summary>The fact's name, e.g. <c>completed</c>; required for <see cref="RecordedFactKind.NodeFact"/>.</summary>
    public string? Fact { get; init; }

    /// <summary>The node's recorded output envelope, if it has one — the only source a business projection reads.</summary>
    public TypedPayload? Output { get; init; }

    /// <summary>The registry record's id (for example its reverse-DNS name); required for <see cref="RecordedFactKind.RegistryLifecycle"/>.</summary>
    public string? RecordId { get; init; }

    /// <summary>The registry record's version; required for <see cref="RecordedFactKind.RegistryLifecycle"/>.</summary>
    public string? RecordVersion { get; init; }

    /// <summary>The lifecycle state the record entered; required for <see cref="RecordedFactKind.RegistryLifecycle"/>.</summary>
    public RegistryTransition? Transition { get; init; }

    /// <summary>Who effected the transition, as the ADR-E8 actor string the registry recorded; required for <see cref="RecordedFactKind.RegistryLifecycle"/>.</summary>
    public string? ActedBy { get; init; }

    /// <summary>Throws <see cref="ContractViolationException"/> when the fact cannot be projected.</summary>
    public void Validate()
    {
        var violations = RecordedFactRules.Violations(this);

        if (violations.Count > 0)
        {
            throw new ContractViolationException(nameof(RecordedFact), violations);
        }
    }
}
