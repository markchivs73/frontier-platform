using Frontier.Platform.Abstractions;

namespace Frontier.Platform.EventPublishing;

/// <summary>
/// The registry lifecycle state a connector or agent record entered (ADR-E17 decision 4, per
/// ADR-CD9/ADR-E13a: <c>registered → active → retired</c>). A
/// <see cref="RecordedFactKind.RegistryLifecycle"/> fact carries one, and its event type names it.
/// </summary>
public sealed class RegistryTransition : SmartEnum<RegistryTransition>
{
    /// <summary>The record version was registered, with its card snapshot pinned.</summary>
    public static readonly RegistryTransition Registered = new("registered");

    /// <summary>The record version became active: legal vocabulary for new definitions.</summary>
    public static readonly RegistryTransition Active = new("active");

    /// <summary>The record version was retired: no new definition may reference it.</summary>
    public static readonly RegistryTransition Retired = new("retired");

    private RegistryTransition(string name)
        : base(name)
    {
    }
}
