using Microsoft.Extensions.Options;

namespace Frontier.Platform.EventPublishing;

/// <summary>
/// Boot-time teeth for <see cref="EventPublishingOptions"/> (doc 12 §4): a malformed or ambiguous
/// mapping fails the host at start, never at the first event it would have mis-published.
/// </summary>
internal sealed class EventPublishingOptionsValidator : IValidateOptions<EventPublishingOptions>
{
    /// <inheritdoc />
    public ValidateOptionsResult Validate(string? name, EventPublishingOptions options)
    {
        var failures = new List<string>();
        Adapter(options, failures);

        for (var index = 0; index < options.BusinessEvents.Count; index++)
        {
            Mapping($"EventPublishing:BusinessEvents:{index}", options.BusinessEvents[index], failures);
        }

        Duplicates(options.BusinessEvents, failures);
        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    /// <summary>The default adapter's location settings.</summary>
    internal static void Adapter(EventPublishingOptions options, List<string> failures)
    {
        var isHttps = Uri.TryCreate(options.EventGridTopicEndpoint, UriKind.Absolute, out var endpoint) && endpoint.Scheme == Uri.UriSchemeHttps;
        PlatformEventRules.AddIf(!isHttps, "EventPublishing:EventGridTopicEndpoint must be an absolute https address.", failures);
        PlatformEventRules.AddIf(string.IsNullOrWhiteSpace(options.EventSource), "EventPublishing:EventSource must not be empty.", failures);
    }

    /// <summary>One mapping entry's names, schema and projections.</summary>
    internal static void Mapping(string path, BusinessEventMapping mapping, List<string> failures)
    {
        PlatformEventRules.AddIf(string.IsNullOrWhiteSpace(mapping.WorkflowId), $"{path}:WorkflowId must not be empty.", failures);
        PlatformEventRules.AddIf(string.IsNullOrWhiteSpace(mapping.NodeId), $"{path}:NodeId must not be empty.", failures);
        PlatformEventRules.AddIf(string.IsNullOrWhiteSpace(mapping.Fact), $"{path}:Fact must not be empty.", failures);
        PlatformEventRules.AddIf(!MappingRules.IsEventName(mapping.EventName), $"{path}:EventName '{mapping.EventName}' must be dotted lowercase segments outside the reserved '{MappingRules.ReservedPrefix}' prefix.", failures);
        PlatformEventRules.AddIf(!MappingRules.IsSchemaRef(mapping.SchemaRef), $"{path}:SchemaRef '{mapping.SchemaRef}' must be {{namespace}}/{{name}}/{{major}}.{{minor}}.", failures);

        foreach (var (field, source) in mapping.Fields)
        {
            PlatformEventRules.AddIf(!MappingRules.IsFieldName(field), $"{path}:Fields:{field} must be a snake_case field name.", failures);
            PlatformEventRules.AddIf(!MappingRules.IsSourcePath(source), $"{path}:Fields:{field} source '{source}' must be a dotted property path — mappings are renames and projections only (ADR-E17).", failures);
        }
    }

    /// <summary>Two entries publishing the same event for the same fact would double-publish under one event id.</summary>
    internal static void Duplicates(IList<BusinessEventMapping> mappings, List<string> failures)
    {
        var repeated = mappings
            .GroupBy(m => (m.WorkflowId, m.NodeId, m.Fact, m.EventName))
            .Where(group => group.Count() > 1)
            .Select(group => $"EventPublishing:BusinessEvents maps ({group.Key.WorkflowId}, {group.Key.NodeId}, {group.Key.Fact}) to '{group.Key.EventName}' more than once.");
        failures.AddRange(repeated);
    }
}
