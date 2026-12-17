namespace Frontier.Platform.EventPublishing;

/// <summary>
/// The event-mapping config and the default adapter's location, bound from the
/// <c>EventPublishing</c> section and validated at boot (doc 12 §4 "options with teeth";
/// K7: mapping is data). Validation refuses anything but renames and field projections
/// (ADR-E17 drift guard 1), so a conditional rule cannot be written here at all.
/// </summary>
public sealed class EventPublishingOptions
{
    /// <summary>The configuration section.</summary>
    public const string SectionName = "EventPublishing";

    /// <summary>Whether the lifecycle pass-through class is published in this deployment. Off unless switched on.</summary>
    public bool PublishWorkflowStatusEvents { get; init; }

    /// <summary>Whether the registry lifecycle pass-through class (ADR-E17 decision 4) is published in this deployment. Off unless switched on.</summary>
    public bool PublishRegistryLifecycleEvents { get; init; }

    /// <summary>The business-event mapping entries.</summary>
    public IList<BusinessEventMapping> BusinessEvents { get; } = [];

    /// <summary>
    /// The Event Grid custom topic endpoint (TD-15: one topic per deployment), an absolute https
    /// address. A location, never a credential: the topic is reached with
    /// <c>DefaultAzureCredential</c> (ADR-SEC3), so no access key appears in configuration.
    /// </summary>
    public string? EventGridTopicEndpoint { get; init; }

    /// <summary>The CloudEvents <c>source</c> stamped on every event, naming this deployment (for example <c>/frontier/prod-eu</c>).</summary>
    public string? EventSource { get; init; }
}
